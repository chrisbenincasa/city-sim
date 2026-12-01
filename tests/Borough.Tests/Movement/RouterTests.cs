using Borough.Core;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;
using Borough.Formats;
using Borough.Tests.Persistence;
using Borough.Tests.Rules;
using Borough.Tests.Space;

namespace Borough.Tests.Movement;

public sealed class RouterTests
{
    [Theory]
    [InlineData(TravelMode.Foot, true)]
    [InlineData(TravelMode.Foot, false)]
    [InlineData(TravelMode.Car, true)]
    [InlineData(TravelMode.Car, false)]
    public void A_ceiling_matches_the_unbounded_search_within_it_and_refuses_above_it(
        TravelMode mode, bool heuristic)
    {
        World world = City();
        Address[] doors = Doors(world, 24);
        TravelTime crossing = world.Rules.Trips.CrossingCost;
        var free = new WalkScratch { UseHeuristic = heuristic };
        var capped = new WalkScratch { UseHeuristic = heuristic };
        int compared = 0, refused = 0;

        foreach (Address from in doors)
        {
            foreach (Address to in doors)
            {
                TravelTime cost = WalkRouting.Cost(world.Roads, mode, from, to, crossing, free, recordPath: true);
                int[] path = Arcs(free);
                if (cost.IsImpassable)
                {
                    Assert.True(WalkRouting.Cost(world.Roads, mode, from, to, crossing, capped,
                        maxCost: TravelTime.FromMinutes(10)).IsImpassable);
                    continue;
                }

                foreach (TravelTime ceiling in (TravelTime[])[cost, cost + new TravelTime(1), cost * 2])
                {
                    Assert.Equal(cost, WalkRouting.Cost(world.Roads, mode, from, to, crossing, capped,
                        recordPath: true, maxCost: ceiling));
                    Assert.False(capped.Capped);
                    Assert.Equal(free.Arrived, capped.Arrived);
                    Assert.Equal(path, Arcs(capped));
                    compared++;
                }

                if (cost.Raw > 0)
                {
                    Assert.True(WalkRouting.Cost(world.Roads, mode, from, to, crossing, capped,
                        recordPath: true, maxCost: cost - new TravelTime(1)).IsImpassable);
                    Assert.True(capped.Capped);
                    Assert.Equal(WalkScratch.NoNode, capped.Arrived);
                    refused++;
                }
            }
        }

        Assert.True(compared > 100 && refused > 30, $"compared {compared}, refused {refused}");
    }

    [Fact]
    public void A_cost_only_entry_serves_costs_and_a_path_query_upgrades_it()
    {
        World world = City();
        Address[] doors = Doors(world, 2);
        var router = new Router(world.Roads);
        TravelTime crossing = world.Rules.Trips.CrossingCost;
        var fresh = new WalkScratch();
        TravelTime expected = WalkRouting.Cost(world.Roads, TravelMode.Foot, doors[0], doors[1], crossing, fresh, recordPath: true);
        int[] arcs = Arcs(fresh);
        Assert.NotEmpty(arcs);

        Assert.Equal(expected, router.Cost(TravelMode.Foot, doors[0], doors[1], crossing));
        Assert.Equal(expected, router.Cost(TravelMode.Foot, doors[0], doors[1], crossing));
        Assert.Equal((1L, 1L), (router.Served, router.Searched));

        // A cost-only entry holds no path, so the first path query searches and upgrades it.
        Assert.Equal(expected, router.Route(TravelMode.Foot, doors[0], doors[1], crossing, out ReadOnlySpan<int> route));
        Assert.Equal(arcs, route.ToArray());
        Assert.Equal((1L, 2L), (router.Served, router.Searched));

        Assert.Equal(expected, router.Route(TravelMode.Foot, doors[0], doors[1], crossing, out route));
        Assert.Equal(arcs, route.ToArray());
        Assert.Equal(expected, router.Cost(TravelMode.Foot, doors[0], doors[1], crossing));
        Assert.Equal((3L, 2L), (router.Served, router.Searched));

        // The mode is part of the key.
        Assert.Equal(
            WalkRouting.Cost(world.Roads, TravelMode.Car, doors[0], doors[1], crossing, fresh),
            router.Cost(TravelMode.Car, doors[0], doors[1], crossing));
        Assert.Equal(3L, router.Searched);
    }

