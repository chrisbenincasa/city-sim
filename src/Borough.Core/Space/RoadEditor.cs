using System.Runtime.InteropServices;
using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Input;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// Unified Street-edit coordinator owning both lattice (<see cref="ApplyConnect"/>) and freeform
/// (<see cref="LayStreet"/>, <see cref="RemoveStreet"/>) road edits, geometric Street queries, and
/// the single canonical post-edit choreography (splits, frontage, sealing, parking, resubdivision).
/// </summary>
public sealed class RoadEditor
{
    private readonly World _world;

    public RoadEditor(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        _world = world;
    }

    /// <summary>Applies a validated lattice <see cref="CommandKind.Connect"/> lay or bulldoze.</summary>
    internal void ApplyConnect(Command command, ConnectPayload payload)
    {
        int column = _world.Roads.Streets.Lattice.LineAt(command.East.Raw);
        int row = _world.Roads.Streets.Lattice.LineAt(command.North.Raw);

        // The Segments this lay created or bulldozed, which is the only ground it may front or sever.
        Span<int> laid = stackalloc int[payload.Segments];
        Span<int> bulldozed = stackalloc int[payload.Segments];
        int created = 0;
        int removed = 0;
        bool changed = false;

        for (int i = 0; i < payload.Segments; i++)
        {
            (int c, int r) = payload.Axis == StreetAxis.East ? (column + i, row) : (column, row + i);

            if (payload.Action != ConnectAction.Lay)
            {
                int seg = _world.Roads.Streets.SegmentOn(c, r, payload.Axis);
                if (_world.Roads.BulldozeStreet(c, r, payload.Axis))
                {
                    if (seg != Rows.NoSlot) { bulldozed[removed++] = seg; }
                    changed = true;
                }
                continue;
            }

            if (!_world.Roads.LayStreet(c, r, payload.Axis))
            {
                continue;
            }

            laid[created++] = _world.Roads.Streets.SegmentOn(c, r, payload.Axis);
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        // Lattice Connect does not seal Street tiles; keep sealAttached: false to preserve exact hashes.
        FinishEdit(bulldozed[..removed], laid[..created], sealAttached: false);
    }

    /// <summary>
    /// Lays a freeform Street and brings everything that names a Segment along with it.
    /// </summary>
    /// <remarks>
    /// Addresses past a split move to the Segment the split created, and every planned route over
    /// a split Segment gains a hop for the created half. The new Street seals its ground, fronts the
    /// unfronted Lots beside it, and the land is re-lotted.
    /// </remarks>
    public StreetLayRefusal LayStreet(int aEast, int aNorth, int bEast, int bNorth, int sagitta)
    {
        var splits = new List<SegmentSplit>();
        var laid = new List<int>();
        StreetLayRefusal refusal = _world.Roads.LayStreet(aEast, aNorth, bEast, bNorth, sagitta, splits, laid);
        if (refusal != StreetLayRefusal.None) { return refusal; }

        ApplySplits(splits);
        FinishEdit([], CollectionsMarshal.AsSpan(laid), sealAttached: true);
        return StreetLayRefusal.None;
    }

    /// <summary>Removes one Street Segment and re-lots the land it fronted.</summary>
    /// <remarks>
    /// A Lot that loses its Street keeps standing unfronted while a Building occupies it, and a
    /// vacant one is freed (<c>adr/0079</c>). Car Parks on the Segment keep their rows with no Address.
    /// </remarks>
    public void RemoveStreet(int segment)
    {
        _world.Roads.RemoveSegment(segment);
        ReadOnlySpan<int> severed = [segment];
        FinishEdit(severed, [], sealAttached: false);
    }

    /// <summary>
    /// The Street Segment whose centerline passes nearest the Tile's center, within the Street's
    /// half-width, or -1.
    /// </summary>
    /// <remarks>An exact tie goes to the lower monotonic Segment id.</remarks>
    public int StreetAt(Tiles east, Tiles north)
    {
        int half = _world.Rules.Lots.StreetHalfWidthTiles;
        long centerEast = (long)east.Raw * Fixed.One + (Fixed.One >> 1);
        long centerNorth = (long)north.Raw * Fixed.One + (Fixed.One >> 1);
        int nearest = -1, nearestDistance = 0;
        foreach (int segment in _world.Roads.Residency.Near(east, north, new Tiles(half + 1)))
        {
            if (!_world.Roads.Segments.Rows.IsLive(segment)
                || (RoadKind)_world.Roads.Segments.Kind[segment] != RoadKind.Street)
            {
                continue;
            }

            int distance = _world.Roads.Segments.Centerline[segment].DistanceTo(centerEast, centerNorth);
            if (distance > half * Fixed.One) { continue; }
            if (nearest < 0 || distance < nearestDistance
                || (distance == nearestDistance
                    && _world.Roads.Segments.Rows.IdAt(segment) < _world.Roads.Segments.Rows.IdAt(nearest)))
            {
                nearest = segment;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    /// <summary>Live Lots whose parcel the Street's paved width crosses, in slot order.</summary>
    /// <remarks>
    /// The paved width is one rectangle per Tile of length, two half-widths deep and turned to the
    /// tangent there. A rectangle centered within a half-width of a Segment's centerline lies on that
    /// Segment's reserved ground, which every parcel beside it already includes, so it clears
    /// nothing. A Street that joins or crosses another at an angle therefore does not reach the Lots
    /// across it.
    /// </remarks>
    public List<int> LotsUnder(StreetArc line)
    {
        var under = new List<int>();
        int half = _world.Rules.Lots.StreetHalfWidthTiles;
        if (half <= 0) { return under; }

        int steps = (int)IntegerMath.FloorDiv((long)line.Length + Fixed.One - 1, Fixed.One);
        var paved = new List<OrientedRectangle>(steps);
        int west = int.MaxValue, south = int.MaxValue, east = int.MinValue, north = int.MinValue;
        for (int step = 0; step < steps; step++)
        {
            int offset = Larger(0, Smaller(step * Fixed.One, line.Length - Fixed.One));
            if (OnReservedGround(line.PointAt(Smaller(offset + (Fixed.One >> 1), line.Length)), half)) { continue; }
            var point = line.PointAt(offset);
            var tangent = line.TangentAt(offset);
            var piece = new OrientedRectangle(
                (int)(point.East + (long)tangent.North * half), (int)(point.North - (long)tangent.East * half),
                tangent.East, tangent.North, 1, 2 * half);
            paved.Add(piece);
            LandRectangle bounds = piece.Bounds;
            west = Smaller(west, bounds.X);
            south = Smaller(south, bounds.Y);
            east = Larger(east, bounds.X + bounds.Width);
            north = Larger(north, bounds.Y + bounds.Height);
        }

        if (paved.Count == 0) { return under; }

        var box = new LandRectangle(Larger(0, west), Larger(0, south), east - Larger(0, west), north - Larger(0, south));
        OrientedRectangle boxOriented = OrientedRectangle.FromBounds(box);
        foreach (int slot in _world.LotsInCells.Near(_world.Lots, box.X, box.Y, (long)box.X + box.Width, (long)box.Y + box.Height))
        {
            OrientedRectangle parcel = _world.Lots.Parcel(slot);
            if (!boxOriented.Overlaps(parcel)) { continue; }
            foreach (OrientedRectangle piece in paved)
            {
                if (piece.Overlaps(parcel)) { under.Add(slot); break; }
            }
        }

        under.Sort();
        return under;
    }

    private void FinishEdit(ReadOnlySpan<int> severed, ReadOnlySpan<int> attached, bool sealAttached)
    {
        if (!severed.IsEmpty)
        {
            _world.Frontage.Sever(_world.Lots, severed);
        }

        if (sealAttached)
        {
            foreach (int segment in attached)
            {
                StreetSealing.Seal(_world.Layers, _world.Roads.Segments.Centerline[segment]);
            }
        }

        if (!attached.IsEmpty)
        {
            _world.Frontage.AttachTo(_world.Lots, _world.LotsInCells, _world.Roads, attached);
        }

        // Before Resubdivide, because the Parking Shed's index is keyed on Segment slots and
        // resubdividing unlists the Car Parks of the Lots it frees.
        _world.CarParksOnSegments.Rebuild(_world.CarParks, _world.Roads.Segments);
        LotSubdivider.Resubdivide(_world);
    }

    private void ApplySplits(List<SegmentSplit> splits)
    {
        foreach (SegmentSplit split in splits)
        {
            _world.Frontage.Split(_world.Lots, _world.Roads.Segments, split.Original, split.Created, split.Retained);
            Handle<RoadSegment> from = _world.Roads.Segments.Rows.At(split.Original);
            Handle<RoadSegment> to = _world.Roads.Segments.Rows.At(split.Created);
            MoveAddresses(_world.CarParks.Rows, _world.CarParks.WhereSegment, _world.CarParks.WhereOffset, from, to, split.Retained);
            MoveAddresses(_world.Trips.Rows, _world.Trips.OriginSegment, _world.Trips.OriginOffset, from, to, split.Retained);
            MoveAddresses(_world.Trips.Rows, _world.Trips.DestinationSegment, _world.Trips.DestinationOffset, from, to, split.Retained);
            MoveAddresses(_world.Legs.Rows, _world.Legs.FromSegment, _world.Legs.FromOffset, from, to, split.Retained);
            MoveAddresses(_world.Legs.Rows, _world.Legs.ToSegment, _world.Legs.ToOffset, from, to, split.Retained);
            SplitRouteHops(from, to);
        }
    }

    private bool OnReservedGround((long East, long North) at, int half)
    {
        var tile = (new Tiles((int)IntegerMath.ShiftRight(at.East, Fixed.FractionalBits)),
            new Tiles((int)IntegerMath.ShiftRight(at.North, Fixed.FractionalBits)));
        foreach (int segment in _world.Roads.Residency.Near(tile.Item1, tile.Item2, new Tiles(half + 1)))
        {
            if (_world.Roads.Segments.Rows.IsLive(segment)
                && (RoadKind)_world.Roads.Segments.Kind[segment] != RoadKind.FootPath
                && _world.Roads.Segments.Centerline[segment].DistanceTo(at.East, at.North) <= half * Fixed.One)
            {
                return true;
            }
        }

        return false;
    }

    private static int Smaller(int a, int b) => a < b ? a : b;

    private static int Larger(int a, int b) => a > b ? a : b;

    private static void MoveAddresses<TRow>(Rows<TRow> rows, HandleColumn<RoadSegment> segment, Column<Tiles> offset,
        Handle<RoadSegment> from, Handle<RoadSegment> to, Tiles retained) where TRow : unmanaged
    {
        for (int slot = 0; slot < rows.SlotCount; slot++)
        {
            if (!rows.IsLive(slot) || segment[slot] != from || offset[slot].Raw <= retained.Raw) { continue; }
            segment[slot] = to;
            offset[slot] = new Tiles(offset[slot].Raw - retained.Raw);
        }
    }

    /// <summary>Gives every route over <paramref name="from"/> a hop over the half split off into <paramref name="to"/>.</summary>
    /// <remarks>
    /// <paramref name="from"/> keeps the part nearer its NodeA. A forward hop crosses it and then
    /// <paramref name="to"/>; a backward hop crosses <paramref name="to"/> first, so that hop is
    /// renamed and the original follows it. A Leg's first hop starts at its own Address and its last
    /// hop ends at one, so either keeps only the half it drives when that Address lies on the other
    /// side of the split. Addresses must already have moved. A Vehicle already on the hop keeps the
    /// arrival time it was priced at for the whole Segment, and its volume follows a renamed hop to
    /// <paramref name="to"/>, where its <c>TripEngine.Leave</c> will take it off.
    /// </remarks>
    private void SplitRouteHops(Handle<RoadSegment> from, Handle<RoadSegment> to)
    {
        for (int leg = 0; leg < _world.Legs.Rows.SlotCount; leg++)
        {
            if (!_world.Legs.Rows.IsLive(leg)) { continue; }
            int hop = _world.Legs.RouteHead[leg] - 1;
            while (hop >= 0)
            {
                int next = _world.RouteHops.Next[hop] - 1;
                if (_world.RouteHops.Segment[hop] == from)
                {
                    bool forward = _world.RouteHops.Forward[hop] != 0;
                    bool first = hop == _world.Legs.RouteHead[leg] - 1;
                    bool last = hop == _world.Legs.RouteTail[leg] - 1;
                    Handle<RoadSegment> start = _world.Legs.FromSegment[leg], end = _world.Legs.ToSegment[leg];
                    bool near = forward ? !(first && start == to) : !(last && end == to);
                    bool far = forward ? !(last && end == from) : !(first && start == from);
                    if (near && far)
                    {
                        int added = _world.RouteHops.Rows.Resolve(_world.RouteHops.Create(
                            _world.Roads.Segments, _world.Roads.Segments.Rows.Resolve(forward ? to : from), forward));
                        if (!forward) { _world.RouteHops.Segment[hop] = to; }
                        _world.Legs.Route(_world.RouteHops).InsertAfter(leg, hop, added);
                    }
                    else if (far)
                    {
                        _world.RouteHops.Segment[hop] = to;
                    }
                }

                hop = next;
            }
        }

        // To is new, so a Traveller whose hop now names it was entered onto from.
        int fromSlot = _world.Roads.Segments.Rows.Resolve(from), toSlot = _world.Roads.Segments.Rows.Resolve(to);
        for (int traveller = 0; traveller < _world.Travellers.Rows.SlotCount; traveller++)
        {
            if (!_world.Travellers.Rows.IsLive(traveller)) { continue; }
            int hop = _world.Travellers.CurrentHop[traveller];
            if (hop == Rows.NoSlot || _world.RouteHops.Segment[hop] != to) { continue; }
            if (_world.RouteHops.Forward[hop] != 0)
            {
                _world.Roads.Segments.VolumeForward[fromSlot]--;
                _world.Roads.Segments.VolumeForward[toSlot]++;
            }
            else
            {
                _world.Roads.Segments.VolumeBackward[fromSlot]--;
                _world.Roads.Segments.VolumeBackward[toSlot]++;
            }
        }
    }
}
