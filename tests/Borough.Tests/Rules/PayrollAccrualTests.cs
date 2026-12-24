using Borough.Core;
using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Persistence;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Space;
using Borough.Tests.Persistence;
using Borough.Formats;

namespace Borough.Tests.Rules;

public sealed class PayrollAccrualTests
{
    [Theory]
    [InlineData(12)]
    [InlineData(24)]
    public void Accrual_matches_individual_entitlement_through_a_week_and_employment_changes(int hours)
    {
        var (world, sim) = ShoppingTests.Start();
        for (int t = 0; t < 2048; t++) { sim.Step(default); }
        int[] workers = Enumerable.Range(0, world.Citizens.Rows.SlotCount)
            .Where(c => world.Citizens.Rows.IsLive(c) && !world.Citizens.Workplace[c].IsNone).ToArray();
        Assert.NotEmpty(workers);
        foreach (int c in workers)
        {
            world.SetCitizenActivity(c, CitizenActivity.AtHome);
            world.Citizens.EarnedWage[c] = 0;
            world.Citizens.WageRemainder[c] = 0;
            world.SetCitizenActivity(c, CitizenActivity.AtWork);
        }
        var employer = world.Citizens.Workplace[workers[^1]];
        var premises = world.Businesses.Building[world.Businesses.Rows.Resolve(employer)];
        long accrued = 0;
        var expected = new (long Earned, long Remainder)[workers.Length];
        ulong startTick = world.Tick.Raw;
        for (int step = 0; step < 7 * Ticks.PerDay; step++)
        {
            if (step == Ticks.PerDay)
            {
                world.Dismiss(world.Citizens.Rows.At(workers[0]));
            }
            if (step == 2 * Ticks.PerDay)
            {
                world.Employ(world.Citizens.Rows.At(workers[0]),
                    world.Citizens.Workplace[workers[^1]], Ticks.Zero);
            }
            if (step == 3 * Ticks.PerDay)
            {
                int[] staff = workers.Where(c => world.Citizens.Workplace[c] == employer).ToArray();
                world.Unpremise(employer, world.Tick);
                foreach (int c in staff) { world.Employ(world.Citizens.Rows.At(c), employer, Ticks.Zero); }
                world.RebuildDerived();
                Assert.Equal(0, world.Citizens.CommuteBucket[workers[^1]]);
            }
            if (step == 4 * Ticks.PerDay)
            {
                var save = new MemorySave();
                SaveFile.Write(world, 1, save);
                world = SaveFile.Read(save, world.Rules, out _);
                world.Premise(employer, premises);
                Assert.NotEqual(0, world.Citizens.CommuteBucket[workers[^1]]);
            }
            if (step == 5 * Ticks.PerDay)
            {
                string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", "shopping.toml"));
                var rules = RulesetLoader.Parse(text
                    .Replace("shift_start_earliest_hour = 6", "shift_start_earliest_hour = 23")
                    .Replace("shift_start_latest_hour   = 10", "shift_start_latest_hour   = 23")
                    .Replace("work_days = 31", "")
                    .Replace("shift_hours_min = 6", $"shift_hours_min = {hours}")
                    .Replace("shift_hours_max = 10", $"shift_hours_max = {hours}")
                    .Replace("4096", "2048"), "night-payroll.toml");
                Assert.True(rules.Ok, rules.Describe());
                world.Adopt(rules.Ruleset!, 2, world.Tick, world.Key);
            }
            if (step == 6 * Ticks.PerDay)
            {
                world.SetCitizenActivity(workers[^1], CitizenActivity.AtHome);
            }

            Ticks tick = world.Tick;
            Assert.Equal(startTick + (ulong)step, tick.Raw);

            for (int i = 0; i < workers.Length; i++)
            {
                int c = workers[i];
                if (step == Ticks.PerDay && i == 0) { expected[i] = (0, 0); }
                if (step == 2 * Ticks.PerDay && i == 0) { expected[i] = (0, 0); }
                if (step == 3 * Ticks.PerDay && world.Citizens.Workplace[c] == employer) { expected[i] = (0, 0); }

                (long earned, long remainder) = expected[i];
                if ((CitizenActivity)world.Citizens.Activity[c] == CitizenActivity.AtWork
                    && !CivicEngine.TooIllToWork(world, c) && ShiftSchedule.OnDuty(world, c, tick))
                {
                    int job = world.Businesses.Rows.Resolve(world.Citizens.Workplace[c]);
                    var trade = world.Rules.BusinessKind(world.Businesses.Kind[job]);
                    long length = (long)world.Rules.Jobs.ShiftLengthOf(world.Key, world.Citizens.Rows.IdAt(c)).Raw;
                    long scaled = remainder + trade.WagePerDay;
                    long whole = IntegerMath.FloorDiv(scaled, length);
                    earned = Math.Min(earned + whole, (long)trade.WagePerDay * trade.PayPeriodDays);
                    remainder = scaled % length;
                    accrued += whole;
                }
                expected[i] = (earned, remainder);
            }

            WorkAccrual.StepMove(world, tick);
            world.Advance();
        }

        // Flush once at the end of the 7-day week and verify exact bit-for-bit equality.
        for (int i = 0; i < workers.Length; i++)
        {
            WorkAccrual.FlushCitizenWage(world, workers[i], world.Tick);
            Assert.Equal(expected[i], (world.Citizens.EarnedWage[workers[i]], world.Citizens.WageRemainder[workers[i]]));
        }

        Assert.True(accrued > 0);
    }

