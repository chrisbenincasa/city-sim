using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// <b>The contact between a Lot and a Street it can take access from.</b> A Lot <em>saves</em> its
/// frontage — Segment handle, offset and side (<c>adr/0174</c>) — and this class is what writes it.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>CONTEXT.md</c> → Frontage: <i>"frontage is arithmetic, not a rule"</i></b>, and this class is
/// that sentence. Block geometry decides whether a parcel touches a street at all; nothing here
/// consults a Ruleset about policy, only about the lattice spacing and how many Lots a Segment holds.
/// </para>
/// <para>
/// <b>Four operations, and only one of them runs on a load.</b> <see cref="Attach"/> gives a
/// just-created Lot the Segment under it, and <see cref="AttachTo"/> does the same for the Segments
/// one lay created. <see cref="Sever"/> unfronts the Lots a bulldoze left
/// pointing at nothing. <see cref="Split"/> moves the Lots past a Segment split onto the new
/// Segment. <see cref="Rebuild"/> is the derived half — the per-Segment claim mask, and nothing else.
/// </para>
/// <para>
/// ⚠ <b>Frontage has two homes now, the Lot and the Segment</b>, so every Street edit has to migrate
/// the Lots it touches rather than letting a rebuild find them again. That is the cost
/// <c>adr/0174</c> accepts: a freeform Street has no lattice line to run the old derivation backwards
/// from, and a nearest-Segment search is ambiguous at corners and on curves.
/// </para>
/// </remarks>
public sealed class Frontage
{
    private byte[] _claimed = [];
    private int[] _segHead = [];
    private int[] _segTail = [];

    /// <summary>
    /// Where the <paramref name="index"/>th Lot on a Segment sits, measured from the A endpoint.
    /// </summary>
    /// <remarks>
    /// <b>Midpoints of equal shares rather than fenceposts</b>, so no Lot lands on an intersection and
    /// the spacing is symmetric about the Segment's centre. At the shipped figures — five Lots on a
    /// 32-Tile block face — that is 3, 9, 16, 22, 28.
    /// </remarks>
    public static Tiles OffsetOf(int index, int lotsPerSegment, int blockTiles) =>
        new(IntegerMath.FloorDiv(blockTiles * ((2 * index) + 1), 2 * lotsPerSegment));

    /// <summary>
    /// Which side of a Segment the <paramref name="index"/>th Lot sits on.
    /// </summary>
    /// <remarks>
    /// <b>Alternating, which is odd-and-even house numbering</b> — and that is not a coincidence
    /// dressed up as one. `CONTEXT.md` → Address says the word <em>Address</em> was chosen <i>"because
    /// a street address is literally this triple: a distance along a street plus an odd or even
    /// side"</i>. Walking a Segment and alternating is that sentence executed, and it is what splits a
    /// Segment's Lots between the two blocks that share it.
    /// </remarks>
    public static StreetSide SideOf(int index) =>
        (index & 1) == 0 ? StreetSide.Left : StreetSide.Right;

    /// <summary>Whether a Segment's Lots on this side have already been laid.</summary>
    public bool Claimed(int segmentSlot, StreetSide side) =>
        segmentSlot >= 0
        && segmentSlot < _claimed.Length
        && (_claimed[segmentSlot] & Bit(side)) != 0;

    /// <summary>Records that a Segment's Lots on this side now exist.</summary>
    public void Claim(int segmentSlot, StreetSide side)
    {
        if (segmentSlot < 0)
        {
            return;
        }

        EnsureSegment(segmentSlot);
        _claimed[segmentSlot] |= Bit(side);
    }

    /// <summary>
    /// Indexes a Lot on the Segment it fronts, maintaining ascending slot order and the claim mask.
    /// </summary>
    public void Add(LotTable lots, int segmentSlot, int lotSlot)
    {
        ArgumentNullException.ThrowIfNull(lots);

        if (segmentSlot < 0)
        {
            return;
        }

        EnsureSegment(segmentSlot);
        SegmentList(lots).InsertOrdered(segmentSlot, lotSlot);
        _claimed[segmentSlot] |= Bit((StreetSide)lots.Side[lotSlot]);
    }

