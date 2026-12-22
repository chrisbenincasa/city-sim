using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Invariants;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Space;
using Borough.Core.Tables;
using Borough.Core.Movement;
using Borough.Core.Persistence;
using Borough.Formats;
using Borough.Tests.Persistence;

namespace Borough.Tests.Space;

/// <summary>
/// A freeform Street lay: exact joins, crossing splits, the <c>[roads]</c> minimums, sealing and the
/// Addresses a split carries along. <c>minimal.toml</c> gives a 12-Tile shortest Segment, a 30°
/// crossing and a 16-Tile radius.
/// </summary>
public sealed class FreeformLayTests
{
    private static World Fresh()
    {
        RulesetLoadResult result = RulesetLoader.Load(Path.Combine(AppContext.BaseDirectory, "Rulesets", "minimal.toml"));
        return new World(1_000, result.Ruleset ?? throw new InvalidOperationException(result.Describe()));
    }

    private static List<int> Live(RoadGraph roads)
    {
        var live = new List<int>();
        for (int slot = 0; slot < roads.Segments.Rows.SlotCount; slot++)
        {
            if (roads.Segments.Rows.IsLive(slot)) { live.Add(slot); }
        }

        return live;
    }

    private static (int East, int North) End(RoadGraph roads, Handle<RoadNode> node)
    {
        int slot = roads.Nodes.Rows.Resolve(node);
        return (roads.Nodes.East[slot].Raw, roads.Nodes.North[slot].Raw);
    }

    private static int Degree(RoadGraph roads, int east, int north) =>
        Live(roads).Count(s => End(roads, roads.Segments.NodeA[s]) == (east, north) || End(roads, roads.Segments.NodeB[s]) == (east, north));

