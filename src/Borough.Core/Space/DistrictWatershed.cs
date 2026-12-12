using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Invariants;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// Finds the Districts: a persistence-seeded watershed over the Building-density field, clipped to a
/// road component (<c>adr/0134</c>).
/// </summary>
public static class DistrictWatershed
{
    /// <summary>An ordinal that belongs to no basin yet.</summary>
    private const int NoOrdinal = -1;

    /// <summary>Reusable scratch arrays owned per <see cref="World"/> so evaluations allocate nothing in steady state.</summary>
    internal sealed class Scratch
    {
        public readonly int[] Field = new int[CellGrid.WorldCellCount];
        public readonly int[] OrdinalOf = new int[CellGrid.WorldCellCount];

        public int[] CellIndex = [];
        public int[] Heights = [];
        public int[] Components = [];

        public int[] Counts = [];
        public int[] Cursor = [];

        public int[] Order = [];
        public int[] Peak = [];
        public bool[] Active = [];
        public bool[] Seeds = [];

        public int[] UfParent = [];
        public int[] UfSize = [];

        public int[] MemHead = [];
        public int[] MemTail = [];
        public int[] MemNext = [];

        public int[] Owner = [];
        public int[] Touch = [];
        public int[] WinLevel = [];
        public int[] Centre = [];
        public int[] Margin = [];

        public Handle<District>[] Opened = [];
        public bool[] IsOpen = [];

        public bool[] WasLive = [];
        public bool[] Claimed = [];
        public bool[] Dying = [];

        public readonly List<int> Migrants = [];
        public readonly MigrantComparer Comparer = new();

        public void EnsureCollectCapacity(int needed)
        {
            if (CellIndex.Length >= needed)
            {
                return;
            }

            int size = CellIndex.Length == 0 ? 256 : CellIndex.Length;
            while (size < needed)
            {
                size = checked(size * 2);
            }

            Array.Resize(ref CellIndex, size);
            Array.Resize(ref Heights, size);
            Array.Resize(ref Components, size);
        }

        public void EnsureBasinBuffers(int count)
        {
            if (Order.Length >= count)
            {
                return;
            }

            int size = Order.Length == 0 ? 256 : Order.Length;
            while (size < count)
            {
                size = checked(size * 2);
            }

            Order = new int[size];
            Peak = new int[size];
            Active = new bool[size];
            Seeds = new bool[size];
            UfParent = new int[size];
            UfSize = new int[size];
            MemHead = new int[size];
            MemTail = new int[size];
            MemNext = new int[size];
            Owner = new int[size];
            Touch = new int[size];
            WinLevel = new int[size];
            Centre = new int[size];
            Margin = new int[size];
            Opened = new Handle<District>[size];
            IsOpen = new bool[size];
        }

        public void EnsureHeightBuffers(int needed)
        {
            if (Counts.Length >= needed)
            {
                return;
            }

            int size = Counts.Length == 0 ? 64 : Counts.Length;
            while (size < needed)
            {
                size = checked(size * 2);
            }

            Counts = new int[size];
            Cursor = new int[size];
        }

        public void EnsureDistrictBuffers(int standing)
        {
            if (WasLive.Length >= standing)
            {
                return;
            }

            int size = WasLive.Length == 0 ? 16 : WasLive.Length;
            while (size < standing)
            {
                size = checked(size * 2);
            }

            WasLive = new bool[size];
            Claimed = new bool[size];
            Dying = new bool[size];
        }
    }

    internal sealed class MigrantComparer : IComparer<int>
    {
        public int[] Margin = [];

        public int Compare(int a, int b)
        {
            int byMargin = Margin[b].CompareTo(Margin[a]);
            return byMargin != 0 ? byMargin : a.CompareTo(b);
        }
    }

