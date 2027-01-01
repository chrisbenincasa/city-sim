using Borough.Core;
using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;
using Borough.Formats;

namespace Borough.Tests.Rules;

public sealed class LabourTests
{
    private const long LabourPerDay = 3000;

    internal const string Labour = """
        [[resource]]
        name = "labour"
        family = "labour"
        shelf_life_cycles = 4
        shelf_life_cycle_minutes = 15

        """;

    internal const string LabourBin = """
            { resource = "labour",   owner = "business" },
        """;

    private const string LabourJobs = """
        labour_per_day = 3000
        labour_tier_percent = [100, 125, 150]
        labour_experience_premium_percent = 10
        """;

    internal static string Text()
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", "shopping.toml"));

        Assert.Contains(Labour, text);
        Assert.Contains(LabourBin, text);

        return text.Replace("labour_per_day = 1024\n", LabourJobs + "\n");
    }

    private static RulesetLoadResult Parse(string text) => RulesetLoader.Parse(text, "labour.toml");

    private static (World World, Simulation Sim) Start()
    {
        RulesetLoadResult loaded = Parse(Text());
        Assert.True(loaded.Ok, loaded.Describe());
        var key = WorldKey.FromSeed(0);
        var world = new World(400, loaded.Ruleset!, key);
        var sim = new Simulation(world, key);
        SyntheticCity.PopulateInto(world, key, Ticks.Zero);

        return (world, sim);
    }

    private static int LabourBinOf(World world, Handle<Business> business)
    {
        Handle<Bin> at = world.Businesses.BinHead[world.Businesses.Rows.Resolve(business)];

        while (!at.IsNone)
        {
            int slot = world.Bins.Rows.Resolve(at);

            if (world.Rules.Family(world.Bins.Resource[slot]) == ResourceFamily.Labour)
            {
                return slot;
            }

            at = world.Bins.OwnerNext[slot];
        }

        return Rows.NoSlot;
    }

    private static int[] Workers(World world) =>
        Enumerable.Range(0, world.Citizens.Rows.SlotCount)
            .Where(c => world.Citizens.Rows.IsLive(c) && !world.Citizens.Workplace[c].IsNone)
            .ToArray();

    [Fact]
    public void A_labour_resource_and_its_grading_load()
    {
        RulesetLoadResult loaded = Parse(Text());

        Assert.True(loaded.Ok, loaded.Describe());
        Ruleset rules = loaded.Ruleset!;
        Assert.Equal(ResourceFamily.Labour, rules.Family(new ResourceId(4)));
        Assert.False(rules.IsConserved(new ResourceId(4)));
        Assert.Equal(LabourPerDay, rules.Jobs.LabourPerDay);
        Assert.Equal(125, rules.Jobs.LabourPercentOf(2));
        Assert.Equal(150, rules.Jobs.LabourPercentOf(SchoolingRuleset.TopTier));
        Assert.Equal(10, rules.Jobs.LabourExperiencePremiumPercent);
    }

    [Theory]
    [InlineData("shelf_life_cycles = 4\nshelf_life_cycle_minutes = 15\n", "", "shelf life")]
    [InlineData("{ resource = \"labour\",   owner = \"business\" }", "{ resource = \"labour\", capacity = 8, owner = \"business\" }", "capacity")]
    [InlineData("{ resource = \"labour\",   owner = \"business\" }", "{ resource = \"labour\" }", "owner = \"business\"")]
    [InlineData("inputs  = [ { scope = \"local\", resource = \"labour\", amount = 1 } ]\noutputs = [ { scope = \"local\", resource = \"sundries\", amount = 8 } ]", "inputs  = [ { scope = \"pool\", resource = \"labour\", amount = 1 } ]\noutputs = [ { scope = \"local\", resource = \"sundries\", amount = 8 } ]", "local")]
    [InlineData("inputs  = [ { scope = \"local\", resource = \"labour\", amount = 1 } ]\noutputs = [ { scope = \"local\", resource = \"sundries\", amount = 8 } ]", "inputs  = [ { scope = \"local\", resource = \"labour\", amount = 1 } ]\noutputs = [ { scope = \"local\", resource = \"labour\", amount = 8 } ]", "output")]
    [InlineData("inputs  = [ { scope = \"local\", resource = \"labour\", amount = 1 } ]\noutputs = [ { scope = \"local\", resource = \"sundries\", amount = 8 } ]", "inputs  = []\noutputs = [ { scope = \"local\", resource = \"sundries\", amount = 8 } ]", "spends no labour")]
    [InlineData("labour_per_day = 3000\n", "", "labour_per_day")]
    [InlineData("shelf_life_cycle_minutes = 15", "shelf_life_cycle_minutes = 120", "shift_hours_min")]
    [InlineData("labour_tier_percent = [100, 125, 150]", "labour_tier_percent = [90, 125, 150]", "labour_tier_percent")]
    [InlineData("labour_experience_premium_percent = 10", "labour_experience_premium_percent = -1", "labour_experience_premium_percent")]
    public void A_labour_declaration_that_cannot_work_is_refused(string from, string to, string named)
    {
        string text = Text();
        Assert.Contains(from, text);

        RulesetLoadResult loaded = Parse(text.Replace(from, to));

        Assert.False(loaded.Ok);
        Assert.Contains(named, loaded.Describe());
    }

    [Fact]
    public void A_kind_with_two_labour_bins_is_refused()
    {
        string text = Text()
            .Replace(Labour, Labour + Labour.Replace("name = \"labour\"", "name = \"overtime\""))
            .Replace(LabourBin, LabourBin + LabourBin.Replace("\"labour\",  ", "\"overtime\","));

        RulesetLoadResult loaded = Parse(text);

        Assert.False(loaded.Ok);
        Assert.Contains("two labour Bins", loaded.Describe());
    }

    [Fact]
    public void Labour_per_day_without_a_labour_resource_is_refused()
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rulesets", "congested.toml"))
            .Replace("[jobs]\n", "[jobs]\n" + LabourJobs + "\n");

        RulesetLoadResult loaded = Parse(text);

        Assert.False(loaded.Ok);
        Assert.Contains("labour_per_day", loaded.Describe());
    }

    [Fact]
    public void Present_workers_deposit_graded_labour_into_their_business_each_tick()
    {
        var (world, sim) = Start();
        for (int t = 0; t < Ticks.PerDay; t++) { sim.Step(default); }

        int[] workers = Workers(world);
        Assert.NotEmpty(workers);
        foreach (int c in workers)
        {
            world.SetCitizenActivity(c, CitizenActivity.AtHome);
        }

        var businesses = workers
            .Select(c => world.Businesses.Rows.Resolve(world.Citizens.Workplace[c]))
            .Where(b => !world.LabourBinOf(b).IsNone)
            .Distinct()
            .ToArray();
        Assert.NotEmpty(businesses);

        var expected = new Dictionary<int, long>();
        var remainders = new Dictionary<int, long>();
        foreach (int b in businesses)
        {
            world.Businesses.LabourRemainder[b] = 0;
            expected[b] = world.Bins.LevelAt(world.Bins.Rows.Resolve(world.LabourBinOf(b)));
            remainders[b] = 0;
        }

        foreach (int c in workers)
        {
            world.SetCitizenActivity(c, CitizenActivity.AtWork);
        }

        long deposited = 0;
        for (int step = 0; step < 7 * Ticks.PerDay; step++)
        {
            Ticks tick = world.Tick;
            foreach (int b in businesses)
            {
                long rate = 0;
                foreach (int c in world.Workers.Walk(b))
                {
                    if ((CitizenActivity)world.Citizens.Activity[c] != CitizenActivity.AtWork
                        || CivicEngine.TooIllToWork(world, c)
                        || !ShiftSchedule.OnDuty(world, c, tick)) { continue; }

                    rate += IntegerMath.FloorDiv(
                        LabourPerDay * world.Rules.Jobs.LabourPercentOf(world.Citizens.SkillTier[c]), 100);
                }

                Assert.Equal(rate, world.Businesses.OnDutyLabourRate[b]);
                if (rate > 0)
                {
                    long scaled = remainders[b] + rate;
                    long whole = IntegerMath.FloorDiv(scaled, Ticks.PerDay);
                    remainders[b] = scaled - whole * Ticks.PerDay;
                    expected[b] += whole;
                    deposited += whole;
                }
            }

            WorkAccrual.StepMove(world, tick);
            world.Advance();
        }

        Assert.True(deposited > 0);
        foreach (int b in businesses)
        {
            WorkAccrual.FlushBusinessLabour(world, b, world.Tick, world.Tick);
            int bin = world.Bins.Rows.Resolve(world.LabourBinOf(b));
            Assert.Equal(expected[b], world.Bins.LevelAt(bin));
            Assert.Equal(remainders[b], world.Businesses.LabourRemainder[b]);
        }
    }

    [Fact]
    public void Absent_workers_deposit_nothing()
    {
        var (world, sim) = Start();
        for (int t = 0; t < Ticks.PerDay; t++) { sim.Step(default); }

        int[] workers = Workers(world);
        foreach (int c in workers) { world.SetCitizenActivity(c, CitizenActivity.AtHome); }
        var before = workers
            .Select(c => LabourBinOf(world, world.Citizens.Workplace[c]))
            .Where(bin => bin != Rows.NoSlot)
            .Distinct()
            .ToDictionary(bin => bin, bin => world.Bins.LevelAt(bin));
        Assert.NotEmpty(before);

        for (int step = 0; step < 7 * Ticks.PerDay; step++)
        {
            WorkAccrual.StepMove(world, world.Tick);
            world.Advance();
        }

        foreach ((int bin, long level) in before)
        {
            Assert.Equal(level, world.Bins.LevelAt(bin));
        }
    }

    [Fact]
    public void Serious_illness_onset_immediately_drops_employer_labour_rate_and_recovery_restores_it()
    {
        const string CareSection = """

            [[building]]
            name = "clinic"
            serves = "health"
            care_days = 127
            care_opens_hour = 7
            care_closes_hour = 20
            bed_percent = 0

            [care]
            interval = 32
            routine_days = 14
            illness_per_thousand = 0
            health_risk_per_thousand = 0
            initial_severity = 35
            serious_severity = 40
            admission_severity = 60
            recovery_per_day = 10
            treated_recovery_per_day = 20
            deterioration_per_day = 15
            deterioration_percent = 100
            death_severity = 90
            death_per_thousand = 0
            visit_minutes = 30
            wait_days = 3
            urgent_wait_days = 1
            priority_every_days = 1
            switch_after_waits = 3
            known_clinics = 8
            search_candidates = 16
            history_keeps = 64
            booking_days = 7
            floor_tiles_per_treatment = 12
            floor_tiles_per_bed = 8
            report_days = 28
            """;

        string text = Text().Replace("[needs]\n", "[needs]\nhealth_degrade = 2\nhealth_recover = 2\n") + CareSection;
        RulesetLoadResult loaded = Parse(text);
        Assert.True(loaded.Ok, loaded.Describe());
        var key = WorldKey.FromSeed(0);
        var world = new World(400, loaded.Ruleset!, key);
        var sim = new Simulation(world, key);
        SyntheticCity.PopulateInto(world, key, Ticks.Zero);
        for (int t = 0; t < Ticks.PerDay; t++) { sim.Step(default); }

        int[] workers = Workers(world);
        int worker = workers.First(c =>
        {
            int b = world.Businesses.Rows.Resolve(world.Citizens.Workplace[c]);
            return !world.LabourBinOf(b).IsNone;
        });
        int job = world.Businesses.Rows.Resolve(world.Citizens.Workplace[worker]);
        int labourBin = world.Bins.Rows.Resolve(world.LabourBinOf(job));

        // Ensure only this worker contributes to `job` so OnDutyLabourRate reflects them cleanly.
        foreach (int c in workers)
        {
            world.SetCitizenActivity(c, CitizenActivity.AtHome);
        }

        // Advance to a Tick where `worker` is on duty and not near a shift edge.
        while (!ShiftSchedule.OnDuty(world, worker, world.Tick)
            || !ShiftSchedule.OnDuty(world, worker, new Ticks(world.Tick.Raw + 16)))
        {
            world.Advance();
        }

        // Unplace the worker's household so CivicEngine.Return cannot leave AtWork, isolating SetIllnessSeverity.
        world.Unplace(world.Citizens.HouseholdOf[worker]);
        world.SetCitizenActivity(worker, CitizenActivity.AtWork);

        long expectedRate = WorkAccrual.LabourGraded(world, worker);
        Assert.True(expectedRate > 0);
        Assert.Equal(expectedRate, world.Businesses.OnDutyLabourRate[job]);
        Assert.Equal(expectedRate, world.Citizens.LabourCountedRate[worker]);

        // Ensure Civic row exists and start worker just below SeriousSeverity (35 < 40).
        sim.Civic.Step(world.Tick);
        int civicRow = sim.Civic.RowOf(worker);
        Assert.True(civicRow >= 0);

        Ticks onsetTick = world.Tick;
        world.Citizens.IllnessSeverity[worker] = 35;
        world.Civic.ProgressAt[civicRow] = onsetTick;
        world.RebuildDerived();
        Assert.Equal(expectedRate, world.Businesses.OnDutyLabourRate[job]);

        // Progress deteriorates 35 + 15 = 50 >= 40 (SeriousSeverity) via SetIllnessSeverity.
        sim.Civic.Step(onsetTick);

        Assert.True(CivicEngine.TooIllToWork(world, worker));
        Assert.Equal((byte)CitizenActivity.AtWork, world.Citizens.Activity[worker]);
        Assert.Equal(0, world.Citizens.LabourCountedRate[worker]);
        Assert.Equal(0, world.Businesses.OnDutyLabourRate[job]);
        Assert.Equal(default, world.Citizens.ShiftAccruedAt[worker]);

        long levelAfterOnset = world.Bins.LevelAt(labourBin);
        long remAfterOnset = world.Businesses.LabourRemainder[job];
        for (int i = 0; i < 8; i++)
        {
            WorkAccrual.StepMove(world, world.Tick);
            world.Advance();
        }
        WorkAccrual.FlushBusinessLabour(world, job, world.Tick, world.Tick);
        Assert.Equal(levelAfterOnset, world.Bins.LevelAt(labourBin));
        Assert.Equal(remAfterOnset, world.Businesses.LabourRemainder[job]);

        // Trigger treated recovery below SeriousSeverity while still AtWork and on duty (50 - 20 = 30 < 40).
        Ticks recoveryTick = world.Tick;
        Assert.True(ShiftSchedule.OnDuty(world, worker, recoveryTick));
        world.Civic.TreatedUntil[civicRow] = recoveryTick + new Ticks(1);
        world.Civic.ProgressAt[civicRow] = recoveryTick;
        world.RebuildDerived();

        sim.Civic.Step(recoveryTick);

        Assert.False(CivicEngine.TooIllToWork(world, worker));
        Assert.Equal(expectedRate, world.Citizens.LabourCountedRate[worker]);
        Assert.Equal(expectedRate, world.Businesses.OnDutyLabourRate[job]);
        Assert.NotEqual(default, world.Citizens.ShiftAccruedAt[worker]);
    }

    [Fact]
    public void Tick_zero_labour_wake_uses_nonzero_horizon_and_disarms_cleanly_on_multiple_workers()
    {
        string text = Text()
            .Replace("work_days = 124", "work_days = 127")
            .Replace("shift_start_earliest_hour = 6", "shift_start_earliest_hour = 0")
            .Replace("shift_start_latest_hour   = 10", "shift_start_latest_hour   = 0");
        RulesetLoadResult loaded = Parse(text);
        Assert.True(loaded.Ok, loaded.Describe());

        var key = WorldKey.FromSeed(0);
        var world = new World(64, loaded.Ruleset!, key);
        Handle<Lot> lot = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> shop = world.Buildings.Create(world.Lots, lot, kind: 2);
        Handle<Business> business = world.CreateBusiness(shop, kind: 2);
        world.FitBusiness(business);

        int bSlot = world.Businesses.Rows.Resolve(business);
        Handle<Bin> labourBinHandle = world.LabourBinOf(bSlot);
        Assert.False(labourBinHandle.IsNone);
        int labourBin = world.Bins.Rows.Resolve(labourBinHandle);

        // Subscribe a business Rule on the empty labour Bin while world.Tick == 0 so SyncLabourWake arms on Tick 0.
        int ruleSlot = Enumerable.Range(0, world.RuleInstances.Rows.SlotCount)
            .First(r => world.RuleInstances.Rows.IsLive(r) && world.RuleInstances.Business[r] == business);
        Handle<RuleInstance> rule = world.RuleInstances.Rows.At(ruleSlot);
        world.Wheel.Armed.Remove(EventWheel.BucketOf(world.RuleInstances.NextTick[ruleSlot]), ruleSlot);
        world.RuleInstances.NextTick[ruleSlot] = Ticks.Zero;
        world.Subscribe(rule, labourBinHandle, Blocking.Supply);

        Handle<Household> hh = world.CreateHousehold(shop, 0);
        Handle<Citizen> w1 = world.CreateCitizen(hh);
        Handle<Citizen> w2 = world.CreateCitizen(hh);
        int c1 = world.Citizens.Rows.Resolve(w1);
        int c2 = world.Citizens.Rows.Resolve(w2);

        world.Employ(w1, business, Ticks.Zero);
        world.Employ(w2, business, Ticks.Zero);

        Assert.Equal(Ticks.Zero, world.Tick);
        Assert.True(ShiftSchedule.OnDuty(world, c1, Ticks.Zero));
        Assert.True(ShiftSchedule.OnDuty(world, c2, Ticks.Zero));

        // First worker arms wake at Tick 0 with dt = 1 -> exclusive horizon 1 (never collides with 0).
        world.SetCitizenActivity(c1, CitizenActivity.AtWork);
        Assert.Equal(new Ticks(1), world.Businesses.LabourWakeAt[bSlot]);
        Assert.Equal(0, world.Businesses.LabourWakeNext[bSlot]);

        // Second worker at Tick 0 must disarm and re-arm cleanly without creating a self-loop.
        world.SetCitizenActivity(c2, CitizenActivity.AtWork);
        Assert.Equal(new Ticks(1), world.Businesses.LabourWakeAt[bSlot]);
        Assert.Equal(0, world.Businesses.LabourWakeNext[bSlot]);

        // StepMove(0) drains the wake once, deposits 2 units of graded labour (2 * 3000 / 2048 = 2), and wakes the Rule.
        WorkAccrual.StepMove(world, Ticks.Zero);
        Assert.Equal(2, world.Bins.LevelAt(labourBin));
        Assert.Equal(Ticks.Zero, world.Businesses.LabourWakeAt[bSlot]);
        Assert.Equal(0, world.Bins.SupplyHead[labourBin]);
    }
}