    [Fact]
    public void A_capped_entry_refuses_lower_ceilings_and_searches_again_for_a_higher_one()
    {
        World world = City();
        Address[] doors = Doors(world, 2);
        var router = new Router(world.Roads);
        TravelTime crossing = world.Rules.Trips.CrossingCost;
        TravelTime cost = WalkRouting.Cost(world.Roads, TravelMode.Foot, doors[0], doors[1], crossing, new WalkScratch());
        TravelTime low = cost - new TravelTime(1);

        Assert.True(router.Cost(TravelMode.Foot, doors[0], doors[1], crossing, low).IsImpassable);
        Assert.True(router.Cost(TravelMode.Foot, doors[0], doors[1], crossing, low).IsImpassable);
        Assert.True(router.Cost(TravelMode.Foot, doors[0], doors[1], crossing, TravelTime.Zero).IsImpassable);
        Assert.Equal((2L, 1L), (router.Served, router.Searched));

        Assert.Equal(cost, router.Cost(TravelMode.Foot, doors[0], doors[1], crossing, cost));
        Assert.Equal(2L, router.Searched);

        // The exact answer now serves every ceiling, refusing the ones below it.
        Assert.True(router.Cost(TravelMode.Foot, doors[0], doors[1], crossing, low).IsImpassable);
        Assert.Equal(cost, router.Cost(TravelMode.Foot, doors[0], doors[1], crossing));
        Assert.Equal((4L, 2L), (router.Served, router.Searched));
    }

    [Fact]
    public void A_road_edit_flushes_every_answer_the_old_graph_gave()
    {
        RoadGraph graph = RoadFixtures.Chain(24);
        var router = new Router(graph);
        var from = Address.On(0, new Tiles(4), StreetSide.Left);
        var to = Address.On(12, new Tiles(20), StreetSide.Right);
        TravelTime before = router.Route(TravelMode.Foot, from, to, TravelTime.Zero, out ReadOnlySpan<int> route);
        int[] arcs = route.ToArray();
        Assert.Equal(before, router.Cost(TravelMode.Foot, from, to, TravelTime.Zero));
        Assert.Equal(1L, router.Served);

        graph.RemoveSegment(22);

        var fresh = new WalkScratch();
        Assert.Equal(
            WalkRouting.Cost(graph, TravelMode.Foot, from, to, TravelTime.Zero, fresh, recordPath: true),
            router.Route(TravelMode.Foot, from, to, TravelTime.Zero, out route));
        Assert.Equal(Arcs(fresh), route.ToArray());
        Assert.Equal((1L, 2L), (router.Served, router.Searched));
        Assert.Equal(before, router.Cost(TravelMode.Foot, from, to, TravelTime.Zero));
        Assert.NotEmpty(arcs);

        // Severing the path is answered too, not served from the old graph.
        graph.RemoveSegment(6);
        Assert.True(router.Cost(TravelMode.Foot, from, to, TravelTime.Zero).IsImpassable);
    }

    [Fact]
    public void A_batch_folds_its_search_counters_exactly_as_the_serial_searches_would_count_them()
    {
        World world = City();
        Address[] doors = Doors(world, 12);
        TravelTime crossing = world.Rules.Trips.CrossingCost;
        var serialWork = new RouteWork();
        var batchWork = new RouteWork();
        int serialStarted = 0, batchStarted = 0;
        serialWork.ObserveSearchWith((_, _, _, _) => serialStarted++);
        batchWork.ObserveSearchWith((_, _, _, _) => batchStarted++);
        var serial = new Router(world.Roads);
        var parallel = new Router(world.Roads) { WorkerCount = 8 };

        parallel.BeginBatch();
        foreach (Address from in doors)
        {
            foreach (Address to in doors)
            {
                parallel.Enqueue(new RouteQuery(TravelMode.Foot, from, to, crossing, TravelTime.Impassable, false), batchWork);
            }
        }

        int searched = parallel.RunBatch();
        Assert.True(searched > 100);
        Assert.Equal(0, batchWork.Requests);

        int index = 0;
        foreach (Address from in doors)
        {
            foreach (Address to in doors)
            {
                TravelTime expected = serial.Cost(TravelMode.Foot, from, to, crossing, work: serialWork);
                Assert.Equal(expected, parallel.BatchCost(index++));
                Assert.Equal(expected, parallel.Cost(TravelMode.Foot, from, to, crossing, work: batchWork));
            }
        }

        Assert.Equal(0, parallel.Searched);
        Assert.Equal(serialWork.Requests, batchWork.Requests);
        Assert.Equal(serialWork.Searches, batchWork.Searches);
        Assert.Equal(serialWork.Settled, batchWork.Settled);
        Assert.Equal(serialWork.Pops, batchWork.Pops);
        Assert.Equal(serialWork.Pushes, batchWork.Pushes);
        Assert.Equal(serialStarted, batchStarted);
        Assert.True(batchWork.Settled > 0);
    }