    /// <summary>
    /// Brings the world's Districts to what the Building-density field currently supports.
    /// </summary>
    public static void Evaluate(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        DistrictTable districts = world.Districts;
        DistrictCellTable cells = world.DistrictCells;
        CellSlotMap<DistrictCellTable> residency = world.DistrictsInCells;
        DistrictRuleset rules = world.Rules.Districts;

        if (!rules.Runs)
        {
            Clear(world, districts, cells, residency);
            return;
        }

        Scratch scratch = world.WatershedScratch;
        Basins basins = Collect(
            scratch, world.BuildingsInCells, world.Buildings, world.Lots, world.LotsInCells, world.Roads);

        if (basins.Count == 0)
        {
            Clear(world, districts, cells, residency);
            return;
        }

        scratch.EnsureBasinBuffers(basins.Count);
        int[] order = ByDescendingDensity(scratch, basins);
        bool[] seeds = Seed(scratch, basins, order, rules.ProminencePercent);
        Proposal proposal = Assign(scratch, basins, order, seeds);

        Reconcile(world, scratch, districts, cells, residency, basins, proposal, rules);
    }

    /// <summary>Frees every District row and empties the index.</summary>
    private static void Clear(
        World world, DistrictTable districts, DistrictCellTable cells, CellSlotMap<DistrictCellTable> residency)
    {
        for (int slot = cells.Rows.SlotCount - 1; slot >= 0; slot--)
        {
            if (cells.Rows.IsLive(slot))
            {
                cells.Rows.Free(cells.Rows.At(slot));
            }
        }

        for (int slot = districts.Rows.SlotCount - 1; slot >= 0; slot--)
        {
            if (districts.Rows.IsLive(slot))
            {
                world.RetirePool(slot, default);

                districts.Rows.Free(districts.Rows.At(slot));
            }
        }

        residency.Clear();
    }

    /// <summary>The built Cells, in Cell-index order, with each one's density and road component.</summary>
    private static Basins Collect(
        Scratch scratch,
        BuildingResidency density,
        BuildingTable buildings,
        LotTable lots,
        LotResidency lotsInCells,
        RoadGraph roads)
    {
        int[] ordinalOf = scratch.OrdinalOf;
        int[] field = scratch.Field;
        Array.Clear(ordinalOf);
        FillField(field, lots, density);

        int count = 0;

        for (int north = 0; north < CellGrid.WorldCells; north++)
        {
            for (int east = 0; east < CellGrid.WorldCells; east++)
            {
                Cells e = new(east);
                Cells n = new(north);
                int index = CellGrid.Index(e, n);
                int height = field[index];

                if (height <= 0)
                {
                    continue;
                }

                scratch.EnsureCollectCapacity(count + 1);
                ordinalOf[index] = count + 1;
                scratch.CellIndex[count] = index;
                scratch.Heights[count] = height;
                scratch.Components[count] = ComponentOf(density, buildings, lots, lotsInCells, roads, e, n);
                count++;
            }
        }

        return new Basins(count, scratch.CellIndex, scratch.Heights, scratch.Components, ordinalOf);
    }

    /// <summary>
    /// The field the watershed floods — Buildings per Cell, plus the vacant trade land holding
    /// itself open beside them.
    /// </summary>
    public static int[] Field(LotTable lots, BuildingResidency density)
    {
        int[] field = new int[CellGrid.WorldCellCount];
        FillField(field, lots, density);
        return field;
    }

    private static void FillField(int[] field, LotTable lots, BuildingResidency density)
    {
        Array.Clear(field);

        for (int slot = 0; slot < lots.Rows.SlotCount; slot++)
        {
            if (!lots.Rows.IsLive(slot)
                || !lots.IsVacant(slot)
                || (lots.Zone[slot] & LotTable.Trade) == 0)
            {
                continue;
            }

            Cells east = CellGrid.ToCells(lots.East[slot]);
            Cells north = CellGrid.ToCells(lots.North[slot]);

            if (!HasBuiltNeighbour(density, east, north))
            {
                continue;
            }

            field[CellGrid.Index(east, north)]++;
        }

        for (int north = 0; north < CellGrid.WorldCells; north++)
        {
            for (int east = 0; east < CellGrid.WorldCells; east++)
            {
                Cells e = new(east);
                Cells n = new(north);

                field[CellGrid.Index(e, n)] += density.Density(e, n);
            }
        }
    }