    /// <summary>
    /// Removes a Lot from a Segment's frontage list and refreshes that Segment's claim mask.
    /// </summary>
    public void Remove(LotTable lots, int segmentSlot, int lotSlot)
    {
        ArgumentNullException.ThrowIfNull(lots);

        if (segmentSlot < 0 || segmentSlot >= _segHead.Length)
        {
            return;
        }

        SegmentList(lots).Remove(segmentSlot, lotSlot);

        byte mask = 0;
        int encoded = _segHead[segmentSlot];
        Span<int> next = lots.FrontageNext.Span;

        while (encoded != 0)
        {
            int slot = encoded - 1;
            mask |= Bit((StreetSide)lots.Side[slot]);
            encoded = next[slot];
        }

        _claimed[segmentSlot] = mask;
    }

    /// <summary>The live Lots fronting a Segment, in ascending slot order.</summary>
    public SegmentLots LotsOn(LotTable lots, int segmentSlot)
    {
        ArgumentNullException.ThrowIfNull(lots);

        int head = segmentSlot >= 0 && segmentSlot < _segHead.Length ? _segHead[segmentSlot] : 0;
        return new SegmentLots(head, lots.FrontageNext.Span);
    }

    /// <summary>
    /// Rebuilds the per-Segment claim mask and <c>Segment → Lots</c> intrusive lists from saved frontage.
    /// </summary>
    public void Rebuild(LotTable lots)
    {
        ArgumentNullException.ThrowIfNull(lots);

        Array.Clear(_claimed);
        Array.Clear(_segHead);
        Array.Clear(_segTail);
        lots.FrontageNext.Span.Clear();

        for (int slot = 0; slot < lots.Rows.SlotCount; slot++)
        {
            if (!lots.Rows.IsLive(slot))
            {
                continue;
            }

            int segment = lots.FrontageOn(slot);

            if (segment != Rows.NoSlot)
            {
                EnsureSegment(segment);
                SegmentList(lots).Append(segment, slot);
                _claimed[segment] |= Bit((StreetSide)lots.Side[slot]);
            }
        }
    }

    /// <summary>
    /// Saves the lattice Segment under every Lot that has no frontage.
    /// </summary>
    /// <remarks>
    /// <b>A creation-time pass.</b> It writes saved state, so nothing on the load path may call it —
    /// a Lot's frontage comes out of the save already. A Lot that already fronts something is left
    /// alone, which is what keeps a Lot on the Segment it was carved against.
    /// </remarks>
    /// <returns>How many Lots gained frontage.</returns>
    public static int Attach(LotTable lots, StreetGrid streets, RoadSegmentTable segments) =>
        Attach(lots, streets, segments, laid: default, onlyLaid: false);

    /// <summary>
    /// Saves one of the Segments in <paramref name="laid"/> under every unfronted Lot sitting near it,
    /// using <see cref="LotResidency"/> to avoid a whole-world Lot scan and updating this index.
    /// </summary>
    /// <returns>How many Lots gained frontage.</returns>
    public int AttachTo(LotTable lots, LotResidency residency, RoadGraph roads, ReadOnlySpan<int> laid)
    {
        ArgumentNullException.ThrowIfNull(lots);
        ArgumentNullException.ThrowIfNull(residency);
        ArgumentNullException.ThrowIfNull(roads);

        if (laid.IsEmpty)
        {
            return 0;
        }

        int fronted = 0;

        foreach (int laidSegment in laid)
        {
            if (laidSegment == Rows.NoSlot || !roads.Segments.Rows.IsLive(laidSegment))
            {
                continue;
            }

            StreetArc arc = roads.Segments.Centerline[laidSegment];
            long sagitta = roads.Segments.Sagitta[laidSegment].Raw;
            if (sagitta < 0) { sagitta = -sagitta; }
            long margin = IntegerMath.CeilDiv(sagitta, Fixed.One) + 2;
            long aEast = IntegerMath.FloorDiv(arc.A.East, Fixed.One);
            long aNorth = IntegerMath.FloorDiv(arc.A.North, Fixed.One);
            long bEast = IntegerMath.FloorDiv(arc.B.East, Fixed.One);
            long bNorth = IntegerMath.FloorDiv(arc.B.North, Fixed.One);
            long west = (aEast < bEast ? aEast : bEast) - margin;
            long south = (aNorth < bNorth ? aNorth : bNorth) - margin;
            long eastEnd = (aEast > bEast ? aEast : bEast) + margin;
            long northEnd = (aNorth > bNorth ? aNorth : bNorth) + margin;

            foreach (int slot in residency.Near(lots, west, south, eastEnd, northEnd))
            {
                if (!lots.Rows.IsLive(slot) || lots.HasFrontage(slot)) { continue; }

                int best = BestLaidSegment(lots, roads, laid, slot, out int bestOffset);
                if (best == Rows.NoSlot) { continue; }

                lots.Front(slot, roads.Segments.Rows.At(best), new Tiles((int)IntegerMath.FloorDiv(bestOffset, Fixed.One)));
                Add(lots, best, slot);
                fronted++;
            }
        }

        return fronted;
    }

