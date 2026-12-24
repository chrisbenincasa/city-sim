using Borough.Core;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Persistence;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Space;
using Borough.Core.Tables;
using Borough.Formats;
using Borough.Tests.Golden;

namespace Borough.Tests.Tables;

/// <summary>
/// Milestone 8 task 1 — the whole-world rebuild audit, and it involves no save format.
/// </summary>
/// <remarks>
/// <para>
/// <b>The claim every <see cref="Disposition.Derived"/> column makes is that it is a pure function of
/// saved state, and this is where the claim is tested for all of them at once.</b>
/// <see cref="World.RebuildDerived"/> is what a load will call; <c>Rows.FoldAll</c> and
/// <c>Column.Fold</c> are what can read the answer. Both halves have been in the tree for the life of
/// the derived declaration, and between them they measure milestone 8's named risk — <em>a derived
/// column that does not rebuild to the value it had</em> — <b>directly, immediately, and with no save,
/// no reload and no M further Ticks</b>. The Factorio test measures the same risk indirectly, once a
/// wrong value has propagated into saved state, and needs the whole milestone built first. Both are
/// worth having; they are not the same instrument.
/// </para>
/// <para>
/// <b>⚠ The audit corrupts first, and the brief that scoped this task specified the weaker form.</b>
/// <em>Fold, rebuild, fold, assert equal</em> catches a rebuild that produces the wrong value and is
/// <b>vacuous against a column nothing rebuilds at all</b> — an absent rebuild leaves the column
/// untouched, so the two folds agree and the audit reports success. That is the exact failure mode
/// <c>layer_cell.pollution_pass</c> was raised as, so the specified form could not have failed on the
/// one column that motivated it. <b>Clearing every derived column before the rebuild is what makes an
/// absent rebuild indistinguishable from a wrong one</b>, which is the property the test needs.
/// <em>An audit that cannot fail on its own motivating case is an audit of something else.</em>
/// </para>
/// <para>
/// <b>And a cleared column that was already zero is not exercised by this at all</b>, which is slice
/// 10 task 11's lesson — <em>a change that narrows what a run reaches is invisible in it by
/// construction</em> — so coverage is accumulated across every world below and asserted by name at the
/// end. A derived column that no fixture populates is reported rather than passed.
/// </para>
/// </remarks>
public sealed class DerivedRebuildAuditTests
{
    [Fact]
    public void External_job_access_counts_rebuild_even_when_snapshots_match()
    {
        World world = Entities.JobsAttractTests.City();
        world.JobAccess.Refresh(world);
        int lot = Entities.JobsAttractTests.PositiveLot(world);
        long expected = world.JobAccess.Count(lot, 3);
        var field = typeof(JobAccessibility).GetField("_counts",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        ((long[])field.GetValue(world.JobAccess)!).AsSpan().Clear();
        Assert.Equal(0, world.JobAccess.Count(lot, 3));
        world.RebuildDerived();
        Assert.Equal(expected, world.JobAccess.Count(lot, 3));
    }

    [Fact]
    public void External_civic_occupancy_and_active_rosters_rebuild_after_corruption()
    {
        // Verify CivicOccupancy counters and HealthBuildings rebuild identically after corruption.
        World care = new(16, Shipped("care.toml"));
        Handle<Lot> lot = care.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> hospital = care.Buildings.Create(care.Lots, lot, kind: 4);
        int hospitalSlot = care.Buildings.Rows.Resolve(hospital);
        Handle<Household> hh = care.CreateHousehold(hospital, 0);
        Handle<Citizen> c = care.CreateCitizen(hh);
        int row = care.Civic.Rows.Resolve(care.Civic.Rows.Allocate());
        care.Civic.Citizen[row] = c;
        care.Civic.Household[row] = hh;
        care.Civic.Provider[row] = hospital;
        care.Civic.Stage[row] = (byte)VisitStage.Inpatient;
        care.RebuildDerived();

        Assert.Equal(1, care.CivicOccupancy.Count(hospitalSlot, VisitStage.Inpatient));
        Assert.Contains(hospitalSlot, care.CivicOccupancy.HealthBuildings(care).ToArray());

        care.CivicOccupancy.ClearBuilding(hospitalSlot);
        Assert.Equal(0, care.CivicOccupancy.Count(hospitalSlot, VisitStage.Inpatient));

        care.RebuildDerived();
        Assert.Equal(1, care.CivicOccupancy.Count(hospitalSlot, VisitStage.Inpatient));
        Assert.Contains(hospitalSlot, care.CivicOccupancy.HealthBuildings(care).ToArray());

        // Verify all 4 DerivedSlotBitset rosters rebuild identically after Clear.
        World movement = PendingMovement();
        int[] expectedTravellers = ToArray(movement.LiveTravellers);
        Assert.Equal(2, expectedTravellers.Length);
        movement.LiveTravellers.Clear();
        Assert.Equal(0, movement.LiveTravellers.Count);
        movement.RebuildDerived();
        Assert.Equal(expectedTravellers, ToArray(movement.LiveTravellers));

        World shopping = PendingCivicAndShopping();
        int[] expectedShopping = ToArray(shopping.ShoppingActive);
        Assert.Equal(2, expectedShopping.Length);
        Assert.Equal(2, shopping.Civic.Rows.LiveCount);
        Assert.Equal(2, shopping.FamilyCare.Rows.LiveCount);
        Assert.Equal(2, shopping.Shopping.Rows.LiveCount);
        shopping.ShoppingActive.Clear();
        Assert.Equal(0, shopping.ShoppingActive.Count);
        shopping.RebuildDerived();
        Assert.Equal(expectedShopping, ToArray(shopping.ShoppingActive));

        World civic = CivicState();
        int[] expectedCivicActive = ToArray(civic.CivicActive);
        int[] expectedUnregistered = ToArray(civic.UnregisteredCivic);
        Assert.Equal(2, expectedCivicActive.Length);
        Assert.Equal(2, expectedUnregistered.Length);
        civic.CivicActive.Clear();
        civic.UnregisteredCivic.Clear();
        civic.RebuildDerived();
        Assert.Equal(expectedCivicActive, ToArray(civic.CivicActive));
        Assert.Equal(expectedUnregistered, ToArray(civic.UnregisteredCivic));
    }

    private static int[] ToArray(DerivedSlotBitset set)
    {
        var result = new List<int>(set.Count);
        foreach (int slot in set.WalkOrdered())
        {
            result.Add(slot);
        }

        return [.. result];
    }

    private static World PaintedGround()
    {
        var world = new World(0, GoldenFixtures.Rules());
        world.PaintPermissions(new LandRectangle(0, 0, 32, 32), new GroundPermissions(1, 2));
        world.PaintFormPermissions(new LandRectangle(1, 1, 1, 1), true, 0);
        world.BandBlock(0, 0, 2);
        return world;
    }

    private static World OwnedMultipleLots()
    {
        var world = new World(16, GoldenFixtures.Rules());
        Handle<Lot> first = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Lot> second = world.Lots.Create(new Tiles(4), new Tiles(2), zone: 1);
        Handle<Building> home = world.Buildings.Create(world.Lots, first, kind: 1);
        Handle<Household> owner = world.CreateHousehold(home, 0);
        world.SetLotLandowner(world.Lots.Rows.Resolve(first), owner);
        world.SetLotLandowner(world.Lots.Rows.Resolve(second), owner);
        return world;
    }

    private static World PendingMovement()
    {
        var world = new World(16, GoldenFixtures.Rules());
        Handle<Lot> lot = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> home = world.Buildings.Create(world.Lots, lot, kind: 1);
        Handle<Household> hh = world.CreateHousehold(home, 0);
        Handle<Citizen> c1 = world.CreateCitizen(hh);
        Handle<Citizen> c2 = world.CreateCitizen(hh);

        Handle<Borough.Core.Movement.Trip> t1 = world.Trips.Create(
            world.Roads.Segments, Borough.Core.Movement.TripPurpose.Commute, Address.None, Address.None);
        Handle<Borough.Core.Movement.Trip> t2 = world.Trips.Create(
            world.Roads.Segments, Borough.Core.Movement.TripPurpose.Commute, Address.None, Address.None);
        int leg1 = world.Legs.Rows.Resolve(world.Legs.Create(
            world.Roads.Segments, TravelMode.Foot, Address.None, Address.None, TravelTime.Zero));
        int leg2 = world.Legs.Rows.Resolve(world.Legs.Create(
            world.Roads.Segments, TravelMode.Foot, Address.None, Address.None, TravelTime.Zero));

        int tr1 = world.Travellers.Rows.Resolve(world.Travellers.Create(c1, t1, leg1, new Ticks(10)));
        int tr2 = world.Travellers.Rows.Resolve(world.Travellers.Create(c2, t2, leg2, new Ticks(10)));
        world.RegisterTraveller(tr1, Ticks.Zero);
        world.RegisterTraveller(tr2, Ticks.Zero);

        Handle<Borough.Core.Movement.Trip> e1 = world.Trips.Create(
            world.Roads.Segments, Borough.Core.Movement.TripPurpose.Commute, Address.None, Address.None);
        Handle<Borough.Core.Movement.Trip> e2 = world.Trips.Create(
            world.Roads.Segments, Borough.Core.Movement.TripPurpose.Commute, Address.None, Address.None);
        world.ResolveTrip(world.Citizens.Rows.Resolve(c1), world.Trips.Rows.Resolve(e1), Borough.Core.Movement.TripFate.NoRouteFound);
        world.ResolveTrip(world.Citizens.Rows.Resolve(c2), world.Trips.Rows.Resolve(e2), Borough.Core.Movement.TripFate.NoRouteFound);
        return world;
    }

    private static World PendingCivicAndShopping()
    {
        var world = new World(16, GoldenFixtures.Rules());
        Handle<Lot> lot = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> home = world.Buildings.Create(world.Lots, lot, kind: 1);

        // Two live households keep CivicRow, FamilyCareRow, ShoppingRow, and ShoppingActive populated.
        for (int i = 0; i < 2; i++)
        {
            Handle<Household> liveHh = world.CreateHousehold(home, 0);
            Handle<Citizen> liveC = world.CreateCitizen(liveHh);
            int liveHhSlot = world.Households.Rows.Resolve(liveHh);
            int liveCSlot = world.Citizens.Rows.Resolve(liveC);

            int civicLive = world.Civic.Rows.Resolve(world.Civic.Rows.Allocate());
            world.Civic.Citizen[civicLive] = liveC;
            world.Civic.Household[civicLive] = liveHh;
            world.Citizens.CivicRow[liveCSlot] = civicLive + 1;

            int famLive = world.FamilyCare.Rows.Resolve(world.FamilyCare.Rows.Allocate());
            world.FamilyCare.Household[famLive] = liveHh;
            world.Households.FamilyCareRow[liveHhSlot] = famLive + 1;

            int shopLive = world.Shopping.Rows.Resolve(world.Shopping.Rows.Allocate());
            world.Shopping.Household[shopLive] = liveHh;
            world.Shopping.Stage[shopLive] = 1;
            world.Households.ShoppingRow[liveHhSlot] = shopLive + 1;
            world.ShoppingActive.Add(shopLive);
        }

        // Retired households eagerly unlink and free Civic, FamilyCare, KnownClinics, Shopping, and KnownShops.
        for (int i = 0; i < 2; i++)
        {
            Handle<Household> hh = world.CreateHousehold(home, 0);
            Handle<Citizen> c = world.CreateCitizen(hh);
            int hhSlot = world.Households.Rows.Resolve(hh);
            int cSlot = world.Citizens.Rows.Resolve(c);

            int cr = world.Civic.Rows.Resolve(world.Civic.Rows.Allocate());
            world.Civic.Citizen[cr] = c;
            world.Civic.Household[cr] = hh;
            world.Citizens.CivicRow[cSlot] = cr + 1;

            int fr = world.FamilyCare.Rows.Resolve(world.FamilyCare.Rows.Allocate());
            world.FamilyCare.Household[fr] = hh;
            world.Households.FamilyCareRow[hhSlot] = fr + 1;

            int sr = world.Shopping.Rows.Resolve(world.Shopping.Rows.Allocate());
            world.Shopping.Household[sr] = hh;
            world.Shopping.Stage[sr] = 1;
            world.Households.ShoppingRow[hhSlot] = sr + 1;
            world.ShoppingActive.Add(sr);

            world.DestroyHousehold(hh);
        }

        world.RebuildDerived();
        return world;
    }

    private static World LabourAccrualState()
    {
        var loaded = Borough.Formats.RulesetLoader.Parse(
            Borough.Tests.Rules.LabourTests.Text()
                .Replace("work_days = 124", "work_days = 127")
                .Replace("labour_per_day = 3000", "labour_per_day = 1000")
                .Replace("shift_start_earliest_hour = 6", "shift_start_earliest_hour = 8")
                .Replace("shift_start_latest_hour   = 10", "shift_start_latest_hour   = 8")
                .Replace("shift_hours_min = 6", "shift_hours_min = 8")
                .Replace("shift_hours_max = 10", "shift_hours_max = 8"),
            "labour-audit.toml");
        Assert.True(loaded.Ok, loaded.Describe());

        var key = WorldKey.FromSeed(0);
        var world = new World(16, loaded.Ruleset!, key);
        var sim = new Simulation(world, key);

        Handle<Lot> lot1 = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Lot> lot2 = world.Lots.Create(new Tiles(4), new Tiles(2), zone: 1);
        Handle<Building> shop1 = world.Buildings.Create(world.Lots, lot1, kind: 2);
        Handle<Building> shop2 = world.Buildings.Create(world.Lots, lot2, kind: 2);
        Handle<Business> b1 = world.CreateBusiness(shop1, kind: 2);
        Handle<Business> b2 = world.CreateBusiness(shop2, kind: 2);
        world.FitBusiness(b1);
        world.FitBusiness(b2);
        Handle<Household> hh = world.CreateHousehold(shop1, 0);
        Handle<Citizen> w1 = world.CreateCitizen(hh);
        Handle<Citizen> w2 = world.CreateCitizen(hh);

        // Step 16 ticks so both shopfronts' `stock` Rules run once and sleep on their empty labour Bins.
        for (int t = 0; t < 16; t++) { sim.Step(default); }
        int startTick = Ticks.AtClock(8);
        while ((int)world.Tick.Raw < startTick) { world.Advance(); }

        int[] shops = [world.Businesses.Rows.Resolve(b1), world.Businesses.Rows.Resolve(b2)];
        foreach (int b in shops)
        {
            Assert.False(world.LabourBinOf(b).IsNone);
            Assert.NotEqual(0, world.Bins.SupplyHead[world.Bins.Rows.Resolve(world.LabourBinOf(b))]);
        }

        Handle<Citizen>[] workers = [w1, w2];
        for (int i = 0; i < 2; i++)
        {
            int cSlot = world.Citizens.Rows.Resolve(workers[i]);
            world.Employ(workers[i], world.Businesses.Rows.At(shops[i]), Ticks.Zero);
            world.SetCitizenActivity(cSlot, CitizenActivity.AtWork);
            Assert.True(world.Businesses.OnDutyLabourRate[shops[i]] > 0);
            Assert.NotEqual(Ticks.Zero, world.Businesses.LabourWakeAt[shops[i]]);
        }

        // RebuildDerived must reproduce the exact same LabourWakeWheel and ShiftEdgeWheel chains.
        world.RebuildDerived();
        return world;
    }

    private static World CivicState()
    {
        var world = new World(16, Shipped("care.toml"));
        Handle<Lot> lot = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> home = world.Buildings.Create(world.Lots, lot, kind: 1);
        Handle<Household> hh = world.CreateHousehold(home, 0);

        // Two idle rows sharing ProgressAt and RoutineAt -> exercises civic.progress_next and civic.routine_next.
        for (int i = 0; i < 2; i++)
        {
            Handle<Citizen> c = world.CreateCitizen(hh);
            int row = world.Civic.Rows.Resolve(world.Civic.Rows.Allocate());
            world.Civic.Citizen[row] = c;
            world.Civic.Household[row] = hh;
            world.Civic.ProgressAt[row] = new Ticks(20);
            world.Civic.RoutineAt[row] = new Ticks(40);
        }

        // Two active rows -> exercises civic.active_prev and civic.active_next.
        for (int i = 0; i < 2; i++)
        {
            Handle<Citizen> c = world.CreateCitizen(hh);
            int row = world.Civic.Rows.Resolve(world.Civic.Rows.Allocate());
            world.Civic.Citizen[row] = c;
            world.Civic.Household[row] = hh;
            world.Civic.Stage[row] = (byte)VisitStage.Waiting;
            world.Civic.ProgressAt[row] = new Ticks(30);
        }

        // Two unregistered citizens -> exercises citizen.unregistered_civic_prev/next.
        world.CreateCitizen(hh);
        world.CreateCitizen(hh);

        // Two care history rows -> exercises care_history.fifo_prev/next.
        world.CareHistory.Rows.Allocate();
        world.CareHistory.Rows.Allocate();

        world.RebuildDerived();
        return world;
    }

    /// <summary>One column's identity and what its storage folded to.</summary>
    private readonly record struct ColumnFold(string Name, Disposition Disposition, ulong Fold);

    /// <summary>
    /// The audit's verdict over one world: which derived columns failed to come back, and which the
    /// world never populated in the first place.
    /// </summary>
    private readonly record struct Audit(string[] Diverged, string[] Unexercised, string[] Derived);

    /// <summary>
    /// Every derived column in a world stepped for a while comes back from a rebuild unchanged.
    /// </summary>
    /// <remarks>
    /// Over a <b>stepped</b> world rather than a freshly built one, per <c>RoadGraph.cs:55-64</c>: a
    /// derived structure reads as <em>absent</em> rather than <em>stale</em> before its first rebuild,
    /// and absent is the state every guard is written against. The Tick counts are three different
    /// cities — one before the Zone Rules have demolished anything, one after, and one past a whole
    /// Day so the commute roster has been through every bucket.
    /// </remarks>
    [Theory]
    [InlineData(64)]
    [InlineData(512)]
    [InlineData(2048)]
    public void Every_derived_column_rebuilds_to_the_value_it_had(int ticks)
    {
        Audit audit = Run(Stepped(ticks));

        Assert.Empty(audit.Diverged);
    }

    /// <summary>The same claim over the golden fixture, which is built by hand rather than stepped.</summary>
    /// <remarks>
    /// It is the world every hash baseline is recorded from, and it is built to exercise the fold's
    /// awkward cases — both intrusive lists populated, a Household and a Citizen destroyed, handle
    /// columns pointing across tables — which is exactly the shape a rebuild is most likely to get
    /// wrong.
    /// </remarks>
    [Fact]
    public void Every_derived_column_rebuilds_to_the_value_it_had_on_the_golden_fixture()
    {
        Audit audit = Run(GoldenFixtures.Build());

        Assert.Empty(audit.Diverged);
    }

    /// <summary>
    /// A rebuild writes no saved state, which is the other half of the declaration and is free to
    /// check here.
    /// </summary>
    /// <remarks>
    /// <b>A rebuild that moved a saved column would be a defect the State Hash reports only after a
    /// load</b> — the world would be self-consistent and would have quietly become a different city.
    /// The audit already folds every column; asserting the saved ones did not move costs nothing and
    /// covers a failure nothing else in the suite is watching for.
    /// </remarks>
    [Fact]
    public void Rebuilding_writes_no_saved_state()
    {
        World world = Stepped(512);

        ulong before = world.HashState();
        world.RebuildDerived();

        Assert.Equal(before, world.HashState());
    }

    /// <summary>
    /// Every derived column in the build is exercised by at least one of the worlds above — asserted
    /// by name, because a column no fixture populates is a column this audit does not cover.
    /// </summary>
    /// <remarks>
    /// <b>The count is asserted too, and upward as well as downward.</b> A new derived column that no
    /// world here populates fails this test on the day it is declared, which is the point: the
    /// alternative is coverage that quietly shrinks while every test stays green — slice 10 task 11's
    /// finding, and the reason milestone 8 exists third rather than sixteenth. ⚠ <b>The scoping
    /// survey's hand count said 28 derived columns; there were 33, and there are 32 now that
    /// <c>layer_cell.pollution_pass</c> is <see cref="Disposition.Scratch"/></b>. This test is what
    /// produces the number, so nobody has to trust a hand count again.
    /// </remarks>
    [Fact]
    public void Every_derived_column_is_exercised_by_some_world()
    {
        Audit[] audits =
        [
            Run(Stepped(64)),
            Run(Stepped(512)),
            Run(Stepped(2048)),
            Run(Declining(8192)),
            Run(Severed()),
            Run(Stocked()),
            Run(Orphaned()),
            Run(GoldenFixtures.Build()),
            Run(Attracted()),
            Run(Attracted(512)),
            Run(PaintedGround()),
            Run(Borough.Tests.Rules.ExpiryTests.Spoiling()),
            Run(Borough.Tests.Rules.ServiceImportTests.Contracted()),
            Run(Borough.Tests.Utilities.UtilityBillingTests.Billed()),
            Run(PendingMovement()),
            Run(PendingCivicAndShopping()),
            Run(CivicState()),
            Run(OwnedMultipleLots()),
            Run(LabourAccrualState()),
        ];

        string[] all = audits[0].Derived;
        Assert.All(audits, audit => Assert.Equal(all, audit.Derived));

        List<string> never = [];
        foreach (string column in all)
        {
            bool exercised = false;
            foreach (Audit audit in audits)
            {
                if (!Array.Exists(audit.Unexercised, name => name == column))
                {
                    exercised = true;
                    break;
                }
            }

            if (!exercised)
            {
                never.Add(column);
            }
        }

        // The one column no world can exercise, named with the test that covers it instead rather
        // than excused. adr/0007's hole: road_segment.fidelity is written to a constant zero
        // everywhere in src/ and tests/, so a zeroing corruption cannot move it and no fixture can
        // make it non-zero until milestone 22. Road_segment_fidelity_is_still_rebuilt_to_a_constant_zero
        // covers it with a NON-zero fill, which is strictly stronger than anything this loop can do.
        Assert.Equal(["road_segment.fidelity"], never);

        // 33 columns were declared Derived before milestone 8 task 1 and 32 after, because
        // layer_cell.pollution_pass became Disposition.Scratch. Both numbers are the machine's; the
        // scoping survey's hand count said 28 across 9 tables, and it is the count that was wrong
        // rather than the tables. Asserting it pins the coverage in both directions -- a new derived
        // column no world here populates fails this test on the day it is declared.
        //
        // 35 as of milestone 7, which brought three: building.car_park and car_park.capacity, both
        // exercised the day they were declared, and car_park.segment_next, which was not.
        //
        // ⚠ The third is why this assertion exists. It is the element side of the Parking Shed's
        // supply index, and it was declared Derived while the structure deriving it -- a
        // CarParkResidency -- lived in the test fixtures rather than in the World. So RebuildDerived
        // did not rebuild it, and every shed in a loaded world would have come back empty. Nothing
        // read the column yet, so no other test in either milestone could have failed; the two
        // branches were green apart and red together. ***A structure that lives outside the world is
        // not derived state however it is declared***, and the coverage assertion earned itself on
        // the first foreign column it ever saw.
        //
        // 38 as of the milestone 7 / milestone 10 merge, 2026-08-19: milestone 10 task 4b brought
        // three more -- building.business_head, building.business_tail and business.building_next --
        // and the two sets are disjoint, so the counts add. ⚠ Each branch wrote 35 and each was right
        // about its own tree, which is the sentence above happening to the assertion rather than to a
        // column: ***a count of a whole is a fact no single branch holds***, and only the merge can
        // take it.
        //
        // 40 as of milestone 25 task 1, 2026-08-23: adr/0143 makes household.balance and
        // business.balance DERIVED, where both were saved. An Occupant now owns a LIST of Bins --
        // adr/0141, a Bin belongs to the Occupant whose leaving would empty it -- and the balance is
        // one entry in it, so a second saved handle to the same Bin would be two saved facts that can
        // disagree. ⚠ The list itself is SAVED and adds nothing here: a tenant-owned Bin names no
        // owner, so its membership is recoverable from nothing and it fails this audit's premise
        // rather than passing it.
        // 40 -> 41: business.pool_slot, milestone 25 task 5. The reverse index into the unpremised
        // pool, derived for HouseholdTable.PoolSlot's reason -- the pool table is the saved truth and
        // a saved reverse index would be a second fact free to disagree with it.
        // 41 -> 45: lot.parcel_east, parcel_north, parcel_wide and parcel_deep, plans/0052 stage 1.
        // The ground a Lot holds, derived on the epoch from the block's saved pattern and the lattice
        // -- adr/0078's argument for frontage, applied to the thing that argument refused a KEY for.
        // ⚠ THESE FOUR ARE EXACTLY WHAT THIS AUDIT EXISTS FOR. Rows.Derived allocates a column and
        // does not make anything rebuild it, and four columns declared with nothing populating them
        // would load a world in which every Building covered no ground and nothing anywhere failed.
        // 45 -> 49: lot.footprint_east, footprint_north, footprint_wide and footprint_deep,
        // plans/0053. The part of the parcel with a wall on it, which is what Sealing takes and what
        // the shell draws -- and which had been TWO different rectangles, the core sealing the whole
        // holding and the shell drawing about half of it.
        //
        // 🔴 49 -> 41: ALL NINE LOT-GROUND COLUMNS WENT BACK TO SAVED, and this audit is what said
        // they had to (plans/0053). The four parcel columns came here in stage 1 on a good argument
        // -- the ground is a function of the block's pattern and the lattice, so a saved copy would
        // be a second fact free to disagree. What that argument missed is that the FUNCTION HAS AN
        // INPUT A LOT MAY NOT HAVE: frontage. An unfronted Lot -- LotTable.Create makes them, and so
        // does SyntheticCity's degenerate branch -- has no block, so its ground cannot be recomputed
        // from anything, and a rebuild that cleared it was DELETING state rather than recomputing it.
        //
        // ⚠ It went unnoticed for exactly as long as nothing read the ground. Occupancy divides it
        // now, so the failure is a Building that quietly holds nobody after a reload -- and THIS TEST
        // named it the same afternoon, by the mechanism it was written for: clear, rebuild, compare.
        // ***A column is derived when the derivation's inputs are always present, and never merely
        // when a derivation exists.*** adr/0079's shape one table over: a Lot keeps ground its
        // lattice no longer explains, exactly as a Building keeps an Address it can no longer reach.
        //
        // 41 -> 44: hinterland.group_head, hinterland.group_tail and hinterland_population.group_next,
        // plans/0045 row 31 task 2. The per-edge list of compositions standing behind a map edge,
        // derived because every insert is ordered by slot -- so a rebuild reproduces the ORDER and not
        // merely the membership, which is CarParkResidency's test and the one an appending rebuild
        // fails the moment the free list recycles a slot.
        //
        // ⚠ All three needed a fixture named for them, which is this audit's standing corollary: the
        // rows are created by DECLARATION -- World's constructor reads [[hinterland.population]] --
        // and attracted.toml is the only shipped file stating one. Every world above holds four empty
        // Hinterland rows, so all three columns were unexercised the day they were declared.
        //
        // 44 -> 47: hinterland.gate_head, hinterland.gate_tail and building.gate_next, row 31 task 4.
        // The doors standing on one edge, derived for the composition list's reason exactly -- the
        // insert is ordered by slot, so the round-robin over an edge's gates reads an order a rebuild
        // reproduces rather than the order the player happened to build them in.
        // Geographic permission page links are populated by PaintedGround.
        // Lot use and block use/band summaries are rebuilt from geographic permissions.
        // bin.expiry_row is populated by ExpiryTests.Spoiling.
        // 52 -> 56: building.unit_head, building.unit_tail, unit.tenant and unit.building_next. The
        // Units of each Building and the Business holding each, rebuilt from unit.building and
        // business.unit.
        // 56 -> 57: lot.podium_storeys, drawn for every live Lot, so any world with Lots exercises it.
        //
        // 57 -> 55: lot.frontage_slot and lot.frontage_offset went to SAVED as a severable Segment
        // handle and an offset (adr/0174). Freeform Streets have no lattice line to run the old
        // derivation backwards from, and a nearest-Segment search is ambiguous at corners and on
        // curves -- so the Lot holds the contact and every Street edit migrates the Lots it touches.
        // ⚠ What stays derived is the per-Segment claim mask, which lives outside any table and is
        // therefore outside this audit, exactly as CarParkResidency is.
        //
        // 55 -> 56: road_segment.centerline, the arc rebuilt from a Segment's Nodes and its saved
        // sagitta (adr/0174). Every world with a Segment exercises it.
        //
        // 56 -> 54: block.zone and block.band went with the block table. A block is a face of the
        // Street graph, and its zoning is read from the permission paint (adr/0174).
        //
        // 54 -> 57: business.contract_head, business.contract_tail and service_contract.buyer_next,
        // each firm's list of service contracts (adr/0179). The serviced world exercises all three.
        //
        // 57 -> 59 adds building.utility_bill_head and utility_bill.next (10/20/2026).
        // UtilityBillingTests.Billed populates the per-Building Utility billing lists.
        // 59 -> 60 adds lot.frontage_next, the Segment -> Lots intrusive list threaded by Frontage (Lane 6).
        // 60 -> 63 adds traveller.wheel_next, trip.ended_prev and trip.ended_next (Lane 1A-2).
        // 63 -> 72 adds citizen.civic_row, household.family_care_row, household.shopping_row,
        // civic.retire_prev/next, family_care.retire_prev/next, and shopping.retire_prev/next (Lane 1A-3).
        // 72 -> 76 adds civic.progress_next, civic.routine_next, and care_history.fifo_prev/next (Lane 1A-4).
        // 76 -> 79 adds household.owned_lot_head, household.owned_lot_tail and lot.owner_next (Lane 5A-2).
        // 79 -> 73 removes civic/family_care/shopping retire_prev/retire_next via eager retirement (Lane 1B).
        // 73 -> 80 adds citizen.labour_counted_rate, citizen.shift_edge_at/next, business.on_duty_labour_rate,
        // business.labour_wake_at/next, and bin.labour_owner (Lane 1B).
        // Active rosters (LiveTravellers, ShoppingActive, CivicActive, UnregisteredCivic)
        // live in DerivedSlotBitset instances audited explicitly above.
        Assert.Equal(80, all.Length);
        Assert.Single(ScratchColumns(Stepped(0)));
    }

    /// <summary>
    /// <c>road_segment.fidelity</c> rebuilds to a constant zero, and the day that stops being true is
    /// a red test rather than a divergence.
    /// </summary>
    /// <remarks>
    /// <c>adr/0007</c>'s named hole. <c>RoadGraph.cs:343</c> writes the zero deliberately <em>"rather
    /// than left alone so that a rebuild is idempotent over a column somebody may later start
    /// writing"</em> — this task's whole premise, reached from the other side. So it passes the audit
    /// today <b>by intent</b>, and it stops passing the moment milestone 22 writes real Stress into
    /// it, at which point the rebuild would silently zero a live value. Asserting the constant now is
    /// what turns that day into a failing test instead of a load that quietly loses the field.
    /// </remarks>
    [Fact]
    public void Road_segment_fidelity_is_still_rebuilt_to_a_constant_zero()
    {
        World world = Stepped(512);
        RoadSegmentTable segments = world.Roads.Segments;

        Assert.True(segments.Rows.SlotCount > 0);

        segments.Fidelity.Span.Fill(0xAB);
        world.RebuildDerived();

        foreach (byte fidelity in segments.Fidelity.Span)
        {
            Assert.Equal(0, fidelity);
        }
    }

    [Fact]
    public void Traffic_presence_mask_rebuilds_after_corruption_without_saved_writes()
    {
        World world = Stepped(0);
        RoadGraph graph = world.Roads;
        int moving = Enumerable.Range(0, graph.Segments.Rows.SlotCount)
            .First(graph.Segments.Rows.IsLive);
        graph.Segments.VolumeForward[moving] = 1;
        var presence = new TrafficPresence();
        Tiles range = world.Rules.Layers.Desirability.NoiseSource.Range;
        presence.Rebuild(graph, range);
        bool[] original = presence.Mask.ToArray();
        Assert.Contains(true, original);
        Assert.Contains(false, original);
        ulong saved = world.HashState();

        // The pass-scoped mask lives outside Rows, so audit both corruption directions explicitly.
        presence.Mask.Fill(true);
        presence.Rebuild(graph, range);
        Assert.Equal(original, presence.Mask.ToArray());
        presence.Mask.Clear();
        presence.Rebuild(graph, range);
        Assert.Equal(original, presence.Mask.ToArray());
        Assert.Equal(saved, world.HashState());

        graph.Segments.VolumeForward[moving] = 0;
        presence.Rebuild(graph, range);
        Assert.False(presence.AnyTraffic);
        Assert.DoesNotContain(true, presence.Mask.ToArray());
    }

    /// <summary>
    /// The Pool-to-network index rebuilds, over a load that starts without one.
    /// </summary>
    /// <remarks>
    /// <b>This audit's standing corollary, which the Parking Shed earned</b>: a structure living
    /// outside <c>Rows</c> is outside the column sweep however it is declared, so it needs a test
    /// named for it. The index maps a District Pool row to its Utility network, it is rebuilt from
    /// the networks' own saved handles, and <see cref="World.RebuildDerived"/> is the only thing that
    /// builds it — so a load does the clearing this audit does by hand everywhere else.
    /// </remarks>
    [Fact]
    public void The_pool_to_network_index_rebuilds_over_a_load()
    {
        World world = Borough.Tests.Utilities.PowerDeliveryTests.Delivering();
        var file = new Borough.Tests.Persistence.MemorySave();

        SaveFile.Write(world, 1, file);

        World loaded = SaveFile.Read(file, world.Rules, out _);
        int found = 0;

        Assert.True(world.UtilityFlows.Rows.LiveCount > 0);

        for (int pool = 0; pool < world.DistrictPools.Rows.SlotCount; pool++)
        {
            if (!world.DistrictPools.Rows.IsLive(pool))
            {
                continue;
            }

            int row = world.UtilityNetwork.UtilityFlowOfPool(pool);

            Assert.Equal(row, loaded.UtilityNetwork.UtilityFlowOfPool(pool));

            if (row != Rows.NoSlot)
            {
                found++;
            }
        }

        Assert.Equal(world.UtilityFlows.Rows.LiveCount, found);
        Assert.Equal(world.HashState(), loaded.HashState());
    }

    /// <summary>
    /// <see cref="ServiceAllowanceIndex"/> rebuilds identically over save/reload and preserves
    /// ascending allowance-row slot order per service without mutating saved state.
    /// </summary>
    [Fact]
    public void Service_allowance_index_rebuilds_identically_over_a_load_and_slot_reuse()
    {
        World world = Borough.Tests.Rules.LocalServiceTests.Supplied();
        Ruleset rules = world.Rules;

        Assert.True(world.ServiceAllowances.Rows.LiveCount > 0, "no office produced a service allowance.");

        ulong savedBefore = world.HashState();

        var file = new Borough.Tests.Persistence.MemorySave();
        SaveFile.Write(world, 1, file);
        World loaded = SaveFile.Read(file, world.Rules, out _);

        Assert.Equal(savedBefore, loaded.HashState());

        for (int s = 1; s <= rules.ResourceCount; s++)
        {
            var service = new ResourceId((ushort)s);
            List<int> liveList = [];
            List<int> loadedList = [];

            for (int r = world.ServiceAllowanceIndex.FirstForService(world, service);
                r != Rows.NoSlot;
                r = world.ServiceAllowanceIndex.NextForService(r))
            {
                liveList.Add(r);
            }

            for (int r = loaded.ServiceAllowanceIndex.FirstForService(loaded, service);
                r != Rows.NoSlot;
                r = loaded.ServiceAllowanceIndex.NextForService(r))
            {
                loadedList.Add(r);
            }

            Assert.Equal(liveList, loadedList);

            for (int i = 1; i < liveList.Count; i++)
            {
                Assert.True(liveList[i] > liveList[i - 1], "per-service allowance list must stay ascending.");
            }
        }

        for (int row = 0; row < world.ServiceAllowances.Rows.SlotCount; row++)
        {
            if (!world.ServiceAllowances.Rows.IsLive(row)
                || !world.Businesses.Rows.TryResolve(world.ServiceAllowances.Provider[row], out int provider))
            {
                continue;
            }

            ResourceId service = world.ServiceAllowances.Service[row];
            Assert.Equal(row, world.FindAllowance(provider, service));
            Assert.Equal(row, loaded.FindAllowance(provider, service));
        }

        // Exercise RebuildDerived after invalidation and verify saved state is untouched.
        loaded.ServiceAllowanceIndex.Invalidate();
        loaded.RebuildDerived();
        Assert.Equal(savedBefore, loaded.HashState());
    }

    /// <summary>
    /// A rebuild changes nothing a Utility settle then reads, so the Day's delivered fractions come
    /// out the same either way.
    /// </summary>
    /// <remarks>
    /// The sibling of <see cref="Rebuilding_writes_no_saved_state"/> for the one mechanism that reads
    /// a derived index and then writes saved state through it. Both worlds are stopped on the Tick
    /// their settle runs, so the single <c>Step</c> below is the settle and nothing else.
    /// </remarks>
    [Fact]
    public void A_rebuild_does_not_change_what_the_next_settle_produces()
    {
        var plain = Borough.Tests.Utilities.PowerDeliveryTests.Settling();
        var rebuilt = Borough.Tests.Utilities.PowerDeliveryTests.Settling();

        Assert.True(plain.World.UtilityFlows.Rows.LiveCount > 0);
        Assert.Equal(plain.World.HashState(), rebuilt.World.HashState());

        rebuilt.World.RebuildDerived();

        Assert.Equal(plain.World.HashState(), rebuilt.World.HashState());

        plain.Simulation.Step(default);
        rebuilt.Simulation.Step(default);

        Assert.Equal(plain.World.HashState(), rebuilt.World.HashState());
    }

    /// <summary>
    /// The obligation <see cref="Disposition.Scratch"/> carries: nothing reads a scratch column
    /// outside the phase that wrote it, so its content cannot reach the State Hash.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is what the rebuild audit's exemption is paid for with.</b> Skipping a column because
    /// its declaration says to is only honest if the declaration is checked, and an exemption list in
    /// a test could never assert this — it would say <em>do not look at this one</em> where this says
    /// <em>it cannot matter what is in it</em>. Filling the column with garbage on every Tick and
    /// getting the same hash trace is the whole claim.
    /// </para>
    /// <para>
    /// <b>The scratch set is asserted by name so this test cannot rot.</b> A second scratch column
    /// declared later fails here rather than being silently unexercised, which forces its author to
    /// extend the fill — the typed write below is deliberate, since a type-erased one is milestone 8
    /// task 2's and this task must not depend on the format.
    /// </para>
    /// </remarks>
    [Fact]
    public void Scratch_content_cannot_reach_the_state_hash()
    {
        Assert.Equal(["layer_cell.pollution_pass"], ScratchColumns(Stepped(0)));

        const int Ticks = 256;

        ulong[] clean = Trace(Ticks, scribble: false);
        ulong[] scribbled = Trace(Ticks, scribble: true);

        Assert.Equal(clean, scribbled);
    }

    /// <summary>
    /// <see cref="Stepped"/>'s world with decline in it, run long enough for a Building to be
    /// condemned and its Household to be turned out into the Unplaced Pool.
    /// </summary>
    /// <remarks>
    /// 🔴 <b>Added by milestone 17 because <c>household.pool_slot</c> stopped being exercised by
    /// anything.</b> <c>adr/0164</c> moved decline out of <c>minimal.toml</c>, which is
    /// <see cref="GoldenFixtures.Rules"/> and therefore every <see cref="Stepped"/> world — so no
    /// fixture here evicted anybody and the column went uncovered <em>with every other test in this
    /// class still green</em>.
    /// <para>
    /// ⚠ <b>This is the audit doing its job and not a bug in it.</b> The class exists to name a
    /// derived column no world populates, and it named one the day one appeared. What is worth
    /// keeping is the shape: <em>coverage here is a property of the FIXTURES, so a Ruleset edit
    /// three directories away can silently shrink it</em>, and only this test says so.
    /// </para>
    /// <para>
    /// ⚠ <b>8,192 Ticks is derived and not chosen</b> — <c>declining.toml</c> condemns on a 2-Day
    /// threshold and collapses a Day later, so nothing is turned out before 4,096 Ticks and this is
    /// the first round number with a whole cycle of headroom past that.
    /// </para>
    /// </remarks>
    private static World Declining(int ticks)
    {
        var key = WorldKey.FromSeed(GoldenFixtures.Seed);
        var world = new World(GoldenFixtures.Population, GoldenFixtures.DecliningRules());

        var simulation = new Simulation(world, key) { VerifyDecideWritesNothing = false };

        SyntheticCity.PopulateInto(world, key, new Ticks(0));

        for (int tick = 0; tick < ticks; tick++)
        {
            simulation.Step(default);
        }

        return world;
    }

    /// <summary>Steps a real city, so the derived structures are populated and have been maintained.</summary>
    private static World Stepped(int ticks)
    {
        var key = WorldKey.FromSeed(GoldenFixtures.Seed);
        var world = new World(GoldenFixtures.Population, GoldenFixtures.Rules());

        var simulation = new Simulation(world, key)
        {
            // O(world) twice per Tick against a phase meant to be O(woken); the guard has its own
            // tests and this one is about the rebuild.
            VerifyDecideWritesNothing = false,
        };

        SyntheticCity.PopulateInto(world, key, new Ticks(0));

        for (int tick = 0; tick < ticks; tick++)
        {
            simulation.Step(default);
        }

        return world;
    }

    /// <summary>
    /// A city the pedestrian network is cut in two by, which is the only world here that puts a
    /// non-zero value in a connectivity label.
    /// </summary>
    /// <remarks>
    /// <b>⚠ The audit's corruption is a zeroing one, so a column whose correct value is all zeroes is
    /// invisible to it — and that is exactly what a connectivity label looks like in a connected
    /// city.</b> <c>RoadConnectivity.Label</c> numbers components from 0, so a city in one piece
    /// labels every live node <c>0</c>: clearing the column changes nothing, rebuilding it changes
    /// nothing, and the audit would report a pass it had not earned. <c>rulesets/severance.toml</c>
    /// exists because <c>minimal.toml</c> cannot demonstrate Severance and that is measured — so the
    /// file written to make a <em>reading</em> possible is the file that makes this <em>test</em>
    /// possible, for the same underlying reason.
    /// </remarks>
    private static World Severed()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Rulesets", "severance.toml");
        RulesetLoadResult loaded = RulesetLoader.Load(path);

        Ruleset rules = loaded.Ruleset
            ?? throw new InvalidOperationException(
                $"{path} was refused, so the severance world cannot be built:\n{loaded.Describe()}");

        var key = WorldKey.FromSeed(GoldenFixtures.Seed);
        var world = new World(GoldenFixtures.Population, rules);

        SyntheticCity.PopulateInto(world, key, new Ticks(0));

        // The reading this world exists for. If it ever comes back in one piece the Ruleset has
        // stopped severing, and the coverage assertion above would start passing for the wrong
        // reason -- so it is asserted here rather than assumed.
        Assert.True(
            world.Roads.Connectivity.FootComponents > 1,
            "severance.toml no longer severs, so the connectivity labels are all zero again.");

        return world;
    }