    private static bool HasBuiltNeighbour(BuildingResidency density, Cells east, Cells north)
    {
        for (int dn = -1; dn <= 1; dn++)
        {
            for (int de = -1; de <= 1; de++)
            {
                int e = east.Raw + de;
                int n = north.Raw + dn;

                if (e < 0 || n < 0 || e >= CellGrid.WorldCells || n >= CellGrid.WorldCells)
                {
                    continue;
                }

                if (density.Density(new Cells(e), new Cells(n)) > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The Foot component of the first Building (or vacant trade Lot) in a Cell with an Address.</summary>
    private static int ComponentOf(
        BuildingResidency density,
        BuildingTable buildings,
        LotTable lots,
        LotResidency lotsInCells,
        RoadGraph roads,
        Cells east,
        Cells north)
    {
        CellRect cell = CellRect.At(east, north);
        int here = density.CountIn(cell);

        for (int ordinal = 0; ordinal < here; ordinal++)
        {
            int building = density.NthIn(cell, buildings, ordinal);

            if (building == Rows.NoSlot
                || !lots.Rows.TryResolve(buildings.Lot[building], out int lot))
            {
                continue;
            }

            int found = ComponentAt(lots, roads, lot);

            if (found != RoadConnectivity.Unlabelled)
            {
                return found;
            }
        }

        long tileWest = CellGrid.ToTiles(east).Raw;
        long tileSouth = CellGrid.ToTiles(north).Raw;
        long tileEast = tileWest + CellGrid.TilesPerCell - 1;
        long tileNorth = tileSouth + CellGrid.TilesPerCell - 1;

        int bestSlot = int.MaxValue;
        int bestComponent = RoadConnectivity.Unlabelled;

        foreach (int slot in lotsInCells.Near(lots, tileWest, tileSouth, tileEast, tileNorth))
        {
            if (slot >= bestSlot
                || !lots.IsVacant(slot)
                || (lots.Zone[slot] & LotTable.Trade) == 0
                || CellGrid.ToCells(lots.East[slot]).Raw != east.Raw
                || CellGrid.ToCells(lots.North[slot]).Raw != north.Raw)
            {
                continue;
            }

            int found = ComponentAt(lots, roads, slot);

            if (found != RoadConnectivity.Unlabelled)
            {
                bestSlot = slot;
                bestComponent = found;
            }
        }

        return bestComponent;
    }

    private static int ComponentAt(LotTable lots, RoadGraph roads, int lot)
    {
        int frontage = lots.FrontageOn(lot);

        if (frontage == Rows.NoSlot)
        {
            return RoadConnectivity.Unlabelled;
        }

        return roads.Nodes.Rows.TryResolve(roads.Segments.NodeA[frontage], out int node)
            ? roads.Nodes.FootComponent[node]
            : RoadConnectivity.Unlabelled;
    }

    private static bool Reaches(int a, int b) =>
        a != RoadConnectivity.Unlabelled && a == b;

    /// <summary>The ordinals sorted by density descending, ties in Cell-index order.</summary>
    private static int[] ByDescendingDensity(Scratch scratch, Basins basins)
    {
        int count = basins.Count;
        ReadOnlySpan<int> heights = basins.Heights;
        int tallest = 0;

        for (int i = 0; i < count; i++)
        {
            if (heights[i] > tallest)
            {
                tallest = heights[i];
            }
        }

        int needed = tallest + 2;
        scratch.EnsureHeightBuffers(needed);
        int[] counts = scratch.Counts;
        int[] cursor = scratch.Cursor;
        Array.Clear(counts, 0, needed);

        for (int i = 0; i < count; i++)
        {
            counts[heights[i]]++;
        }

        int running = 0;
        for (int height = tallest; height >= 1; height--)
        {
            cursor[height] = running;
            running += counts[height];
        }

        int[] order = scratch.Order;
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            order[cursor[heights[ordinal]]++] = ordinal;
        }

        return order;
    }

    /// <summary>Which maxima are real: the first flood, which merges everything and records prominence.</summary>
    private static bool[] Seed(Scratch scratch, Basins basins, int[] order, int percent)
    {
        int count = basins.Count;
        UnionFind sets = new(scratch.UfParent, scratch.UfSize, count);

        int[] peak = scratch.Peak;
        bool[] active = scratch.Active;
        bool[] seeds = scratch.Seeds;
        Array.Clear(active, 0, count);
        Array.Clear(seeds, 0, count);

        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            peak[ordinal] = ordinal;
        }

        foreach (Level level in Levels(basins, order))
        {
            for (int k = level.From; k < level.To; k++)
            {
                active[order[k]] = true;
            }

            for (int k = level.From; k < level.To; k++)
            {
                int here = order[k];

                foreach (int there in basins.Neighbours(here))
                {
                    if (!active[there]
                        || !Reaches(basins.Components[here], basins.Components[there]))
                    {
                        continue;
                    }

                    int a = sets.Find(here);
                    int b = sets.Find(there);

                    if (a == b)
                    {
                        continue;
                    }

                    bool keepA = basins.Heights[peak[a]] >= basins.Heights[peak[b]];

                    int high = keepA ? a : b;
                    int low = keepA ? b : a;

                    int dying = basins.Heights[peak[low]];
                    int prominence = dying - level.Height;

                    if (prominence * 100 >= dying * percent)
                    {
                        seeds[peak[low]] = true;
                    }

                    sets.Union(low, high);
                    peak[sets.Find(high)] = peak[high];
                }
            }
        }

        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            if (sets.Find(ordinal) == ordinal)
            {
                seeds[peak[ordinal]] = true;
            }
        }

        return seeds;
    }

    /// <summary>Which centre each Cell drains to, at what level, and how contested that answer is.</summary>
    private static Proposal Assign(Scratch scratch, Basins basins, int[] order, bool[] seeds)
    {
        int count = basins.Count;
        UnionFind sets = new(scratch.UfParent, scratch.UfSize, count);
        Members members = new(scratch.MemHead, scratch.MemTail, scratch.MemNext, count);

        int[] owner = scratch.Owner;
        int[] touch = scratch.Touch;
        int[] winLevel = scratch.WinLevel;
        bool[] active = scratch.Active;

        Array.Fill(owner, NoOrdinal, 0, count);
        Array.Clear(touch, 0, count);
        Array.Clear(winLevel, 0, count);
        Array.Clear(active, 0, count);

        foreach (Level level in Levels(basins, order))
        {
            for (int k = level.From; k < level.To; k++)
            {
                int here = order[k];

                active[here] = true;

                if (seeds[here])
                {
                    owner[here] = here;
                    winLevel[here] = level.Height;
                    members.Clear(here);
                }
            }

            for (int k = level.From; k < level.To; k++)
            {
                int here = order[k];

                foreach (int there in basins.Neighbours(here))
                {
                    if (!active[there]
                        || !Reaches(basins.Components[here], basins.Components[there]))
                    {
                        continue;
                    }

                    int a = sets.Find(here);
                    int b = sets.Find(there);

                    if (a == b)
                    {
                        continue;
                    }

                    if (owner[a] != NoOrdinal && owner[b] != NoOrdinal)
                    {
                        Touch(touch, a, level.Height);
                        Touch(touch, b, level.Height);
                        continue;
                    }

                    bool ownedA = owner[a] != NoOrdinal;
                    int winner = ownedA ? a : b;
                    int loser = ownedA ? b : a;

                    members.Splice(winner, loser);
                    sets.Union(loser, winner);

                    if (owner[winner] != NoOrdinal)
                    {
                        members.Stamp(winner, winLevel, level.Height);
                    }

                    owner[winner] = owner[winner] != NoOrdinal ? owner[winner] : owner[loser];
                    if (touch[loser] > touch[winner])
                    {
                        touch[winner] = touch[loser];
                    }
                }
            }
        }

        int[] centre = scratch.Centre;
        int[] margin = scratch.Margin;

        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            int root = sets.Find(ordinal);

            centre[ordinal] = owner[root];

            int reached = touch[root];
            int rival = reached == 0 || reached > winLevel[ordinal] ? winLevel[ordinal] : reached;

            rival = reached == 0 ? 0 : rival;

            margin[ordinal] = winLevel[ordinal] - rival;
        }

        return new Proposal(centre, winLevel, margin);
    }