    [Fact]
    public void A_lone_street_lays_one_segment_and_seals_its_ground()
    {
        World world = Fresh();
        Cells east = CellGrid.ToCellsClamped(new Tiles(1_050)), north = CellGrid.ToCellsClamped(new Tiles(1_000));
        int before = world.Layers.Sealing(east, north);

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));

        int segment = Assert.Single(Live(world.Roads));
        Assert.Equal(100, world.Roads.Segments.LengthTiles[segment].Raw);
        Assert.True(world.Layers.Sealing(east, north) > before);
    }

    [Fact]
    public void A_crossing_splits_both_streets_at_one_shared_node()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_050, 950, 1_050, 1_050, 0));

        Assert.Equal(4, Live(world.Roads).Count);
        Assert.Equal(4, Degree(world.Roads, 1_050, 1_000));
    }

    [Fact]
    public void An_end_on_a_street_splits_it_and_an_end_on_a_node_reuses_it()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_040, 1_000, 1_040, 1_060, 0));
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_100, 1_000, 1_150, 1_050, 0));

        Assert.Equal(4, Live(world.Roads).Count);
        Assert.Equal(3, Degree(world.Roads, 1_040, 1_000));
        Assert.Equal(2, Degree(world.Roads, 1_100, 1_000));
    }

    [Fact]
    public void A_curve_crossing_a_street_twice_cuts_it_in_three_and_moves_frontage_past_each_cut()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        int street = Assert.Single(Live(world.Roads));
        int lot = world.Lots.Rows.Resolve(world.Lots.Create(new Tiles(1_090), new Tiles(1_000), LotTable.Housing, StreetSide.Left));
        world.Lots.Front(lot, world.Roads.Segments.Rows.At(street), new Tiles(90));
        world.Frontage.Add(world.Lots, street, lot);
        world.LotsInCells.Add(world.Lots, lot);

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 990, 1_100, 990, 20 * Fixed.One));

        int fronting = world.Lots.FrontageOn(lot);
        Assert.NotEqual(street, fronting);
        StreetArc piece = world.Roads.Segments.Centerline[fronting];
        var at = piece.PointAt(world.Lots.FrontageOffset[lot].Raw * Fixed.One);
        Assert.InRange(at.East - (1_090L * Fixed.One), -2L * Fixed.One, 2L * Fixed.One);
        Assert.Equal(3, Live(world.Roads).Count(s => world.Roads.Segments.Centerline[s].IsStraight));
    }

    [Fact]
    public void A_split_moves_only_the_addresses_past_it_onto_the_created_segment()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        int street = Assert.Single(Live(world.Roads));
        int trip = world.Trips.Rows.Resolve(world.Trips.Create(world.Roads.Segments, TripPurpose.Shopping,
            Address.On(street, new Tiles(20), StreetSide.Left), Address.On(street, new Tiles(80), StreetSide.Left)));

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_050, 950, 1_050, 1_050, 0));

        Assert.Equal(street, world.Roads.Segments.Rows.Resolve(world.Trips.OriginSegment[trip]));
        Assert.Equal(20, world.Trips.OriginOffset[trip].Raw);
        int moved = world.Roads.Segments.Rows.Resolve(world.Trips.DestinationSegment[trip]);
        Assert.NotEqual(street, moved);
        var at = world.Roads.Segments.Centerline[moved].PointAt(world.Trips.DestinationOffset[trip].Raw * Fixed.One);
        Assert.Equal((1_080L * Fixed.One, 1_000L * Fixed.One), ((long)at.East, (long)at.North));
    }

    [Fact]
    public void A_lay_fronts_an_unfronted_lot_beside_it_only_on_the_lots_own_side()
    {
        World world = Fresh();
        int left = world.Lots.Rows.Resolve(world.Lots.Create(new Tiles(1_050), new Tiles(1_001), LotTable.Housing, StreetSide.Left));
        int right = world.Lots.Rows.Resolve(world.Lots.Create(new Tiles(1_030), new Tiles(1_001), LotTable.Housing, StreetSide.Right));
        world.LotsInCells.Add(world.Lots, left);
        world.LotsInCells.Add(world.Lots, right);

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));

        int street = Assert.Single(Live(world.Roads));
        Assert.True(world.Lots.HasFrontage(left));
        Assert.Equal(street, world.Lots.FrontageOn(left));
        Assert.Equal(50, world.Lots.FrontageOffset[left].Raw);
        Assert.False(world.Lots.Rows.IsLive(right) && world.Lots.HasFrontage(right));
    }

    [Fact]
    public void A_world_with_split_freeform_streets_saves_and_reloads_to_the_same_state()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 990, 1_100, 990, 20 * Fixed.One));

        var saved = new MemorySave();
        SaveFile.Write(world, 1, saved);
        World loaded = SaveFile.Read(saved, world.Rules, out _);

        Assert.Equal(world.HashState(), loaded.HashState());
        Assert.Equal(Live(world.Roads).Select(s => world.Roads.Segments.Centerline[s]),
            Live(loaded.Roads).Select(s => loaded.Roads.Segments.Centerline[s]));
    }

    [Fact]
    public void A_route_over_a_split_street_crosses_both_halves_in_its_direction_of_travel()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        int street = Assert.Single(Live(world.Roads));
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_100, 1_100, 1_100, 0));
        int beyond = Live(world.Roads).Single(s => s != street);
        int east = Route(world, (street, true), (beyond, true));
        int west = Route(world, (street, false));

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_050, 950, 1_050, 1_050, 0));

        int created = Live(world.Roads).Single(s => s != street && s != beyond
            && End(world.Roads, world.Roads.Segments.NodeB[s]) == (1_100, 1_000));
        Assert.Equal([(street, true), (created, true), (beyond, true)], Hops(world, east));
        Assert.Equal([(created, false), (street, false)], Hops(world, west));
    }

    [Fact]
    public void A_route_that_starts_or_ends_on_a_split_street_keeps_only_the_half_it_drives()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        int street = Assert.Single(Live(world.Roads));
        Address near = Address.On(street, new Tiles(20), StreetSide.Left), far = Address.On(street, new Tiles(80), StreetSide.Left);
        int leavesEast = Route(world, far, Address.None, (street, true));
        int leavesWest = Route(world, near, Address.None, (street, false));
        int arrivesFromWest = Route(world, Address.None, near, (street, true));
        int arrivesFromEast = Route(world, Address.None, far, (street, false));
        int along = Route(world, near, far, (street, true));

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_050, 950, 1_050, 1_050, 0));

        int created = Live(world.Roads).Single(s => s != street
            && End(world.Roads, world.Roads.Segments.NodeB[s]) == (1_100, 1_000));
        Assert.Equal([(created, true)], Hops(world, leavesEast));
        Assert.Equal([(street, false)], Hops(world, leavesWest));
        Assert.Equal([(street, true)], Hops(world, arrivesFromWest));
        Assert.Equal([(created, false)], Hops(world, arrivesFromEast));
        Assert.Equal([(street, true), (created, true)], Hops(world, along));
    }

    [Fact]
    public void A_vehicle_on_a_split_street_counts_on_the_half_its_hop_now_names()
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        int street = Assert.Single(Live(world.Roads));
        Address far = Address.On(street, new Tiles(80), StreetSide.Left);
        Drive(world, Route(world, (street, true)));
        Drive(world, Route(world, (street, false)));
        Drive(world, Route(world, Address.None, far, (street, false)));

        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_050, 950, 1_050, 1_050, 0));

        int created = Live(world.Roads).Single(s => s != street
            && End(world.Roads, world.Roads.Segments.NodeB[s]) == (1_100, 1_000));
        RoadSegmentTable segments = world.Roads.Segments;
        Assert.Equal((1, 0), (segments.VolumeForward[street], segments.VolumeBackward[street]));
        Assert.Equal((0, 2), (segments.VolumeForward[created], segments.VolumeBackward[created]));
        WorldInvariants.TrafficIsConserved(world, world.Invariants);
    }

    private static void Drive(World world, int leg)
    {
        int hop = world.Legs.RouteHead[leg] - 1;
        int traveller = world.Travellers.Rows.Resolve(world.Travellers.Create(default, default, leg, Ticks.Zero));
        world.Travellers.CurrentHop[traveller] = hop;
        int segment = world.Roads.Segments.Rows.Resolve(world.RouteHops.Segment[hop]);
        if (world.RouteHops.Forward[hop] != 0) { world.Roads.Segments.VolumeForward[segment]++; }
        else { world.Roads.Segments.VolumeBackward[segment]++; }
    }

    private static int Route(World world, params (int Segment, bool Forward)[] hops) =>
        Route(world, Address.None, Address.None, hops);

    private static int Route(World world, Address from, Address to, params (int Segment, bool Forward)[] hops)
    {
        int leg = world.Legs.Rows.Resolve(world.Legs.Create(world.Roads.Segments, TravelMode.Car, from, to, TravelTime.Zero));
        foreach ((int segment, bool forward) in hops)
        {
            world.Legs.AppendHop(world.RouteHops, leg, world.RouteHops.Rows.Resolve(world.RouteHops.Create(world.Roads.Segments, segment, forward)));
        }

        return leg;
    }

    private static List<(int Segment, bool Forward)> Hops(World world, int leg)
    {
        var hops = new List<(int, bool)>();
        foreach (int hop in world.Legs.Route(world.RouteHops).Walk(leg))
        {
            hops.Add((world.Roads.Segments.Rows.Resolve(world.RouteHops.Segment[hop]), world.RouteHops.Forward[hop] != 0));
        }

        return hops;
    }

    [Theory]
    [InlineData(1_000, 1_000, 1_000, 1_000, 0, StreetLayRefusal.NotAnArc)]
    [InlineData(-5, 1_000, 1_000, 1_000, 0, StreetLayRefusal.OffMap)]
    [InlineData(1_000, 1_100, 1_020, 1_100, 4, StreetLayRefusal.TooTight)]
    [InlineData(1_005, 950, 1_005, 1_050, 0, StreetLayRefusal.TooShort)]
    [InlineData(1_000, 990, 1_100, 1_008, 0, StreetLayRefusal.TooShallow)]
    [InlineData(1_000, 1_000, 1_100, 1_000, 0, StreetLayRefusal.TooShallow)]
    public void A_refused_lay_changes_nothing(int aE, int aN, int bE, int bN, int sagittaTiles, StreetLayRefusal expected)
    {
        World world = Fresh();
        Assert.Equal(StreetLayRefusal.None, world.RoadEditor.LayStreet(1_000, 1_000, 1_100, 1_000, 0));
        int nodes = world.Roads.Nodes.Rows.SlotCount;

        Assert.Equal(expected, world.RoadEditor.LayStreet(aE, aN, bE, bN, sagittaTiles * Fixed.One));

        Assert.Single(Live(world.Roads));
        Assert.Equal(nodes, world.Roads.Nodes.Rows.SlotCount);
    }
}