    [Fact]
    public void The_routing_partition_is_rebuilt_on_read_and_never_by_an_edit()
    {
        RoadGraph graph = RoadFixtures.Chain(9);
        Assert.False(graph.PartitionCurrent);
        int count = graph.Partition.Count;
        Assert.True(graph.PartitionCurrent);

        graph.RemoveSegment(7);
        Assert.False(graph.PartitionCurrent);
        graph.RebuildDerived();
        Assert.False(graph.PartitionCurrent);

        Assert.True(graph.Partition.Count > 0);
        Assert.True(graph.PartitionCurrent);
        Assert.True(count > 0);
    }

    [Fact]
    public void Service_prefetch_and_shared_sibling_lists_preserve_every_tick()
    {
        string rules = CivicTests.Content.Replace("illness_per_thousand = 30", "illness_per_thousand = 0");
        var (serialWorld, serial) = CivicTests.Start(rules);
        var (parallelWorld, parallel) = CivicTests.Start(rules);
        parallel.RouteWorkerCount = 8;

        foreach (World world in (World[])[serialWorld, parallelWorld])
        {
            CivicTests.Place(world, 2);
            CivicTests.Place(world, 2);
            int born = 0;
            for (int slot = 0; slot < world.Households.Rows.SlotCount && born < 40; slot++)
            {
                if (!world.Households.Rows.IsLive(slot)) { continue; }
                Handle<Household> household = world.Households.Rows.At(slot);
                world.Bear(household);
                world.Bear(household);
                born += 2;
            }
        }

        Assert.Equal(serialWorld.HashState(), parallelWorld.HashState());
        long used = 0, prepared = 0;
        for (int i = 0; i < 3 * Ticks.PerDay; i++)
        {
            serial.Step(default);
            parallel.Step(default);
            Assert.Equal(serialWorld.HashState(), parallelWorld.HashState());
            Assert.Equal(default, serial.Services.LastBatch);
            used += parallel.Services.LastBatch.Used;
            prepared += parallel.Services.LastBatch.Prepared;
        }

        Assert.True(prepared > 0 && used > 0, $"prepared {prepared}, consumed {used} service routes");
        Assert.True(serial.Services.SiblingsShared > 0, "no sibling ever shared a list");
        Assert.Equal(serial.Services.SiblingsShared, parallel.Services.SiblingsShared);
        serial.CheckEndOfRun(); parallel.CheckEndOfRun();
    }

    private static World City()
    {
        var loaded = RulesetLoader.Load(Path.Combine(AppContext.BaseDirectory, "Rulesets", "stress-shopping.toml"));
        Assert.True(loaded.Ok, loaded.Describe());
        var key = WorldKey.FromSeed(0);
        var world = new World(1000, loaded.Ruleset!, key);
        SyntheticCity.PopulateInto(world, key, Ticks.Zero);
        return world;
    }

    // Spread across the slot range so the pairs cross the city rather than one street.
    private static Address[] Doors(World world, int count)
    {
        var doors = new List<Address>();
        var segments = new HashSet<int>();
        int slots = world.Buildings.Rows.SlotCount;
        for (int step = 0; step < slots && doors.Count < count; step++)
        {
            int b = (int)((long)step * 7919 % slots);
            if (!world.Buildings.Rows.IsLive(b)) { continue; }
            Address door = world.PedestrianAccessPoint(b);
            if (door.Exists && segments.Add(door.Segment)) { doors.Add(door); }
        }

        Assert.Equal(count, doors.Count);
        return [.. doors];
    }

    private static int[] Arcs(WalkScratch scratch)
    {
        int length = scratch.Arrived == WalkScratch.NoNode ? 0 : scratch.ArcsTo(scratch.Arrived, []);
        if (length <= 0) { return []; }
        var arcs = new int[length];
        scratch.ArcsTo(scratch.Arrived, arcs);
        return arcs;
    }
}