    /// <summary>
    /// A city whose Buildings hold <b>two Bins each</b>, which no shipped Ruleset produces any more.
    /// </summary>
    /// <remarks>
    /// <b>⚠ It exists because <c>adr/0141</c> emptied the only fixture that walked
    /// <c>bin.bin_next</c>.</b> Every shipped dwelling declares <c>sundries</c> and <c>repairs</c>;
    /// milestone 25 moved <c>sundries</c> to the tenant, so a Building holds <b>one</b> Bin in every
    /// world the simulation builds on its own and the link in its Bin list is never written. ***The
    /// column stayed derived, stayed rebuilt and stayed correct, and stopped being provable*** — which
    /// is the failure this test exists to name, arriving as a side effect of a change three files
    /// away. <c>TestRulesets.Stocked</c> says why the repair is a fixture rather than a second Bin on
    /// a shipped kind.
    /// </remarks>
    private static World Stocked()
    {
        var key = WorldKey.FromSeed(GoldenFixtures.Seed);
        var world = new World(GoldenFixtures.Population, TestRulesets.Stocked);

        for (int i = 0; i < 4; i++)
        {
            Handle<Lot> lot = world.Lots.Create(new Tiles(i * 3), new Tiles(i * 5), zone: 1);

            world.CreateBuilding(lot, kind: 1, new Ticks(0), key);
        }

        return world;
    }