    /// <summary>
    /// Saves one of the Segments in <paramref name="laid"/> under every unfronted Lot sitting on it.
    /// </summary>
    /// <returns>How many Lots gained frontage.</returns>
    public static int AttachTo(LotTable lots, RoadGraph roads, ReadOnlySpan<int> laid)
    {
        ArgumentNullException.ThrowIfNull(lots);
        ArgumentNullException.ThrowIfNull(roads);

        int fronted = 0;
        for (int slot = 0; slot < lots.Rows.SlotCount; slot++)
        {
            if (!lots.Rows.IsLive(slot) || lots.HasFrontage(slot)) { continue; }

            int best = BestLaidSegment(lots, roads, laid, slot, out int bestOffset);
            if (best == Rows.NoSlot) { continue; }

            lots.Front(slot, roads.Segments.Rows.At(best), new Tiles((int)IntegerMath.FloorDiv(bestOffset, Fixed.One)));
            fronted++;
        }

        return fronted;
    }

    private static int BestLaidSegment(
        LotTable lots, RoadGraph roads, ReadOnlySpan<int> laid, int slot, out int bestOffset)
    {
        long east = (long)lots.East[slot].Raw * Fixed.One;
        long north = (long)lots.North[slot].Raw * Fixed.One;
        int best = Rows.NoSlot, bestDistance = int.MaxValue;
        bestOffset = 0;

        foreach (int segment in roads.Residency.Near(lots.East[slot], lots.North[slot], new Tiles(2)))
        {
            if (!laid.Contains(segment)) { continue; }
            StreetArc line = roads.Segments.Centerline[segment];
            int distance = line.DistanceTo(east, north);
            int along = line.OffsetAlong(east, north);
            if (distance > Fixed.One + (Fixed.One >> 1) || along <= 0 || along >= line.Length
                || OnSide(line, along, lots.Parcel(slot).Center) != (StreetSide)lots.Side[slot]) { continue; }
            if (distance < bestDistance || (distance == bestDistance
                && roads.Segments.Rows.IdAt(segment) < roads.Segments.Rows.IdAt(best)))
            {
                (best, bestDistance, bestOffset) = (segment, distance, along);
            }
        }

        return best;
    }

    private static StreetSide OnSide(StreetArc line, int along, (int East, int North) point)
    {
        var at = line.PointAt(along);
        var tangent = line.TangentAt(along);
        long cross = ((long)tangent.East * (point.North - at.North)) - ((long)tangent.North * (point.East - at.East));
        return cross >= 0 ? StreetSide.Left : StreetSide.Right;
    }