    private static void Touch(int[] touch, int root, int height)
    {
        if (touch[root] == 0)
        {
            touch[root] = height;
        }
    }

    private readonly ref struct Proposal(Span<int> centre, Span<int> winLevel, Span<int> margin)
    {
        public Span<int> Centre { get; } = centre;
        public Span<int> WinLevel { get; } = winLevel;
        public Span<int> Margin { get; } = margin;
    }

    /// <summary>Brings the world's Districts to what the flood proposes, damped and with hysteresis.</summary>
    private static void Reconcile(
        World world,
        Scratch scratch,
        DistrictTable districts,
        DistrictCellTable cells,
        CellSlotMap<DistrictCellTable> residency,
        Basins basins,
        Proposal proposal,
        DistrictRuleset rules)
    {
        int count = basins.Count;
        Handle<District>[] opened = scratch.Opened;
        bool[] isOpen = scratch.IsOpen;
        Array.Clear(opened, 0, count);
        Array.Clear(isOpen, 0, count);

        int standing = districts.Rows.SlotCount;
        scratch.EnsureDistrictBuffers(standing);
        bool[] wasLive = scratch.WasLive;
        bool[] claimed = scratch.Claimed;
        bool[] dying = scratch.Dying;
        Array.Clear(claimed, 0, standing);

        for (int slot = 0; slot < standing; slot++)
        {
            wasLive[slot] = districts.Rows.IsLive(slot);
        }

        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            int seat = proposal.Centre[ordinal];

            if (seat != ordinal || isOpen[seat])
            {
                continue;
            }

            Handle<District> incumbent =
                residency.Of(cells, basins.East(seat), basins.North(seat));

            bool inherits = districts.Rows.TryResolve(incumbent, out int held)
                && held < standing
                && !claimed[held];

            if (inherits)
            {
                int held2 = districts.Rows.Resolve(incumbent);

                claimed[held2] = true;

                districts.CentreEast[held2] = basins.East(seat);
                districts.CentreNorth[held2] = basins.North(seat);

                opened[seat] = incumbent;
            }
            else
            {
                opened[seat] = districts.Create(basins.East(seat), basins.North(seat));
            }

            isOpen[seat] = true;
        }

