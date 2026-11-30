using Borough.Core.Arithmetic;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

namespace Borough.Core.Entities;

/// <summary>Carves genuinely free ground and preserves saved realised parcels.</summary>
public static class LotSubdivider
{
    public static int SubdivideAt(World world, Tiles east, Tiles north, ushort zone) => PaintAt(world, east, north, zone);

    public static int PaintAt(World world, Tiles east, Tiles north, ushort zone)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.TryZoneGround(east, north, out ZoneGround ground)
            || world.PaintUsePermissions(ground, zone) != PermissionRefusal.None || zone == 0) { return 0; }
        return Settle(world, null, GatherPainted(world, null, ground.Bounds));
    }

    /// <summary>The plots a run of <c>Zone</c> commands at these Tiles would create, in creation order. Writes nothing.</summary>
    /// <remarks>Each Tile paints and carves as <see cref="PaintAt"/> does, after the Tiles before it.</remarks>
    /// <returns>How many plots were appended to <paramref name="into"/>.</returns>
    public static int PreviewPaint(World world, ReadOnlySpan<(Tiles East, Tiles North)> at, ushort zone, List<Parcel> into)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(into);
        if (zone == 0) { return 0; }
        int before = into.Count;
        var proposal = new Proposal(zone, into);
        int slots = world.PermissionRectangles.Rows.SlotCount;
        foreach ((Tiles east, Tiles north) in at)
        {
            if (!world.TryZoneGround(east, north, out ZoneGround ground)) { continue; }

            // One paint of every accepted ground leaves the same records as painting them in turn.
            // Rows reuse freed slots first, so the slot count only rises to the live count.
            proposal.Paint(ground);
            if (world.LandPermissions.CanPaintUses(proposal, zone, world.Rules.PermissionRecordLimit, slots, out int records)
                != PermissionRefusal.None) { proposal.Unpaint(); continue; }
            slots = Larger(slots, records);
            Settle(world, proposal, GatherPainted(world, proposal, ground.Bounds));
        }
        return into.Count - before;
    }

    private static List<Plot> GatherPainted(World world, Proposal? proposal, LandRectangle painted)
    {
        var plots = new List<Plot>();
        var streets = world.Roads.Streets;
        int lastColumn = streets.Lattice.LineAt(painted.X + painted.Width - 1), lastRow = streets.Lattice.LineAt(painted.Y + painted.Height - 1);
        if (lastColumn >= streets.Blocks) { lastColumn = streets.Blocks - 1; }
        if (lastRow >= streets.Blocks) { lastRow = streets.Blocks - 1; }
        int firstColumn = streets.Lattice.LineAt(painted.X), firstRow = streets.Lattice.LineAt(painted.Y);
        for (int row = firstRow; row <= lastRow; row++)
        {
            for (int column = firstColumn; column <= lastColumn; column++)
            {
                BlockGround block = streets.Block(column, row);
                if (column != Larger(block.Column, firstColumn) || row != Larger(block.Row, firstRow)) { continue; }
                GatherBlock(world, proposal, column, row, plots);
            }
        }
        GatherFreeSides(world, proposal, plots, painted);
        return plots;
    }

    /// <summary>How far a Street side's plots can reach from its centerline, in whole Tiles; zero when none are cut.</summary>
    internal static int SideReachTiles(World world)
    {
        var rules = world.Rules.Lots;
        int blockTiles = world.Roads.Streets.BlockTiles;
        if (!rules.Runs || blockTiles <= 0) { return 0; }
        int depth = rules.Plots.Runs ? rules.Plots.DepthTiles : 0;
        foreach (BlockPattern form in (ReadOnlySpan<BlockPattern>)[BlockPattern.Detached, BlockPattern.BackToBack, BlockPattern.Perimeter])
        {
            int each = BlockPatterns.DepthTiles(form, BlockFace.South, blockTiles, rules.LotsPerSegment);
            if (each > depth) { depth = each; }
        }
        return rules.StreetHalfWidthTiles + depth;
    }

    public static bool Contains(Parcel parcel, Tiles east, Tiles north) =>
        parcel.Geometry.Contains(Fixed.FromInt(east.Raw), Fixed.FromInt(north.Raw));

    public static int PreviewCapacity(World world, int column, int row)
    {
        var streets = world.Roads.Streets;
        if (column < 0 || row < 0 || column >= streets.Blocks || row >= streets.Blocks) { return 0; }
        Anchor(world, ref column, ref row);
        BlockGround ground = streets.Block(column, row);
        int count = world.Rules.Lots.ParcelCeiling(ground);
        foreach (int slot in world.LotsInCells.Near(world.Lots,
            ground.East, ground.North, (long)ground.East + ground.Wide, (long)ground.North + ground.Deep))
        {
            if (OnBlock(world, slot, column, row, out _)) { count++; }
        }
        return count;
    }

    /// <summary>Realised parcels first, then proposed parcels only where no saved Lot owns ground.</summary>
    public static int Preview(World world, int column, int row, Span<Parcel> into)
    {
        var streets = world.Roads.Streets;
        if (column < 0 || row < 0 || column >= streets.Blocks || row >= streets.Blocks) { return 0; }
        Anchor(world, ref column, ref row);
        BlockGround ground = streets.Block(column, row);
        int count = 0;
        var lots = world.Lots;
        var existing = new List<(int Slot, BlockFace Face)>();
        foreach (int slot in world.LotsInCells.Near(lots,
            ground.East, ground.North, (long)ground.East + ground.Wide, (long)ground.North + ground.Deep))
        {
            if (OnBlock(world, slot, column, row, out BlockFace face)) { existing.Add((slot, face)); }
        }
        existing.Sort(static (a, b) => a.Slot.CompareTo(b.Slot));
        foreach ((int slot, BlockFace face) in existing)
        {
            int offset = face is BlockFace.South or BlockFace.North ? lots.East[slot].Raw - ground.East : lots.North[slot].Raw - ground.North;
            if (count == into.Length) { throw new ArgumentException("Preview buffer is smaller than PreviewCapacity.", nameof(into)); }
            into[count++] = new(face, (StreetSide)lots.Side[slot], new Tiles(offset), lots.Parcel(slot));
        }
        var plots = new List<Plot>();
        Collect(world, null, column, row, plots);
        plots.Sort(ClaimOrder);
        foreach (Plot plot in plots)
        {
            Parcel parcel = plot.Parcel;
            if (!Claim(world, null, plot.Ground, plot.Form, ref parcel)) { continue; }
            if (count == into.Length) { throw new ArgumentException("Preview buffer is smaller than PreviewCapacity.", nameof(into)); }
            into[count++] = parcel;
        }
        return count;
    }

    /// <summary>Read-only hit test, including realised parcels whose Street has disappeared.</summary>
    public static bool ParcelAt(World world, Tiles east, Tiles north, out Parcel parcel)
    {
        parcel = default;
        var streets = world.Roads.Streets;
        if (streets.Blocks <= 0 || east.Raw < 0 || north.Raw < 0 || east.Raw >= CellGrid.WorldTiles || north.Raw >= CellGrid.WorldTiles) { return false; }
        int column = streets.Lattice.LineAt(east.Raw), row = streets.Lattice.LineAt(north.Raw);
        if (column >= streets.Blocks || row >= streets.Blocks) { return false; }
        int ceiling = PreviewCapacity(world, column, row);
        Span<Parcel> parcels = ceiling <= 128 ? stackalloc Parcel[128] : new Parcel[ceiling];
        int count = Preview(world, column, row, parcels);
        for (int i = 0; i < count; i++)
            if (Contains(parcels[i], east, north)) { parcel = parcels[i]; return true; }
        return false;
    }

    public static int PaintParcelAt(World world, Tiles east, Tiles north, ushort zone)
    {
        if (!ParcelAt(world, east, north, out Parcel parcel)) { return 0; }
        LandRectangle area = Ground(parcel);
        LandPermissionSummary before = world.LandPermissions.Summary(area);
        if (world.PaintUsePermissions(area, zone) != PermissionRefusal.None) { return 0; }
        int column = world.Roads.Lattice.LineAt(east.Raw), row = world.Roads.Lattice.LineAt(north.Raw);
        // Only subdivision of free ground can add rows; existing realised parcels never move.
        CarvePainted(world, column, row);
        return before.CommonUses == zone && before.AnyUses == zone ? 0 : 1;
    }

    internal static int CornerTiles(int blockTiles, int lotsPerSegment) => BlockPatterns.StripTiles(blockTiles, lotsPerSegment);

    /// <param name="form">A pattern that replaces the one the block's band and anchor would draw.</param>
    public static int SubdivideBlock(World world, int column, int row, ushort zone, BlockPattern? form = null)
    {
        if (!world.ZoneBlock(column, row, zone)) { return 0; }
        return CarveBlock(world, column, row, zone == LotTable.Trade && world.Rules.Lots.TradeFormsByBand, form);
    }

    // Only world creation draws a trade form. The Zone Rule engine cannot build on one, so a block
    // zoned for trade in play keeps the housing ladder.
    private static BlockPattern Pattern(World world, Proposal? proposal, BlockGround ground, bool tradeForm = false)
    {
        int column = ground.Column, row = ground.Row;
        ulong patch = ground.Patch;
        LandPermissionSummary permission = Summary(world, proposal, world.BlockGroundRectangle(column, row));
        byte band = permission.MixedIntensity ? (byte)0 : permission.Band;
        return tradeForm
            ? BlockPatterns.TradeForm(
                band, world.Rules.Bands.Length, world.Rules.Lots.TradeFormWeights, world.Key, patch)
            : BlockPatterns.ForBand(band, world.Rules.Bands.Length, PatternTiles(world, ground),
                world.Rules.Lots.LotsPerSegment, world.Key, patch, world.Rules.Lots.PatternSpread,
                world.Rules.Lots.UnbandedPattern);
    }

    // Painted ground can lie beside a freeform Street, whose sides otherwise carve only on a Street edit.
    private static int CarvePainted(World world, int column, int row)
    {
        var plots = new List<Plot>();
        GatherBlock(world, null, column, row, plots);
        GatherFreeSides(world, null, plots, world.BlockGroundRectangle(column, row));
        return Settle(world, null, plots);
    }

    private static int CarveBlock(World world, int column, int row, bool tradeForm = false, BlockPattern? form = null)
    {
        var plots = new List<Plot>();
        GatherBlock(world, null, column, row, plots, tradeForm, form);
        return Settle(world, null, plots);
    }

    // A candidate plot. A lattice plot keeps its block ground; a rotated plot keeps its front address.
    private readonly record struct Plot(ulong SegmentId, StreetSide Side, int Offset, int Order, int Segment,
        BlockPattern Form, Parcel Parcel, BlockGround Ground, Tiles AddressEast, Tiles AddressNorth, bool Rotated);

    private static void GatherBlock(World world, Proposal? proposal, int column, int row, List<Plot> into, bool tradeForm = false, BlockPattern? form = null)
    {
        LandRectangle area = world.BlockGroundRectangle(column, row);
        if (!area.IsValid || Summary(world, proposal, area).AnyUses == 0) { return; }
        Collect(world, proposal, column, row, into, tradeForm, form);
    }

    // The carved plots of the block holding a square, before any claim. A merged block's parcel
    // fronts the lattice Segment under its Address.
    private static void Collect(World world, Proposal? proposal, int column, int row, List<Plot> into, bool tradeForm = false, BlockPattern? form = null)
    {
        Span<int> sides = stackalloc int[4];
        BlockGround ground = Block(world, column, row, sides, out bool merged);
        BlockPattern pattern = form ?? Pattern(world, proposal, ground, tradeForm);
        int ceiling = world.Rules.Lots.ParcelCeiling(ground);
        Span<Parcel> parcels = ceiling <= 128 ? stackalloc Parcel[128] : new Parcel[ceiling];
        int count = world.Rules.Lots.Carve(world.Key, pattern, ground, parcels);
        for (int i = 0; i < count; i++)
        {
            Parcel parcel = parcels[i];
            int along = parcel.Offset.Raw;
            int segment = merged ? FrontOf(world.Roads.Streets, ground, ref parcel, out along) : sides[(int)parcel.Face];
            if (segment == Rows.NoSlot) { continue; }
            if (!merged) { along += RunLead(world.Roads.Streets, ground, parcel.Face, segment); }
            into.Add(new Plot(SegmentId(world, segment), parcel.Side, along, into.Count, segment,
                BlockPatterns.FormOf(pattern, parcel.Face), parcel, ground, default, default, false));
        }
    }

    // A merged block draws from the ladder of its own size, so it keeps the larger block's forms.
    private static int PatternTiles(World world, BlockGround ground)
    {
        StreetGrid streets = world.Roads.Streets;
        if (ground.Wide == streets.Lattice.WidthOf(ground.Column) && ground.Deep == streets.Lattice.WidthOf(ground.Row)) { return streets.BlockTiles; }
        return ground.Wide < ground.Deep ? ground.Wide : ground.Deep;
    }

    // The block holding a square, keyed by its anchor patch. Only a one-square block fills sides.
    private static BlockGround Block(World world, int column, int row, Span<int> sides, out bool merged)
    {
        StreetGrid streets = world.Roads.Streets;
        BlockGround ground = streets.Block(column, row);
        merged = ground.Wide != streets.Lattice.WidthOf(ground.Column) || ground.Deep != streets.Lattice.WidthOf(ground.Row);
        return ground with { Patch = merged ? MergedPatch(world, ground) : Sides(world, column, row, sides) };
    }

    // The lowest Segment-side patch round a merged block's perimeter.
    private static ulong MergedPatch(World world, BlockGround ground)
    {
        StreetGrid streets = world.Roads.Streets;
        int west = ground.Column, south = ground.Row;
        int east = streets.Lattice.LineAt(ground.East + ground.Wide), north = streets.Lattice.LineAt(ground.North + ground.Deep);
        ulong patch = ulong.MaxValue;
        for (int x = west; x < east; x++)
        {
            patch = Lowest(patch, streets.Horizontal(x, south), BlockFace.South);
            patch = Lowest(patch, streets.Horizontal(x, north), BlockFace.North);
        }
        for (int y = south; y < north; y++)
        {
            patch = Lowest(patch, streets.Vertical(west, y), BlockFace.West);
            patch = Lowest(patch, streets.Vertical(east, y), BlockFace.East);
        }
        return patch;

        ulong Lowest(ulong least, int segment, BlockFace face)
        {
            ulong candidate = Patch(world.Roads.Segments.Rows.IdAt(segment), BlockPatterns.SideOf(face) == StreetSide.Left ? (byte)0 : (byte)1);
            return candidate < least ? candidate : least;
        }
    }

    // The lattice Segment under a merged block's parcel, and how far along it the Address sits. An
    // Address on an inner intersection fronts no Segment, so it steps back one Tile onto the first.
    // A Street spanning several edges is measured from its own start.
    private static int FrontOf(StreetGrid streets, BlockGround ground, ref Parcel parcel, out int along)
    {
        bool horizontal = parcel.Face is BlockFace.South or BlockFace.North;
        int start = horizontal ? ground.East : ground.North;
        int at = start + parcel.Offset.Raw;
        int line = streets.Lattice.LineAt(at);
        if (at == streets.Lattice.EdgeOf(line) && at != start)
        {
            parcel = parcel with { Offset = new Tiles(parcel.Offset.Raw - 1) };
            line = streets.Lattice.LineAt(--at);
        }
        (int column, int row, StreetAxis axis) = parcel.Face switch
        {
            BlockFace.South => (line, ground.Row, StreetAxis.East),
            BlockFace.North => (line, streets.Lattice.LineAt(ground.North + ground.Deep), StreetAxis.East),
            BlockFace.West => (ground.Column, line, StreetAxis.North),
            _ => (streets.Lattice.LineAt(ground.East + ground.Wide), line, StreetAxis.North),
        };
        along = at - streets.Lattice.EdgeOf(streets.RunStart(column, row, axis));
        return streets.SegmentOn(column, row, axis);
    }

    // How far a one-square block's face starts past the start of the lattice Street along it. A
    // face fronting anything other than that lattice Segment counts from the block's own corner.
    private static int RunLead(StreetGrid streets, BlockGround ground, BlockFace face, int segment)
    {
        (int column, int row, StreetAxis axis, int start) = face switch
        {
            BlockFace.South => (ground.Column, ground.Row, StreetAxis.East, ground.East),
            BlockFace.North => (ground.Column, ground.Row + 1, StreetAxis.East, ground.East),
            BlockFace.West => (ground.Column, ground.Row, StreetAxis.North, ground.North),
            _ => (ground.Column + 1, ground.Row, StreetAxis.North, ground.North),
        };
        if (streets.SegmentOn(column, row, axis) != segment) { return 0; }
        return start - streets.Lattice.EdgeOf(streets.RunStart(column, row, axis));
    }

    private static void Anchor(World world, ref int column, ref int row)
    {
        StreetGrid streets = world.Roads.Streets;
        if (column < 0 || row < 0 || column >= streets.Blocks || row >= streets.Blocks) { return; }
        BlockGround block = streets.Block(column, row);
        (column, row) = (block.Column, block.Row);
    }

    // New plots claim ground by Segment id, then side, then offset along the Segment, across every
    // carver feeding one pass.
    private static int Settle(World world, Proposal? proposal, List<Plot> plots)
    {
        plots.Sort(ClaimOrder);
        int created = 0;
        foreach (Plot plot in plots)
        {
            if (plot.Rotated ? CreateRotated(world, proposal, plot) : CreateLattice(world, proposal, plot)) { created++; }
        }
        if (created > 0 && proposal is null) { world.LotsAdmitting.Invalidate(); }
        return created;
    }

    private static int ClaimOrder(Plot a, Plot b) =>
        a.SegmentId != b.SegmentId ? a.SegmentId.CompareTo(b.SegmentId)
        : a.Side != b.Side ? ((byte)a.Side).CompareTo((byte)b.Side)
        : a.Offset != b.Offset ? a.Offset.CompareTo(b.Offset)
        : a.Order.CompareTo(b.Order);

    private static bool CreateLattice(World world, Proposal? proposal, Plot plot)
    {
        Parcel parcel = plot.Parcel;
        BlockGround ground = plot.Ground;
        if (!Claim(world, proposal, ground, plot.Form, ref parcel)) { return false; }
        LandPermissionSummary permission = Summary(world, proposal, Ground(parcel));
        // A parcel can be selected/painted before it is zoned; unzoned free ground stays unplatted.
        if (permission.AnyUses == 0) { return false; }
        var address = parcel.Address(ground);
        if (proposal is not null) { proposal.Add(parcel, address.East, address.North); return true; }
        int slot = world.Lots.Rows.Resolve(world.Lots.Create(address.East, address.North, permission.CommonUses, parcel.Side));
        world.Lots.Front(slot, world.Roads.Segments.Rows.At(plot.Segment), new Tiles(plot.Offset));
        world.Lots.ParcelEastQ16[slot] = Fixed.FromInt(parcel.East.Raw); world.Lots.ParcelNorthQ16[slot] = Fixed.FromInt(parcel.North.Raw);
        world.Lots.ParcelWide[slot] = parcel.Wide; world.Lots.ParcelDeep[slot] = parcel.Deep;
        var foot = world.Rules.Lots.Footprint(world.Key, parcel, ground, plot.Form);
        world.Lots.FootprintEastQ16[slot] = Fixed.FromInt(foot.East.Raw); world.Lots.FootprintNorthQ16[slot] = Fixed.FromInt(foot.North.Raw);
        world.Lots.FootprintWide[slot] = foot.Wide; world.Lots.FootprintDeep[slot] = foot.Deep;
        world.Lots.Storeys[slot] = world.Rules.Lots.Height(world.Key, parcel, plot.Form, PatternTiles(world, ground));
        world.Lots.PodiumStoreys[slot] = world.Rules.Lots.PodiumOn(world.Key, parcel.East, parcel.North);
        world.Lots.Pattern[slot] = (byte)((byte)plot.Form + 1);
        world.Frontage.Add(world.Lots, plot.Segment, slot);
        world.LotsInCells.Add(world.Lots, slot);
        return true;
    }

    private static bool CreateRotated(World world, Proposal? proposal, Plot plot)
    {
        var rules = world.Rules.Lots;
        OrientedRectangle ground = plot.Parcel.Geometry;
        if (!ClaimRotated(world, proposal, plot, ref ground)) { return false; }
        LandPermissionSummary here = ParcelSummary(world, proposal, ground);
        if (here.CommonUses == 0) { return false; }
        if (proposal is not null) { proposal.Add(plot.Parcel with { Geometry = ground }, plot.AddressEast, plot.AddressNorth); return true; }

        int slot = world.Lots.Rows.Resolve(world.Lots.Create(plot.AddressEast, plot.AddressNorth, here.CommonUses, plot.Side));
        world.Lots.Front(slot, world.Roads.Segments.Rows.At(plot.Segment), plot.Parcel.Offset);
        world.Lots.ParcelEastQ16[slot] = ground.EastQ16; world.Lots.ParcelNorthQ16[slot] = ground.NorthQ16;
        world.Lots.AxisEastQ16[slot] = ground.AxisEastQ16; world.Lots.AxisNorthQ16[slot] = ground.AxisNorthQ16;
        world.Lots.ParcelWide[slot] = new Tiles(ground.Wide); world.Lots.ParcelDeep[slot] = new Tiles(ground.Deep);
        OrientedRectangle foot = rules.Footprint(world.Key, ground);
        world.Lots.FootprintEastQ16[slot] = foot.EastQ16; world.Lots.FootprintNorthQ16[slot] = foot.NorthQ16;
        world.Lots.FootprintWide[slot] = new Tiles(foot.Wide); world.Lots.FootprintDeep[slot] = new Tiles(foot.Deep);
        var parcel = plot.Parcel with { Geometry = ground };
        world.Lots.Storeys[slot] = rules.Height(world.Key, parcel, plot.Form, world.Roads.Streets.BlockTiles);
        world.Lots.PodiumStoreys[slot] = rules.PodiumOn(world.Key, parcel.East, parcel.North);
        world.Lots.Pattern[slot] = (byte)((byte)plot.Form + 1);
        world.Frontage.Add(world.Lots, plot.Segment, slot);
        world.LotsInCells.Add(world.Lots, slot);
        return true;
    }

    private static LandRectangle Ground(Parcel p) => new(p.East.Raw, p.North.Raw, p.Wide.Raw, p.Deep.Raw);

    private static LandPermissionSummary Summary(World world, Proposal? proposal, LandRectangle site) =>
        proposal is null ? world.LandPermissions.Summary(site)
        : site.IsValid ? world.LandPermissions.SummaryAfterPaint(OrientedRectangle.FromBounds(site), proposal, proposal.Uses)
        : default;

    private static LandPermissionSummary ParcelSummary(World world, Proposal? proposal, OrientedRectangle site) =>
        proposal is null ? world.LandPermissions.ParcelSummary(site)
        : world.LandPermissions.SummaryAfterPaint(site, proposal, proposal.Uses);

    // A previewed run of Zone commands: its paint, read in place of the permission writes, and the
    // plots it has claimed so far, which later plots must not overlap as they would not overlap Lots.
    private sealed class Proposal(ushort uses, List<Parcel> into) : ITileSet
    {
        private readonly List<ZoneGround> _painted = [];

        public ushort Uses => uses;

        public List<(OrientedRectangle Ground, Tiles East, Tiles North, StreetSide Side)> Plots { get; } = [];

        public LandRectangle Bounds { get; private set; }

        public bool Contains(int east, int north)
        {
            foreach (ZoneGround ground in _painted)
            {
                LandRectangle b = ground.Bounds;
                if (east >= b.X && east < b.X + b.Width && north >= b.Y && north < b.Y + b.Height
                    && ground.Contains(east, north)) { return true; }
            }
            return false;
        }

        private LandRectangle _before;

        public void Unpaint()
        {
            _painted.RemoveAt(_painted.Count - 1);
            Bounds = _before;
        }

        public void Paint(ZoneGround ground)
        {
            _before = Bounds;
            _painted.Add(ground);
            LandRectangle b = ground.Bounds, a = Bounds;
            if (!a.IsValid) { Bounds = b; return; }
            int west = Smaller(a.X, b.X), south = Smaller(a.Y, b.Y);
            Bounds = new(west, south, Larger(a.X + a.Width, b.X + b.Width) - west, Larger(a.Y + a.Height, b.Y + b.Height) - south);
        }

        public void Add(Parcel parcel, Tiles east, Tiles north)
        {
            Plots.Add((parcel.Geometry, east, north, parcel.Side));
            into.Add(parcel);
        }
    }

    // New plots claim ground by Segment id, then side, then offset along the Segment.
    private static ulong SegmentId(World world, int segment) =>
        segment == Rows.NoSlot ? ulong.MaxValue : world.Roads.Segments.Rows.IdAt(segment);

    // A plot overlapping a standing Lot loses depth from its back edge, one Tile at a time, down to
    // [lots] min_plot_depth_tiles; if it is still not free, it is dropped. Trade forms never shrink,
    // because their footprints are laid out on the whole block rather than on the parcel.
    private static bool Claim(World world, Proposal? proposal, BlockGround ground, BlockPattern form, ref Parcel parcel)
    {
        if (Free(world, proposal, parcel, ground)) { return true; }
        int minimum = world.Rules.Lots.MinPlotDepthTiles;
        if (minimum == 0 || (int)form >= BlockPatterns.Count) { return false; }
        bool horizontal = parcel.Face is BlockFace.South or BlockFace.North;
        int depth = horizontal ? parcel.Deep.Raw : parcel.Wide.Raw;

        // ponytail: one overlap scan per Tile of depth. Compute the cut from the blocking Lots if
        // carving shows up in a profile.
        for (int shallower = depth - 1; shallower >= minimum; shallower--)
        {
            Parcel candidate = Shallower(parcel, shallower);
            if (Free(world, proposal, candidate, ground)) { parcel = candidate; return true; }
        }
        return false;
    }

    private static Parcel Shallower(Parcel p, int depth) => p.Face switch
    {
        BlockFace.South => new(p.Face, p.Side, p.Offset, p.East, p.North, p.Wide, new Tiles(depth)),
        BlockFace.North => new(p.Face, p.Side, p.Offset, p.East, new Tiles(p.North.Raw + p.Deep.Raw - depth), p.Wide, new Tiles(depth)),
        BlockFace.West => new(p.Face, p.Side, p.Offset, p.East, p.North, new Tiles(depth), p.Deep),
        _ => new(p.Face, p.Side, p.Offset, new Tiles(p.East.Raw + p.Wide.Raw - depth), p.North, new Tiles(depth), p.Deep),
    };

    private static bool Free(World world, Proposal? proposal, Parcel parcel, BlockGround ground)
    {
        var address = parcel.Address(ground);
        LandRectangle candidate = Ground(parcel);
        foreach (int slot in Near(world, candidate, address.East, address.North))
        {
            if (Takes(world.Lots.Parcel(slot), world.Lots.East[slot], world.Lots.North[slot], (StreetSide)world.Lots.Side[slot])) { return false; }
        }
        if (proposal is null) { return true; }
        foreach (var plot in proposal.Plots)
        {
            if (Takes(plot.Ground, plot.East, plot.North, plot.Side)) { return false; }
        }
        return true;

        bool Takes(OrientedRectangle lot, Tiles east, Tiles north, StreetSide side) =>
            World.Overlaps(candidate, lot) || (east == address.East && north == address.North && side == parcel.Side);
    }

    private static bool OnBlock(World world, int slot, int column, int row, out BlockFace face)
    {
        face = default;
        return world.Lots.Rows.IsLive(slot) && Frontage.BlockOf(world.Roads.Streets, world.Lots.East[slot], world.Lots.North[slot],
            (StreetSide)world.Lots.Side[slot], out int c, out int r, out face) && c == column && r == row;
    }

    // The Street Segment on each side of the block, and the block's anchor as a draw patch. A block
    // that is exactly one closed face takes the face's anchor. Any other block takes the Street
    // lying along each side, which carves its open sides as roadside strips, and anchors on the
    // lowest Segment id among them.
    private static ulong Sides(World world, int column, int row, Span<int> sides)
    {
        int face = FaceSides(world, column, row, sides);
        if (face >= 0)
        {
            var (id, side) = world.Roads.Faces.Anchor(face);
            return Patch(id, side);
        }

        RoadGraph roads = world.Roads;
        BlockGround ground = BlockGround.At(roads.Lattice, column, row);
        int west = ground.East, south = ground.North, east = ground.East + ground.Wide, north = ground.North + ground.Deep;
        sides[(int)BlockFace.South] = StreetAlong(roads, west, south, east, south);
        sides[(int)BlockFace.North] = StreetAlong(roads, west, north, east, north);
        sides[(int)BlockFace.West] = StreetAlong(roads, west, south, west, north);
        sides[(int)BlockFace.East] = StreetAlong(roads, east, south, east, north);
        ulong patch = ulong.MaxValue;
        for (BlockFace each = BlockFace.South; each <= BlockFace.East; each++)
        {
            if (sides[(int)each] == Rows.NoSlot) { continue; }
            byte side = BlockPatterns.SideOf(each) == StreetSide.Left ? (byte)0 : (byte)1;
            ulong candidate = Patch(roads.Segments.Rows.IdAt(sides[(int)each]), side);
            if (candidate < patch) { patch = candidate; }
        }
        return patch;
    }

    // The straight Street whose ends are exactly one edge of a block, in either direction.
    private static int StreetAlong(RoadGraph roads, int fromEast, int fromNorth, int toEast, int toNorth)
    {
        (long East, long North) from = (Fixed.FromInt(fromEast), Fixed.FromInt(fromNorth));
        (long East, long North) to = (Fixed.FromInt(toEast), Fixed.FromInt(toNorth));
        var middle = (East: new Tiles(IntegerMath.FloorDiv(fromEast + toEast, 2)), North: new Tiles(IntegerMath.FloorDiv(fromNorth + toNorth, 2)));
        foreach (int segment in roads.Residency.Near(middle.East, middle.North, Tiles.Zero))
        {
            if ((RoadKind)roads.Segments.Kind[segment] != RoadKind.Street) { continue; }
            StreetArc line = roads.Segments.Centerline[segment];
            if (line.IsStraight && ((line.A == from && line.B == to) || (line.A == to && line.B == from))) { return segment; }
        }
        return Rows.NoSlot;
    }

    private static ulong Patch(ulong segmentId, byte side) => (segmentId << 1) | side;

    private static int FaceSides(World world, int column, int row, Span<int> sides)
    {
        RoadGraph roads = world.Roads;
        BlockGround ground = BlockGround.At(roads.Lattice, column, row);
        long west = Fixed.FromInt(ground.East), south = Fixed.FromInt(ground.North);
        long east = Fixed.FromInt(ground.East + ground.Wide), north = Fixed.FromInt(ground.North + ground.Deep);
        int face = roads.Faces.Find(Fixed.FromInt(ground.East + IntegerMath.FloorDiv(ground.Wide, 2)),
            Fixed.FromInt(ground.North + IntegerMath.FloorDiv(ground.Deep, 2)));
        if (face < 0 || roads.Faces.Boundary(face).Length != 4) { return -1; }
        foreach (int arc in roads.Faces.Boundary(face))
        {
            int segment = roads.Arcs.Segment[arc];
            StreetArc line = roads.Segments.Centerline[segment];
            var (from, to) = roads.Faces.SideOf(arc) == 0 ? (line.A, line.B) : (line.B, line.A);
            BlockFace side;
            if (!line.IsStraight) { return -1; }
            else if (from.East == west && from.North == south && to.East == east && to.North == south) { side = BlockFace.South; }
            else if (from.East == east && from.North == south && to.East == east && to.North == north) { side = BlockFace.East; }
            else if (from.East == east && from.North == north && to.East == west && to.North == north) { side = BlockFace.North; }
            else if (from.East == west && from.North == north && to.East == west && to.North == south) { side = BlockFace.West; }
            else { return -1; }
            sides[(int)side] = segment;
        }
        return face;
    }

    /// <summary>The pattern a block's standing Lots were carved with, or false when it has none.</summary>
    /// <remarks>
    /// Read from the Lots' saved forms. A car-park centre's pads report the centre. Otherwise the
    /// densest form on the ladder wins.
    /// </remarks>
    public static bool PatternOn(World world, int column, int row, out BlockPattern pattern)
    {
        pattern = BlockPattern.Detached;
        var streets = world.Roads.Streets;
        if (column < 0 || row < 0 || column >= streets.Blocks || row >= streets.Blocks) { return false; }
        Anchor(world, ref column, ref row);
        bool carved = false;
        BlockGround ground = streets.Block(column, row);
        int tiles = PatternTiles(world, ground), perSegment = world.Rules.Lots.LotsPerSegment;
        foreach (int lot in world.LotsInCells.Near(world.Lots,
            ground.East, ground.North, (long)ground.East + ground.Wide, (long)ground.North + ground.Deep))
        {
            if (!OnBlock(world, lot, column, row, out _)) { continue; }
            BlockPattern form = world.Lots.PatternOf(lot);
            if (form == BlockPattern.PadSite) { form = BlockPattern.CarParkCentre; }
            if (!carved || BlockPatterns.Rung(form, tiles, perSegment) > BlockPatterns.Rung(pattern, tiles, perSegment)) { pattern = form; }
            carved = true;
        }
        return carved;
    }

    /// <summary>Explicit whole-vacant-block replat. Street edits do not invoke this operation.</summary>
    public static int RecarveBlock(World world, int column, int row)
    {
        LandRectangle area = world.BlockGroundRectangle(column, row);
        if (!area.IsValid || !PatternOn(world, column, row, out BlockPattern old)) { return 0; }
        Anchor(world, ref column, ref row);
        LandPermissionSummary permission = world.LandPermissions.Summary(area);
        if (permission.MixedPermissions || old == BlockPattern.CarParkCentre) { return 0; }
        Span<int> sides = stackalloc int[4];
        BlockGround block = Block(world, column, row, sides, out _);
        int tiles = PatternTiles(world, block);
        BlockPattern wanted = BlockPatterns.ForBand(permission.Band, world.Rules.Bands.Length, tiles,
            world.Rules.Lots.LotsPerSegment, world.Key, block.Patch, world.Rules.Lots.PatternSpread,
            world.Rules.Lots.UnbandedPattern);
        if (BlockPatterns.Rung(wanted, tiles, world.Rules.Lots.LotsPerSegment)
            <= BlockPatterns.Rung(old, tiles, world.Rules.Lots.LotsPerSegment)) { return 0; }
        var blockLots = new List<int>();
        foreach (int lot in world.LotsInCells.Near(world.Lots,
            block.East, block.North, (long)block.East + block.Wide, (long)block.North + block.Deep))
        {
            if (!OnBlock(world, lot, column, row, out _)) { continue; }
            if (!world.Lots.IsVacant(lot)) { return 0; }
            blockLots.Add(lot);
        }
        blockLots.Sort();
        foreach (int lot in blockLots)
        {
            int seg = world.Lots.FrontageOn(lot);
            if (seg != Rows.NoSlot) { world.Frontage.Remove(world.Lots, seg, lot); }
            world.LotsInCells.Remove(lot);
            world.Lots.Rows.Free(world.Lots.Rows.At(lot));
        }
        world.LotsAdmitting.Invalidate();
        return CarveBlock(world, column, row, form: wanted);
    }

    public static (int Created, int Freed) Resubdivide(World world)
    {
        int freed = 0, created = 0;
        for (int slot = 0; slot < world.Lots.Rows.SlotCount; slot++)
        {
            if (!world.Lots.Rows.IsLive(slot) || world.Lots.HasFrontage(slot) || !world.Lots.IsVacant(slot)) { continue; }
            world.LotsInCells.Remove(slot);
            world.Lots.Rows.Free(world.Lots.Rows.At(slot)); freed++;
        }
        if (freed > 0)
        {
            world.LotsAdmitting.Invalidate();
        }
        // Permission geometry outlives Lots. Visit ground on either side of
        // every live Street; no paint is copied from an old Lot during restoration.
        var roads = world.Roads;
        var visited = new byte[roads.Streets.Blocks * roads.Streets.Blocks];
        var plots = new List<Plot>();
        for (int segment = 0; segment < roads.Segments.Rows.SlotCount; segment++)
        {
            if (!roads.Segments.Rows.IsLive(segment) || (RoadKind)roads.Segments.Kind[segment] != RoadKind.Street) { continue; }
            int a = roads.Nodes.Rows.Resolve(roads.Segments.NodeA[segment]), b = roads.Nodes.Rows.Resolve(roads.Segments.NodeB[segment]);
            int column = roads.Lattice.LineAt(roads.Nodes.East[a].Raw), row = roads.Lattice.LineAt(roads.Nodes.North[a].Raw);
            RelotBlock(world, column, row, visited, plots);
            if (roads.Nodes.North[a] == roads.Nodes.North[b]) { RelotBlock(world, column, row - 1, visited, plots); }
            else { RelotBlock(world, column - 1, row, visited, plots); }
        }
        GatherFreeSides(world, null, plots);
        created += Settle(world, null, plots);
        return (created, freed);
    }
    private static void RelotBlock(World world, int column, int row, Span<byte> visited, List<Plot> plots)
    {
        int width = world.Roads.Streets.Blocks;
        if ((uint)column >= (uint)width || (uint)row >= (uint)width) { return; }
        Anchor(world, ref column, ref row);
        int at = row * width + column;
        if (visited[at] != 0) { return; }
        visited[at] = 1;
        GatherBlock(world, null, column, row, plots);
    }

    // A Street the lattice carver owns is straight and is a block edge of the lattice.
    private static bool LatticeOwned(World world, int segment)
    {
        RoadGraph roads = world.Roads;
        if (!roads.Segments.Centerline[segment].IsStraight
            || !roads.Nodes.Rows.TryResolve(roads.Segments.NodeA[segment], out int a)) { return false; }
        int column = roads.Lattice.LineAt(roads.Nodes.East[a].Raw), row = roads.Lattice.LineAt(roads.Nodes.North[a].Raw);
        return roads.Streets.Horizontal(column, row) == segment || roads.Streets.Vertical(column, row) == segment;
    }

    private static void GatherFreeSides(World world, Proposal? proposal, List<Plot> plots, LandRectangle? area = null)
    {
        RoadGraph roads = world.Roads;
        if (area is LandRectangle painted && painted.IsValid)
        {
            int reach = SideReachTiles(world) + 2;
            int west = painted.X > reach ? painted.X - reach : 0;
            int south = painted.Y > reach ? painted.Y - reach : 0;
            int eastEnd = painted.X + painted.Width + reach;
            if (eastEnd > CellGrid.WorldTiles) { eastEnd = CellGrid.WorldTiles; }
            int northEnd = painted.Y + painted.Height + reach;
            if (northEnd > CellGrid.WorldTiles) { northEnd = CellGrid.WorldTiles; }
            if (eastEnd <= west || northEnd <= south) { return; }

            var keysList = new List<ulong>();
            var pickedList = new List<int>();
            foreach (int segment in roads.Residency.In(new Tiles(west), new Tiles(south),
                new Tiles(eastEnd - west), new Tiles(northEnd - south)))
            {
                if (!roads.Segments.Rows.IsLive(segment)
                    || (RoadKind)roads.Segments.Kind[segment] != RoadKind.Street
                    || LatticeOwned(world, segment)) { continue; }
                ulong segId = roads.Segments.Rows.IdAt(segment);
                CollectSegmentArcs(roads, segment, segId, roads.Segments.NodeA[segment], keysList, pickedList);
                CollectSegmentArcs(roads, segment, segId, roads.Segments.NodeB[segment], keysList, pickedList);
            }
            if (keysList.Count == 0) { return; }
            ulong[] localKeys = [.. keysList];
            int[] localPicked = [.. pickedList];
            Array.Sort(localKeys, localPicked, 0, localKeys.Length);
            for (int i = 0; i < localKeys.Length; i++)
            {
                if (i == 0 || localKeys[i] != localKeys[i - 1]) { GatherSide(world, proposal, localPicked[i], plots); }
            }
            return;
        }

        int arcs = roads.Arcs.Count, count = 0;
        var keys = new ulong[arcs];
        var picked = new int[arcs];
        for (int arc = 0; arc < arcs; arc++)
        {
            int segment = roads.Arcs.Segment[arc];
            if (roads.Faces.FaceOf(arc) < 0 || (RoadKind)roads.Segments.Kind[segment] != RoadKind.Street
                || LatticeOwned(world, segment)) { continue; }
            keys[count] = Patch(roads.Segments.Rows.IdAt(segment), roads.Faces.SideOf(arc));
            picked[count++] = arc;
        }
        Array.Sort(keys, picked, 0, count);
        for (int i = 0; i < count; i++)
        {
            if (i == 0 || keys[i] != keys[i - 1]) { GatherSide(world, proposal, picked[i], plots); }
        }
    }

    private static void CollectSegmentArcs(
        RoadGraph roads, int segment, ulong segId, Handle<RoadNode> nodeHandle, List<ulong> keys, List<int> picked)
    {
        if (!roads.Nodes.Rows.TryResolve(nodeHandle, out int node)) { return; }
        int start = roads.Nodes.ArcStart[node];
        int end = start + roads.Nodes.ArcCount[node];
        for (int arc = start; arc < end; arc++)
        {
            if (roads.Arcs.Segment[arc] == segment && roads.Faces.FaceOf(arc) >= 0)
            {
                keys.Add(Patch(segId, roads.Faces.SideOf(arc)));
                picked.Add(arc);
            }
        }
    }

    // A side facing a closed face draws its pattern on that face's anchor. An open roadside draws on
    // its own Segment side. Whole-block forms need a lattice square, so here they carve as Perimeter.
    private static void GatherSide(World world, Proposal? proposal, int arc, List<Plot> into)
    {
        RoadGraph roads = world.Roads;
        var rules = world.Rules.Lots;
        int blockTiles = roads.Streets.BlockTiles;
        if (!rules.Runs || blockTiles <= 0) { return; }

        int segment = roads.Arcs.Segment[arc], face = roads.Faces.FaceOf(arc);
        byte sideBit = roads.Faces.SideOf(arc);
        StreetSide side = sideBit == 0 ? StreetSide.Left : StreetSide.Right;
        StreetArc line = roads.Segments.Centerline[segment];
        int width = IntegerMath.FloorDiv(2 * blockTiles, rules.LotsPerSegment);
        int capacity = SegmentSide.Count(line, width);
        if (capacity == 0) { return; }

        Span<SidePlot> plots = capacity <= 64 ? stackalloc SidePlot[64] : new SidePlot[capacity];
        int cut = SegmentSide.Cut(line, side, width, BlockPatterns.StripTiles(blockTiles, rules.LotsPerSegment),
            rules.StreetHalfWidthTiles, plots);
        LandPermissionSummary permission = Summary(world, proposal, Around(plots[..cut]));
        if (permission.AnyUses == 0) { return; }

        ulong patch;
        if (roads.Faces.IsClosed(face))
        {
            var (id, anchorSide) = roads.Faces.Anchor(face);
            patch = Patch(id, anchorSide);
        }
        else
        {
            patch = Patch(roads.Segments.Rows.IdAt(segment), sideBit);
        }
        BlockPattern form = BlockPatterns.ForBand(permission.MixedIntensity ? (byte)0 : permission.Band,
            world.Rules.Bands.Length, blockTiles, rules.LotsPerSegment, world.Key, patch, rules.PatternSpread,
            rules.UnbandedPattern);
        if (form is not (BlockPattern.Detached or BlockPattern.BackToBack or BlockPattern.Perimeter)) { form = BlockPattern.Perimeter; }
        bool housing = rules.Plots.Applies(form);
        if (housing) { width = rules.Plots.FrontageTiles; }
        int depth = housing ? rules.Plots.DepthTiles
            : BlockPatterns.DepthTiles(form, BlockFace.South, blockTiles, rules.LotsPerSegment);
        if (SegmentSide.Count(line, width) > plots.Length) { plots = new SidePlot[SegmentSide.Count(line, width)]; }
        List<int> streets = OtherStreetsNear(world, segment, line, depth);
        if (!ClearSpan(world, streets, line, side, depth, out int from, out int to)) { return; }
        cut = SegmentSide.Cut(line, side, width, depth, rules.StreetHalfWidthTiles, plots, from, to);

        ulong segmentId = roads.Segments.Rows.IdAt(segment);
        for (int i = 0; i < cut; i++)
        {
            var front = line.PointAt(plots[i].Offset.Raw * Fixed.One);
            into.Add(new Plot(segmentId, side, plots[i].Offset.Raw, into.Count, segment, form,
                new Parcel(BlockFace.South, side, plots[i].Offset, plots[i].Geometry), default,
                new Tiles((int)IntegerMath.ShiftRight(front.East, Fixed.FractionalBits)),
                new Tiles((int)IntegerMath.ShiftRight(front.North, Fixed.FractionalBits)), true));
        }
    }

    private static bool ClaimRotated(World world, Proposal? proposal, Plot plot, ref OrientedRectangle ground)
    {
        int minimum = world.Rules.Lots.MinPlotDepthTiles;
        List<int> streets = OtherStreetsNear(world, plot.Segment, world.Roads.Segments.Centerline[plot.Segment], ground.Deep);
        for (int depth = ground.Deep; depth == ground.Deep || depth >= minimum && minimum > 0; depth--)
        {
            OrientedRectangle candidate = ground with { Deep = depth };
            if (!OnStreet(world, streets, candidate)
                && FreeRotated(world, proposal, plot.AddressEast, plot.AddressNorth, plot.Side, candidate)) { ground = candidate; return true; }
            if (minimum == 0) { return false; }
        }
        return false;
    }

    // Every Street other than this Segment whose reserved ground a plot beside it could reach.
    private static List<int> OtherStreetsNear(World world, int own, StreetArc line, int depth)
    {
        var streets = new List<int>();
        int half = world.Rules.Lots.StreetHalfWidthTiles;
        if (half <= 0) { return streets; }
        int reach = 2 * half + depth + 1;
        int west = (int)IntegerMath.ShiftRight(Smaller(line.A.East, line.B.East), Fixed.FractionalBits) - reach;
        int south = (int)IntegerMath.ShiftRight(Smaller(line.A.North, line.B.North), Fixed.FractionalBits) - reach;
        int east = (int)IntegerMath.ShiftRight(Larger(line.A.East, line.B.East), Fixed.FractionalBits) + reach;
        int north = (int)IntegerMath.ShiftRight(Larger(line.A.North, line.B.North), Fixed.FractionalBits) + reach;
        if (!line.IsStraight)
        {
            int radius = (int)IntegerMath.ShiftRight(line.Radius, Fixed.FractionalBits) + 1;
            int centerEast = (int)IntegerMath.ShiftRight(line.Center.East, Fixed.FractionalBits);
            int centerNorth = (int)IntegerMath.ShiftRight(line.Center.North, Fixed.FractionalBits);
            west = Smaller(west, centerEast - radius - reach); south = Smaller(south, centerNorth - radius - reach);
            east = Larger(east, centerEast + radius + reach); north = Larger(north, centerNorth + radius + reach);
        }
        RoadGraph roads = world.Roads;
        foreach (int segment in roads.Residency.In(new Tiles(west), new Tiles(south), new Tiles(east - west + 1), new Tiles(north - south + 1)))
        {
            if (segment != own && roads.Segments.Rows.IsLive(segment)
                && (RoadKind)roads.Segments.Kind[segment] != RoadKind.FootPath) { streets.Add(segment); }
        }
        return streets;
    }

    // The stretch of a Segment side where a plot of this depth stays off every other Street's
    // reserved ground, found one Tile of frontage at a time inward from each end.
    private static bool ClearSpan(World world, List<int> streets, StreetArc line, StreetSide side, int depth,
        out int from, out int to)
    {
        from = 0; to = line.Length;
        if (streets.Count == 0) { return true; }
        int half = world.Rules.Lots.StreetHalfWidthTiles;
        while (from + Fixed.One <= to && Blocked(from, from + Fixed.One)) { from += Fixed.One; }
        while (to - Fixed.One >= from && Blocked(to - Fixed.One, to)) { to -= Fixed.One; }
        return to - from >= Fixed.One;

        bool Blocked(int start, int end) =>
            SegmentSide.Plot(line, side, start, end, depth, half, out OrientedRectangle column)
            && OnStreet(world, streets, column);
    }

    private static bool OnStreet(World world, List<int> streets, OrientedRectangle ground)
    {
        if (streets.Count == 0) { return false; }
        long reach = (long)world.Rules.Lots.StreetHalfWidthTiles * Fixed.One;
        for (int column = 0; column < ground.Wide; column++)
        {
            long along = 2L * column + 1;
            for (int row = 0; row < ground.Deep; row++)
            {
                long back = 2L * row + 1;
                long east = ground.EastQ16 + IntegerMath.FloorDiv(along * ground.AxisEastQ16 - back * ground.AxisNorthQ16, 2);
                long north = ground.NorthQ16 + IntegerMath.FloorDiv(along * ground.AxisNorthQ16 + back * ground.AxisEastQ16, 2);
                foreach (int segment in streets)
                {
                    if (world.Roads.Segments.Centerline[segment].DistanceTo(east, north) <= reach) { return true; }
                }
            }
        }
        return false;
    }

    private static long Smaller(long a, long b) => a < b ? a : b;

    private static long Larger(long a, long b) => a > b ? a : b;

    private static int Smaller(int a, int b) => a < b ? a : b;

    private static int Larger(int a, int b) => a > b ? a : b;

    private static bool FreeRotated(World world, Proposal? proposal, Tiles east, Tiles north, StreetSide side, OrientedRectangle ground)
    {
        foreach (int slot in Near(world, ground.Bounds, east, north))
        {
            if (Takes(world.Lots.Parcel(slot), world.Lots.East[slot], world.Lots.North[slot], (StreetSide)world.Lots.Side[slot])) { return false; }
        }
        if (proposal is null) { return true; }
        foreach (var plot in proposal.Plots)
        {
            if (Takes(plot.Ground, plot.East, plot.North, plot.Side)) { return false; }
        }
        return true;

        bool Takes(OrientedRectangle lot, Tiles lotEast, Tiles lotNorth, StreetSide lotSide) =>
            ground.Overlaps(lot) || (lotEast == east && lotNorth == north && lotSide == side);
    }

    // Every Lot that could overlap the ground or share the Address.
    private static LotResidency.Query Near(World world, LandRectangle ground, Tiles east, Tiles north)
    {
        long west = east.Raw, south = north.Raw, eastEnd = east.Raw, northEnd = north.Raw;
        if (ground.Width > 0 && ground.Height > 0)
        {
            if (ground.X < west) { west = ground.X; }
            if (ground.Y < south) { south = ground.Y; }
            if ((long)ground.X + ground.Width > eastEnd) { eastEnd = (long)ground.X + ground.Width; }
            if ((long)ground.Y + ground.Height > northEnd) { northEnd = (long)ground.Y + ground.Height; }
        }
        return world.LotsInCells.Near(world.Lots, west, south, eastEnd, northEnd);
    }

    private static LandRectangle Around(ReadOnlySpan<SidePlot> plots)
    {
        LandRectangle around = default;
        foreach (SidePlot plot in plots)
        {
            LandRectangle b = plot.Geometry.Bounds;
            if (!b.IsValid) { continue; }
            if (!around.IsValid) { around = b; continue; }
            int west = b.X < around.X ? b.X : around.X, south = b.Y < around.Y ? b.Y : around.Y;
            int east = b.X + b.Width > around.X + around.Width ? b.X + b.Width : around.X + around.Width;
            int north = b.Y + b.Height > around.Y + around.Height ? b.Y + b.Height : around.Y + around.Height;
            around = new LandRectangle(west, south, east - west, north - south);
        }
        return around;
    }
}