    private static int Attach(
        LotTable lots,
        StreetGrid streets,
        RoadSegmentTable segments,
        ReadOnlySpan<int> laid,
        bool onlyLaid)
    {
        ArgumentNullException.ThrowIfNull(lots);
        ArgumentNullException.ThrowIfNull(streets);
        ArgumentNullException.ThrowIfNull(segments);

        int fronted = 0;

        for (int slot = 0; slot < lots.Rows.SlotCount; slot++)
        {
            if (!lots.Rows.IsLive(slot) || lots.HasFrontage(slot))
            {
                continue;
            }

            int segment = Locate(streets, lots.East[slot], lots.North[slot], out Tiles offset);

            if (segment == Rows.NoSlot || !segments.Rows.IsLive(segment))
            {
                continue;
            }

            if (onlyLaid && !laid.Contains(segment))
            {
                continue;
            }

            lots.Front(slot, segments.Rows.At(segment), offset);
            fronted++;
        }

        return fronted;
    }

    /// <summary>
    /// Unfronts every Lot listed on <paramref name="segmentSlot"/> whose Segment has been freed,
    /// in <c>O(lots_on_segment)</c>.
    /// </summary>
    public int Sever(LotTable lots, int segmentSlot)
    {
        ArgumentNullException.ThrowIfNull(lots);

        if (segmentSlot < 0 || segmentSlot >= _segHead.Length)
        {
            return 0;
        }

        int severed = 0;
        Span<int> next = lots.FrontageNext.Span;
        int encoded = _segHead[segmentSlot];
        _segHead[segmentSlot] = 0;
        _segTail[segmentSlot] = 0;
        _claimed[segmentSlot] = 0;

        while (encoded != 0)
        {
            int slot = encoded - 1;
            encoded = next[slot];
            next[slot] = 0;

            if (!lots.Rows.IsLive(slot) || lots.FrontageSegment[slot].IsNone || lots.HasFrontage(slot))
            {
                continue;
            }

            lots.Unfront(slot);
            severed++;
        }

        return severed;
    }

    /// <summary>Unfronts every Lot listed on any Segment in <paramref name="segments"/>.</summary>
    public int Sever(LotTable lots, ReadOnlySpan<int> segments)
    {
        ArgumentNullException.ThrowIfNull(lots);

        int severed = 0;

        foreach (int segment in segments)
        {
            severed += Sever(lots, segment);
        }

        return severed;
    }

    /// <summary>
    /// Unfronts every Lot whose Segment has been freed under it.
    /// </summary>
    /// <returns>How many Lots lost frontage.</returns>
    public static int Sever(LotTable lots)
    {
        ArgumentNullException.ThrowIfNull(lots);

        int severed = 0;

        for (int slot = 0; slot < lots.Rows.SlotCount; slot++)
        {
            if (!lots.Rows.IsLive(slot) || lots.FrontageSegment[slot].IsNone || lots.HasFrontage(slot))
            {
                continue;
            }

            lots.Unfront(slot);
            severed++;
        }

        return severed;
    }

    /// <summary>
    /// Moves the Lots past a Segment split onto <paramref name="created"/> in
    /// <c>O(lots_on_segment)</c>, updating both Segments' lists and claim masks.
    /// </summary>
    /// <returns>How many Lots moved.</returns>
    public int Split(
        LotTable lots, RoadSegmentTable segments, int original, int created, Tiles retainedTiles)
    {
        ArgumentNullException.ThrowIfNull(lots);
        ArgumentNullException.ThrowIfNull(segments);

        if (original < 0 || original >= _segHead.Length)
        {
            return 0;
        }

        EnsureSegment(created);

        Handle<RoadSegment> target = segments.Rows.At(created);
        int moved = 0;
        Span<int> next = lots.FrontageNext.Span;
        int encoded = _segHead[original];
        int prevKept = 0;
        int newOrigHead = 0;
        int newOrigTail = 0;
        byte origClaim = 0;
        IndexList list = SegmentList(lots);

        while (encoded != 0)
        {
            int slot = encoded - 1;
            int following = next[slot];
            next[slot] = 0;

            if (!lots.Rows.IsLive(slot) || lots.FrontageOn(slot) != original)
            {
                encoded = following;
                continue;
            }

            Tiles offset = lots.FrontageOffset[slot];

            if (offset.Raw > retainedTiles.Raw)
            {
                lots.Front(slot, target, new Tiles(offset.Raw - retainedTiles.Raw));
                list.InsertOrdered(created, slot);
                _claimed[created] |= Bit((StreetSide)lots.Side[slot]);
                moved++;
            }
            else
            {
                if (prevKept == 0)
                {
                    newOrigHead = slot + 1;
                }
                else
                {
                    next[prevKept - 1] = slot + 1;
                }

                prevKept = slot + 1;
                newOrigTail = slot + 1;
                origClaim |= Bit((StreetSide)lots.Side[slot]);
            }

            encoded = following;
        }

        _segHead[original] = newOrigHead;
        _segTail[original] = newOrigTail;
        _claimed[original] = origClaim;

        return moved;
    }