    [Theory]
    [InlineData(0, 682, 31)]
    [InlineData(256, 682, 31)]
    [InlineData(1600, 1024, 31)]
    [InlineData(1900, 1024, 65)]
    [InlineData(100, 2048, 31)]
    [InlineData(100, 2048, 127)]
    public void CountShiftTicks_matches_tick_by_tick_schedule_across_boundaries(int start, long length, int daysMask)
    {
        const int Horizon = 9 * Ticks.PerDay + 300;
        var prefix = new long[Horizon + 1];
        int days = daysMask == 0 ? 127 : daysMask;

        for (int t = 0; t < Horizon; t++)
        {
            int phase = t % Ticks.PerDay;
            int elapsed = phase - start;
            if (elapsed < 0) { elapsed += Ticks.PerDay; }
            int weekday = WeeklyHours.DayOf((long)t - elapsed);
            bool onDuty = (days & IntegerMath.ShiftLeft(1, weekday)) != 0 && elapsed < length;
            prefix[t + 1] = prefix[t] + (onDuty ? 1 : 0);
        }

        int[] probes = [0, 1, start, start + 1, 1620, 1621, 2047, 2048, 5 * Ticks.PerDay - 10, 7 * Ticks.PerDay + 50, Horizon];
        foreach (int from in probes)
        {
            foreach (int to in probes)
            {
                if (to < from) { continue; }
                long expected = prefix[to] - prefix[from];
                long actual = ShiftSchedule.CountShiftTicks(start, length, daysMask, from, to);
                Assert.Equal(expected, actual);
            }
        }
    }

    [Theory]
    [InlineData(6, 12, "work_days = 31")]
    [InlineData(23, 12, "work_days = 31")]
    [InlineData(8, 24, "work_days = 31")]
    [InlineData(8, 24, "")]
    public void TryNextShiftFlip_matches_first_on_duty_change(int startHour, int shiftHours, string workDaysLine)
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", "shopping.toml"))
            .Replace("shift_start_earliest_hour = 6", $"shift_start_earliest_hour = {startHour}")
            .Replace("shift_start_latest_hour   = 10", $"shift_start_latest_hour   = {startHour}")
            .Replace("work_days = 31", workDaysLine)
            .Replace("shift_hours_min = 6", $"shift_hours_min = {shiftHours}")
            .Replace("shift_hours_max = 10", $"shift_hours_max = {shiftHours}");
        var loaded = RulesetLoader.Parse(text, "flip-test.toml");
        Assert.True(loaded.Ok, loaded.Describe());