        for (int slot = 0; slot < standing; slot++)
        {
            dying[slot] = wasLive[slot] && !claimed[slot];
        }

        List<int> migrants = scratch.Migrants;
        migrants.Clear();

        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            int seat = proposal.Centre[ordinal];

            if (seat == NoOrdinal)
            {
                continue;
            }

            Cells east = basins.East(ordinal);
            Cells north = basins.North(ordinal);

            int slot = residency.Slot(east, north);
            Handle<District> want = opened[seat];

            if (slot == CellSlotMap.NotResident)
            {
                File(cells, residency, east, north, want);
                continue;
            }

            Handle<District> have = cells.District[slot];

            if (have == want)
            {
                continue;
            }

            if (!districts.Rows.TryResolve(have, out int incumbentSlot)
                || incumbentSlot >= standing
                || dying[incumbentSlot])
            {
                cells.District[slot] = want;
                continue;
            }

            migrants.Add(ordinal);
        }

        Migrate(scratch, cells, residency, basins, proposal, opened, migrants, rules);

        Evict(world, cells, residency, basins);

        for (int slot = standing - 1; slot >= 0; slot--)
        {
            if (!dying[slot] || !districts.Rows.IsLive(slot))
            {
                continue;
            }

            Handle<District> heir = residency.Of(
                cells, districts.CentreEast[slot], districts.CentreNorth[slot]);

            world.RetirePool(slot, heir);

            districts.Rows.Free(districts.Rows.At(slot));
        }
    }

    private static void Migrate(
        Scratch scratch,
        DistrictCellTable cells,
        CellSlotMap<DistrictCellTable> residency,
        Basins basins,
        Proposal proposal,
        Handle<District>[] opened,
        List<int> migrants,
        DistrictRuleset rules)
    {
        if (migrants.Count == 0)
        {
            return;
        }

        scratch.Comparer.Margin = scratch.Margin;
        migrants.Sort(scratch.Comparer);

        int moved = 0;

        foreach (int ordinal in migrants)
        {
            if (moved >= rules.MigrateCells)
            {
                break;
            }

            if (proposal.Margin[ordinal] * 100 < proposal.WinLevel[ordinal] * rules.HysteresisPercent)
            {
                continue;
            }

            int slot = residency.Slot(basins.East(ordinal), basins.North(ordinal));

            cells.District[slot] = opened[proposal.Centre[ordinal]];
            moved++;
        }
    }

    /// <summary>Frees the membership row of every Cell that no longer holds a Building.</summary>
    private static void Evict(
        World world, DistrictCellTable cells, CellSlotMap<DistrictCellTable> residency, Basins basins)
    {
        for (int slot = cells.Rows.SlotCount - 1; slot >= 0; slot--)
        {
            if (!cells.Rows.IsLive(slot) || basins.Holds(cells.East[slot], cells.North[slot]))
            {
                continue;
            }

            residency.Remove(cells.East[slot], cells.North[slot]);
            cells.Rows.Free(cells.Rows.At(slot));
        }

        WorldInvariants.DistrictExtentIsBuiltGround(world, world.Invariants);
    }

    private static void File(
        DistrictCellTable cells,
        CellSlotMap<DistrictCellTable> residency,
        Cells east,
        Cells north,
        Handle<District> district)
    {
        Handle<DistrictCell> row = cells.Create(east, north, district);

        residency.Add(east, north, cells.Rows.Resolve(row));
    }

    private readonly ref struct Members
    {
        private readonly Span<int> _head;
        private readonly Span<int> _tail;
        private readonly Span<int> _next;

        public Members(Span<int> head, Span<int> tail, Span<int> next, int count)
        {
            _head = head;
            _tail = tail;
            _next = next;

            for (int i = 0; i < count; i++)
            {
                _head[i] = i;
                _tail[i] = i;
                _next[i] = NoOrdinal;
            }
        }

        public void Clear(int root) => _head[root] = NoOrdinal;

        public void Splice(int winner, int loser)
        {
            if (_head[loser] == NoOrdinal)
            {
                return;
            }

            if (_head[winner] == NoOrdinal)
            {
                _head[winner] = _head[loser];
                _tail[winner] = _tail[loser];
            }
            else
            {
                _next[_tail[winner]] = _head[loser];
                _tail[winner] = _tail[loser];
            }

            _head[loser] = NoOrdinal;
        }

        public void Stamp(int root, Span<int> winLevel, int height)
        {
            for (int ordinal = _head[root]; ordinal != NoOrdinal; ordinal = _next[ordinal])
            {
                winLevel[ordinal] = height;
            }

            _head[root] = NoOrdinal;
        }
    }

    private static LevelEnumerator Levels(Basins basins, ReadOnlySpan<int> order) =>
        new(basins.Heights, order, basins.Count);

    private readonly record struct Level(int Height, int From, int To);

    private ref struct LevelEnumerator(ReadOnlySpan<int> heights, ReadOnlySpan<int> order, int count)
    {
        private readonly ReadOnlySpan<int> _heights = heights;
        private readonly ReadOnlySpan<int> _order = order;
        private readonly int _count = count;
        private int _from = 0;

        public readonly LevelEnumerator GetEnumerator() => this;

        public Level Current { get; private set; } = default;

        public bool MoveNext()
        {
            if (_from >= _count)
            {
                return false;
            }

            int height = _heights[_order[_from]];
            int to = _from;

            while (to < _count && _heights[_order[to]] == height)
            {
                to++;
            }

            Current = new Level(height, _from, to);
            _from = to;
            return true;
        }
    }

    private readonly ref struct Basins(
        int count,
        ReadOnlySpan<int> cellIndex,
        ReadOnlySpan<int> heights,
        ReadOnlySpan<int> components,
        ReadOnlySpan<int> ordinalOf)
    {
        private readonly ReadOnlySpan<int> _cellIndex = cellIndex;
        private readonly ReadOnlySpan<int> _heights = heights;
        private readonly ReadOnlySpan<int> _components = components;
        private readonly ReadOnlySpan<int> _ordinalOf = ordinalOf;

        public int Count { get; } = count;

        public ReadOnlySpan<int> Heights => _heights;

        public ReadOnlySpan<int> Components => _components;

        public Cells East(int ordinal) => new(_cellIndex[ordinal] % CellGrid.WorldCells);

        public Cells North(int ordinal) =>
            new(IntegerMath.FloorDiv(_cellIndex[ordinal], CellGrid.WorldCells));

        /// <summary>The built Cells sharing an edge with this one — four-connected, zero-alloc.</summary>
        public NeighbourEnumerator Neighbours(int ordinal) =>
            new(_ordinalOf, _cellIndex[ordinal]);

        public bool Holds(Cells east, Cells north) =>
            CellGrid.Contains(east, north) && _ordinalOf[CellGrid.Index(east, north)] != 0;
    }

    private ref struct NeighbourEnumerator
    {
        private readonly ReadOnlySpan<int> _ordinalOf;
        private readonly int _index;
        private readonly int _east;
        private readonly int _north;
        private int _dir;

        internal NeighbourEnumerator(ReadOnlySpan<int> ordinalOf, int index)
        {
            _ordinalOf = ordinalOf;
            _index = index;
            _east = index % CellGrid.WorldCells;
            _north = IntegerMath.FloorDiv(index, CellGrid.WorldCells);
            _dir = 0;
            Current = NoOrdinal;
        }

        public readonly NeighbourEnumerator GetEnumerator() => this;

        public int Current { get; private set; }

        public bool MoveNext()
        {
            while (_dir < 4)
            {
                int neighbour = -1;
                switch (_dir++)
                {
                    case 0:
                        if (_east > 0) { neighbour = _index - 1; }
                        break;
                    case 1:
                        if (_east < CellGrid.WorldCells - 1) { neighbour = _index + 1; }
                        break;
                    case 2:
                        if (_north > 0) { neighbour = _index - CellGrid.WorldCells; }
                        break;
                    case 3:
                        if (_north < CellGrid.WorldCells - 1) { neighbour = _index + CellGrid.WorldCells; }
                        break;
                }

                if (neighbour >= 0 && _ordinalOf[neighbour] != 0)
                {
                    Current = _ordinalOf[neighbour] - 1;
                    return true;
                }
            }

            return false;
        }
    }

    private readonly ref struct UnionFind
    {
        private readonly Span<int> _parent;
        private readonly Span<int> _size;

        public UnionFind(Span<int> parent, Span<int> size, int count)
        {
            _parent = parent;
            _size = size;

            for (int i = 0; i < count; i++)
            {
                _parent[i] = i;
                _size[i] = 1;
            }
        }

        public int Find(int node)
        {
            while (_parent[node] != node)
            {
                _parent[node] = _parent[_parent[node]];
                node = _parent[node];
            }

            return node;
        }

        public void Union(int loser, int winner)
        {
            int a = Find(loser);
            int b = Find(winner);

            if (a == b)
            {
                return;
            }

            _parent[a] = b;
            _size[b] += _size[a];
        }
    }
}