    private IndexList SegmentList(LotTable lots) =>
        new(_segHead.AsSpan(), _segTail.AsSpan(), lots.FrontageNext);

    private void EnsureSegment(int segmentSlot)
    {
        if (segmentSlot < _claimed.Length)
        {
            return;
        }

        // No Math.Max -- BOR0202 bans System.Math outright in the core.
        int doubled = _claimed.Length * 2;
        int size = doubled > segmentSlot ? doubled : segmentSlot + 1;

        Array.Resize(ref _claimed, size);
        Array.Resize(ref _segHead, size);
        Array.Resize(ref _segTail, size);
    }

    /// <summary>Zero-allocation enumerator over the Lots fronting one Road Segment.</summary>
    public ref struct SegmentLots
    {
        private readonly ReadOnlySpan<int> _next;
        private int _encoded;

        internal SegmentLots(int head, ReadOnlySpan<int> next)
        {
            _encoded = head;
            _next = next;
            Current = Rows.NoSlot;
        }

        public readonly SegmentLots GetEnumerator() => this;

        public int Current { get; private set; }

        public bool MoveNext()
        {
            if (_encoded == 0)
            {
                return false;
            }

            int slot = _encoded - 1;
            _encoded = _next[slot];
            Current = slot;
            return true;
        }
    }

    /// <summary>
    /// Which Street a position fronts, and how far along it — or <see cref="Rows.NoSlot"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A creation-time helper, and the lattice is its whole domain.</b> <see cref="Attach"/> is the
    /// only caller in the simulation; a Lot's frontage is read off the Lot once it has one.
    /// </para>
    /// <para>
    /// <b>A position exactly on an intersection fronts nothing</b>, and that is deliberate rather than
    /// an edge case left to fall out. `CONTEXT.md` → Address is emphatic that an Address is
    /// <i>"never a Node"</i>; a Lot at a corner would have to choose between two Segments, and the
    /// choice would be an arbitrary tie-break that the State Hash would then carry forever.
    /// </para>
    /// </remarks>
    public static int Locate(StreetGrid streets, Tiles east, Tiles north, out Tiles offset)
    {
        ArgumentNullException.ThrowIfNull(streets);

        offset = Tiles.Zero;

        int block = streets.BlockTiles;

        if (block <= 0 || east.Raw < 0 || north.Raw < 0)
        {
            return Rows.NoSlot;
        }

        int column = streets.Lattice.LineAt(east.Raw);
        int row = streets.Lattice.LineAt(north.Raw);
        int alongEast = east.Raw - streets.Lattice.EdgeOf(column);
        int alongNorth = north.Raw - streets.Lattice.EdgeOf(row);

        if (alongNorth == 0 && alongEast != 0)
        {
            offset = new Tiles(east.Raw - streets.Lattice.EdgeOf(streets.RunStart(column, row, StreetAxis.East)));
            return streets.Horizontal(column, row);
        }

        if (alongEast == 0 && alongNorth != 0)
        {
            offset = new Tiles(north.Raw - streets.Lattice.EdgeOf(streets.RunStart(column, row, StreetAxis.North)));
            return streets.Vertical(column, row);
        }

        return Rows.NoSlot;
    }