        var key = WorldKey.FromSeed(0);
        var world = new World(200, loaded.Ruleset!, key);
        var sim = new Simulation(world, key);
        Borough.Core.Entities.SyntheticCity.PopulateInto(world, key, Ticks.Zero);
        for (int t = 0; t < 64; t++) { sim.Step(default); }

        int worker = Enumerable.Range(0, world.Citizens.Rows.SlotCount)
            .First(c => world.Citizens.Rows.IsLive(c)
                && world.Businesses.Rows.TryResolve(world.Citizens.Workplace[c], out int job)
                && world.Businesses.Kind[job] == 1);

        int[] probes = [0, 1, 255, 256, 1000, 1620, 1621, 2047, 2048, 5 * Ticks.PerDay + 50];
        foreach (int probe in probes)
        {
            Ticks from = new((ulong)probe);
            bool initial = ShiftSchedule.OnDuty(world, worker, from);
            bool hasFlip = ShiftSchedule.TryNextShiftFlip(world, worker, from, out Ticks flip);

            if (shiftHours == 24 && workDaysLine == "")
            {
                Assert.False(hasFlip);
                continue;
            }

            Assert.True(hasFlip);
            Assert.True(flip > from);
            for (ulong t = from.Raw; t < flip.Raw; t++)
            {
                Assert.Equal(initial, ShiftSchedule.OnDuty(world, worker, new Ticks(t)));
            }
            Assert.Equal(!initial, ShiftSchedule.OnDuty(world, worker, flip));
        }
    }

    [Fact]
    public void Retiring_a_household_eagerly_frees_civic_family_care_and_shopping_rows()
    {
        var (world, sim) = ShoppingTests.Start();
        for (int t = 0; t < 256; t++) { sim.Step(default); }

        int hhSlot = Enumerable.Range(0, world.Households.Rows.SlotCount)
            .First(h => world.Households.Rows.IsLive(h) && world.Households.ShoppingRow[h] != 0);
        var hh = world.Households.Rows.At(hhSlot);

        int shopRow = world.Households.ShoppingRow[hhSlot] - 1;
        world.Shopping.Cargo[shopRow] = 9;
        int knownShop = world.KnownShops.Rows.Resolve(world.KnownShops.Rows.Allocate());
        world.KnownShops.Next[knownShop] = world.Shopping.ProviderHead[shopRow];
        world.Shopping.ProviderHead[shopRow] = knownShop + 1;

        int famRow = world.FamilyCare.Rows.Resolve(world.FamilyCare.Rows.Allocate());
        world.FamilyCare.Household[famRow] = hh;
        world.Households.FamilyCareRow[hhSlot] = famRow + 1;
        int knownClinic = world.KnownClinics.Rows.Resolve(world.KnownClinics.Rows.Allocate());
        world.FamilyCare.KnownHead[famRow] = knownClinic + 1;

        var civicRows = new List<int>();
        foreach (int member in world.Members.Walk(hhSlot))
        {
            int cRow = world.Citizens.CivicRow[member] - 1;
            if (cRow < 0)
            {
                cRow = world.Civic.Rows.Resolve(world.Civic.Rows.Allocate());
                world.Civic.Citizen[cRow] = world.Citizens.Rows.At(member);
                world.Civic.Household[cRow] = hh;
                world.Citizens.CivicRow[member] = cRow + 1;
            }
            civicRows.Add(cRow);
        }

        world.DestroyHousehold(hh);

        Assert.False(world.Shopping.Rows.IsLive(shopRow));
        Assert.False(world.KnownShops.Rows.IsLive(knownShop));
        Assert.False(world.FamilyCare.Rows.IsLive(famRow));
        Assert.False(world.KnownClinics.Rows.IsLive(knownClinic));
        foreach (int cRow in civicRows)
        {
            Assert.False(world.Civic.Rows.IsLive(cRow));
        }

        sim.Shopping.Step(world.Tick);
        Assert.True(sim.Shopping.Last.Lost >= 9);
    }

    [Fact]
    public void Late_outbound_commute_arrival_starts_homeward_trip_on_the_same_tick()
    {
        var (world, sim) = ShoppingTests.Start();
        for (int t = 0; t < Ticks.PerDay; t++) { sim.Step(default); }

        int worker = -1;
        int home = -1;
        int workplace = -1;
        for (int c = 0; c < world.Citizens.Rows.SlotCount; c++)
        {
            if (!world.Citizens.Rows.IsLive(c)) { continue; }
            if (!world.Businesses.Rows.TryResolve(world.Citizens.Workplace[c], out int job)) { continue; }
            if (!world.Buildings.Rows.TryResolve(world.Businesses.Building[job], out int workBld)) { continue; }
            if (!world.Households.Rows.TryResolve(world.Citizens.HouseholdOf[c], out int hh)) { continue; }
            if (!world.Buildings.Rows.TryResolve(world.Households.Dwelling[hh], out int homeBld)) { continue; }
            if (homeBld == workBld) { continue; }

            TravelTime cost = world.Router.Cost(
                TravelMode.Foot,
                world.AccessPoint(homeBld, TravelMode.Foot),
                world.AccessPoint(workBld, TravelMode.Foot),
                world.Rules.Trips.CrossingCost,
                world.Rules.Trips.CommuteBudget);
            if (!cost.IsImpassable && cost.ToTicksFloor().Raw >= 2 && cost.ToTicksFloor().Raw < 64)
            {
                worker = c;
                home = homeBld;
                workplace = workBld;
                break;
            }
        }
        Assert.True(worker >= 0);

        // Advance until well outside the worker's AwayTime window and standing at home.
        int safety = 0;
        while ((ShiftSchedule.AwayTime(world, worker, world.Tick)
            || ShiftSchedule.AwayTime(world, worker, new Ticks(world.Tick.Raw + 128))
            || (CitizenActivity)world.Citizens.Activity[worker] != CitizenActivity.AtHome)
            && safety++ < 2 * Ticks.PerDay)
        {
            sim.Step(default);
        }
        Assert.False(ShiftSchedule.AwayTime(world, worker, world.Tick));
        Assert.Equal((byte)CitizenActivity.AtHome, world.Citizens.Activity[worker]);

        // Start a late outbound commute that will complete while AwayTime is false.
        world.SetCitizenActivity(worker, CitizenActivity.TravellingToWork);
        sim.Trips.Start(worker, home, workplace, TravelMode.Foot, TripPurpose.Commute, world.Tick);
        Assert.Equal((byte)CitizenActivity.TravellingToWork, world.Citizens.Activity[worker]);

        // Step until the outbound leg finishes; ReturnLateArrivals must immediately start the
        // homeward leg on that same Tick instead of leaving the worker stuck AtWork.
        bool sawReturnStarted = false;
        for (int step = 0; step < 128; step++)
        {
            sim.Step(default);
            var activity = (CitizenActivity)world.Citizens.Activity[worker];
            Assert.NotEqual(CitizenActivity.AtWork, activity);
            if (activity == CitizenActivity.TravellingHome)
            {
                sawReturnStarted = true;
                break;
            }
        }
        Assert.True(sawReturnStarted);

        // Complete the homeward leg and confirm the worker reaches home before the next shift.
        bool arrivedHome = false;
        for (int step = 0; step < 128; step++)
        {
            sim.Step(default);
            if ((CitizenActivity)world.Citizens.Activity[worker] == CitizenActivity.AtHome)
            {
                arrivedHome = true;
                break;
            }
        }
        Assert.True(arrivedHome);
    }
}