    /// <summary>A world whose map edges have Households standing behind them.</summary>
    /// <remarks>
    /// No population command is needed: Outside tables are seeded by World construction.
    /// </remarks>
    private static World Attracted() => new(GoldenFixtures.Population, Shipped("attracted.toml"));

    /// <summary>Loads one of the Rulesets the build copies next to the test assembly.</summary>
    private static Ruleset Shipped(string file)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Rulesets", file);
        RulesetLoadResult loaded = RulesetLoader.Load(path);

        return loaded.Ruleset
            ?? throw new InvalidOperationException(
                $"{path} was refused, so the world cannot be built:\n{loaded.Describe()}");
    }

    /// <summary>The same world with a city in it, so its edges have doors on them.</summary>
    /// <remarks>
    /// Exercise rebuilds with active immigration state as well as a newly constructed World.
    /// </remarks>
    private static World Attracted(int ticks)
    {
        var key = WorldKey.FromSeed(GoldenFixtures.Seed);
        var world = new World(GoldenFixtures.Population, Shipped("attracted.toml"), key);

        SyntheticCity.PopulateInto(world, key, Ticks.Zero);
        RaiseSecondGate(world, MapEdge.West, key);

        var simulation = new Simulation(world, key) { VerifyDecideWritesNothing = false };

        for (int tick = 0; tick < ticks; tick++)
        {
            simulation.Step(default);
        }

        return world;
    }

    /// <summary>
    /// Puts a second door on one edge, so the gate list has a link in it rather than a single head.
    /// </summary>
    private static void RaiseSecondGate(World world, MapEdge edge, WorldKey key)
    {
        byte kind = 0;

        for (int declared = 1; declared <= world.Rules.KindCount; declared++)
        {
            if (world.IsOutsideConnection((byte)declared))
            {
                kind = (byte)declared;
                break;
            }
        }

        if (kind == 0)
        {
            throw new InvalidOperationException("this Ruleset declares no Outside Connection.");
        }

        for (int lot = 0; lot < world.Lots.Rows.SlotCount; lot++)
        {
            if (world.Lots.Rows.IsLive(lot)
                && world.Lots.IsVacant(lot)
                && world.EdgeOf(lot) == edge)
            {
                world.CreateBuilding(world.Lots.Rows.At(lot), kind, Ticks.Zero, key);
                return;
            }
        }

        throw new InvalidOperationException($"no vacant Lot stands on the {edge} edge.");
    }

    /// <summary>
    /// A world holding one Business in the unpremised pool, its premises demolished under it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It exists because milestone 25 task 5 gave <c>BusinessTable</c> a <c>pool_slot</c>, and
    /// nothing the simulation builds on its own can populate it.</b> The column is the reverse index
    /// into the unpremised pool, rebuilt from that pool's saved rows — so exercising it needs a
    /// Business that has actually lost its premises, and ***nothing creates a Business at all***
    /// (<c>World.CreateBusiness</c> has no <c>src/</c> caller until milestone 27 task 8). ⚠ <b>This
    /// test caught it on the first run</b>, which is the third time in two milestones: <c>bin.bin_next</c>
    /// in task 2, <c>car_park.segment_next</c> at milestone 7, and now this.
    /// </para>
    /// <para>
    /// <b>Demolition rather than a hand-written pool row, because the pool is not public state a test
    /// should be able to forge.</b> Going through <c>DestroyBuilding</c> exercises the path the
    /// simulation would take and asserts nothing about it — ***a fixture that writes the answer it is
    /// checking for is a fixture that cannot fail.***
    /// </para>
    /// </remarks>
    private static World Orphaned()
    {
        var world = new World(1_000, GoldenFixtures.Rules());

        Handle<Lot> lot = world.Lots.Create(new Tiles(1), new Tiles(2), zone: 1);
        Handle<Building> premises = world.Buildings.Create(world.Lots, lot, kind: 1);

        world.CreateBusiness(premises);
        world.DestroyBuilding(premises, Ticks.Zero);

        return world;
    }

    /// <summary>A hash trace, optionally filling every scratch column with garbage each Tick.</summary>
    private static ulong[] Trace(int ticks, bool scribble)
    {
        var key = WorldKey.FromSeed(GoldenFixtures.Seed);
        var world = new World(GoldenFixtures.Population, GoldenFixtures.Rules());

        var simulation = new Simulation(world, key) { VerifyDecideWritesNothing = false };

        SyntheticCity.PopulateInto(world, key, new Ticks(0));

        ulong[] trace = new ulong[ticks];

        for (int tick = 0; tick < ticks; tick++)
        {
            if (scribble)
            {
                // Deliberately not zero and deliberately varying, so a phase that reads this before
                // writing it reads something different on every Tick rather than something stable.
                world.Layers.Cells.PollutionPass.Span.Fill(unchecked(0x5A5A_5A5A + tick));
            }

            simulation.Step(default);
            trace[tick] = world.HashState();
        }

        return trace;
    }

    /// <summary>
    /// Corrupts every derived column, rebuilds, and reports what did not come back.
    /// </summary>
    private static Audit Run(World world)
    {
        ColumnFold[] original = FoldEachColumn(world);

        ClearDerived(world);
        ColumnFold[] cleared = FoldEachColumn(world);

        world.RebuildDerived();
        ColumnFold[] rebuilt = FoldEachColumn(world);

        List<string> diverged = [];
        List<string> unexercised = [];
        List<string> derived = [];

        for (int i = 0; i < original.Length; i++)
        {
            if (original[i].Disposition != Disposition.Derived)
            {
                continue;
            }

            derived.Add(original[i].Name);

            // Clearing a column that was already zero proves nothing about the rebuild, so it is
            // reported rather than counted as a pass.
            if (cleared[i].Fold == original[i].Fold)
            {
                unexercised.Add(original[i].Name);
            }

            if (rebuilt[i].Fold != original[i].Fold)
            {
                diverged.Add(original[i].Name);
            }
        }

        return new Audit([.. diverged], [.. unexercised], [.. derived]);
    }

    /// <summary>Every column of every table, folded on its own so a mismatch has a name.</summary>
    /// <remarks>
    /// <c>Rows.FoldAll</c> folds a whole table into one number, which answers <em>did anything
    /// change</em> and cannot answer <em>what</em>. A per-column fold is the same arithmetic read at
    /// the granularity the audit has to report at.
    /// </remarks>
    private static ColumnFold[] FoldEachColumn(World world)
    {
        List<ColumnFold> folds = [];

        foreach (Rows table in world.Tables)
        {
            foreach (Column column in table.Columns)
            {
                ulong hash = 0;
                column.Fold(ref hash, table.SlotCount);
                folds.Add(new ColumnFold(
                    $"{table.Name}.{column.Name}", column.Disposition, hash));
            }
        }

        return [.. folds];
    }

    /// <summary>Zeroes every derived column, leaving saved and scratch storage alone.</summary>
    private static void ClearDerived(World world)
    {
        foreach (Rows table in world.Tables)
        {
            foreach (Column column in table.Columns)
            {
                if (column.Disposition != Disposition.Derived)
                {
                    continue;
                }

                for (int slot = 0; slot < table.SlotCount; slot++)
                {
                    column.Clear(slot);
                }
            }
        }
    }

    /// <summary>The scratch columns declared anywhere in the world, by qualified name.</summary>
    private static string[] ScratchColumns(World world)
    {
        List<string> names = [];

        foreach (Rows table in world.Tables)
        {
            foreach (Column column in table.Columns)
            {
                if (column.Disposition == Disposition.Scratch)
                {
                    names.Add($"{table.Name}.{column.Name}");
                }
            }
        }

        return [.. names];
    }
}