    /// <summary>
    /// Which lattice block a Lot belongs to — <b>the inverse of <see cref="LotSubdivider"/>'s four
    /// faces</b>, and a pure function of state the Lot already saves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>A POSITION ALONE CANNOT ANSWER THIS, and the side is what closes it.</b> Two blocks share
    /// every face line: the Segment at lattice row <c>r</c> is the north block's south face and the
    /// south block's north face, and both lay Lots along it. So a Lot at <c>north = r × block</c>
    /// belongs to block row <c>r</c> or to <c>r − 1</c> depending on <b>which side of the Street it
    /// stands on</b>, which is exactly what <c>adr/0074</c> says an Address is for.
    /// </para>
    /// <para>
    /// <b>The four constants are <see cref="LotSubdivider.SubdivideBlock"/>'s, read backwards.</b> A
    /// horizontal Segment runs eastward so Left is its north side, and a block takes Left of its
    /// <em>south</em> face — therefore a Left Lot on the Segment at row <c>r</c> is block row <c>r</c>,
    /// and a Right one is block row <c>r − 1</c>. A vertical Segment runs northward so Left is its
    /// west side, and a block takes Right of its <em>west</em> face — so the columns invert the other
    /// way round.
    /// </para>
    /// <para>
    /// ⚠ <b>It reads no derived state and rebuilds nothing</b>, which is why <c>plans/0053</c> step 2
    /// ships without the <c>LotTable.BlockSlot</c> column that plan proposed. A column would cost a
    /// clear on every <c>RebuildDerived</c> — <c>FrontageRebuildCostTests</c> measured that pass as
    /// <c>O(capacity)</c> and dominated by its clears — to save ten integer operations on a sample of
    /// three. ***The column is the right answer the day something wants this in bulk, and nothing
    /// does.***
    /// </para>
    /// </remarks>
    /// <returns><c>true</c> when the Lot fronts a lattice Segment at all.</returns>
    public static bool BlockOf(
        StreetGrid streets, Tiles east, Tiles north, StreetSide side, out int column, out int row) =>
        BlockOf(streets, east, north, side, out column, out row, out _);

    /// <inheritdoc cref="BlockOf(StreetGrid, Tiles, Tiles, StreetSide, out int, out int)"/>
    /// <remarks>
    /// <b>The overload that also names the FACE</b>, which is what pairs a Lot with its parcel:
    /// <see cref="BlockPatterns.Carve"/> produces parcels keyed by face and offset, and a Lot carries
    /// a position and a side. ⚠ <b>The face falls out of the same two tests</b> — a horizontal Segment
    /// runs eastward so Left is its north side, which makes the block's SOUTH face; a vertical one
    /// runs northward so Left is its west side, which makes the block's EAST face.
    /// </remarks>
    public static bool BlockOf(
        StreetGrid streets, Tiles east, Tiles north, StreetSide side,
        out int column, out int row, out BlockFace face)
    {
        ArgumentNullException.ThrowIfNull(streets);

        column = 0;
        row = 0;
        face = BlockFace.South;

        int block = streets.BlockTiles;

        if (block <= 0 || east.Raw < 0 || north.Raw < 0)
        {
            return false;
        }

        column = streets.Lattice.LineAt(east.Raw);
        row = streets.Lattice.LineAt(north.Raw);

        int alongEast = east.Raw - streets.Lattice.EdgeOf(column);
        int alongNorth = north.Raw - streets.Lattice.EdgeOf(row);

        // A horizontal face. The same test Locate makes, and for the same reason: a position exactly
        // on an intersection fronts nothing and belongs to no face.
        if (alongNorth == 0 && alongEast != 0)
        {
            if (side == StreetSide.Right)
            {
                row--;
                face = BlockFace.North;
            }

            return row >= 0 && Anchor(streets, ref column, ref row);
        }

        if (alongEast == 0 && alongNorth != 0)
        {
            face = BlockFace.West;

            if (side == StreetSide.Left)
            {
                column--;
                face = BlockFace.East;
            }

            return column >= 0 && Anchor(streets, ref column, ref row);
        }

        return false;
    }

    private static bool Anchor(StreetGrid streets, ref int column, ref int row)
    {
        if (column >= streets.Blocks || row >= streets.Blocks) { return true; }
        BlockGround block = streets.Block(column, row);
        (column, row) = (block.Column, block.Row);
        return true;
    }

    private static byte Bit(StreetSide side) => (byte)(side == StreetSide.Left ? 1 : 2);
}
