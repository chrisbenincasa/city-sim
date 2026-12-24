using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// Commercial building form classification, collapsing <see cref="BlockPattern"/> (including
/// <see cref="BlockPattern.HighStreetBlock"/>'s south-face department store split) into one
/// descriptor-indexed form enum.
/// </summary>
public enum CommercialForm : byte
{
    None = 0,
    TradeCentre,
    ShopHouse,
    DepartmentStore,
    Supermarket,
    PadSite,
    SalesYard,
    Precinct,
    MarketHall,
}

internal readonly record struct CommercialFormSpec(
    bool ShopOnly,
    bool FixedUnits,
    bool OwnsParking);

/// <summary>
/// Commercial building form dispatch, Unit raising/reshaping/rebuilding, and Unit tenancy
/// lifecycle.
/// </summary>
public sealed class UnitLayout
{
    private static readonly CommercialFormSpec[] Specs =
    [
        // None (ordinary residential / equal-unit building)
        new(ShopOnly: false, FixedUnits: false, OwnsParking: false),
        // TradeCentre
        new(ShopOnly: true, FixedUnits: true, OwnsParking: true),
        // ShopHouse (ground-floor shop Unit + upper-storey dwellings)
        new(ShopOnly: false, FixedUnits: true, OwnsParking: false),
        // DepartmentStore
        new(ShopOnly: true, FixedUnits: true, OwnsParking: false),
        // Supermarket
        new(ShopOnly: true, FixedUnits: true, OwnsParking: true),
        // PadSite
        new(ShopOnly: true, FixedUnits: true, OwnsParking: true),
        // SalesYard
        new(ShopOnly: true, FixedUnits: true, OwnsParking: true),
        // Precinct
        new(ShopOnly: true, FixedUnits: true, OwnsParking: true),
        // MarketHall (owns parking with 0 stalls, overriding kind's Parked rate)
        new(ShopOnly: true, FixedUnits: true, OwnsParking: true),
    ];

    private readonly World _world;

    public UnitLayout(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        _world = world;
    }

    internal static CommercialFormSpec SpecOf(CommercialForm form) => Specs[(int)form];

    /// <summary>
    /// Resolves a Building's commercial form, including <see cref="BlockPattern.HighStreetBlock"/>'s
    /// south-face <see cref="CommercialForm.DepartmentStore"/> vs non-south <see cref="CommercialForm.ShopHouse"/> split.
    /// </summary>
    public CommercialForm ResolveForm(int buildingSlot)
    {
        if (buildingSlot < 0
            || !_world.Buildings.Rows.IsLive(buildingSlot)
            || !_world.Lots.Rows.TryResolve(_world.Buildings.Lot[buildingSlot], out int lotSlot))
        {
            return CommercialForm.None;
        }

        BlockPattern pattern = _world.Lots.PatternOf(lotSlot);
        if (BlockPatterns.IsSupermarket(pattern)) { return CommercialForm.Supermarket; }
        if (BlockPatterns.IsPrecinct(pattern)) { return CommercialForm.Precinct; }

        return pattern switch
        {
            BlockPattern.CarParkCentre => CommercialForm.TradeCentre,
            BlockPattern.ShopHouseParade => CommercialForm.ShopHouse,
            BlockPattern.HighStreetBlock => FaceOf(lotSlot) == BlockFace.South
                ? CommercialForm.DepartmentStore
                : CommercialForm.ShopHouse,
            BlockPattern.PadSite => CommercialForm.PadSite,
            BlockPattern.SalesYard => CommercialForm.SalesYard,
            BlockPattern.MarketHall => CommercialForm.MarketHall,
            _ => CommercialForm.None,
        };
    }

    /// <summary>Whether a Building has a Unit no Business holds.</summary>
    public bool HasVacantUnit(int buildingSlot) => VacantUnit(buildingSlot) != Rows.NoSlot;

    /// <summary>
    /// The floor of the Unit a Business holds, in Tiles, or zero while it holds none.
    /// </summary>
    public int UnitFloorOf(int businessSlot) =>
        businessSlot >= 0
        && _world.Businesses.Rows.IsLive(businessSlot)
        && _world.Units.Rows.TryResolve(_world.Businesses.Unit[businessSlot], out int unit)
            ? _world.Units.Floor[unit]
            : 0;

    /// <summary>Whether a Building stands on a car-park centre's Lot.</summary>
    public bool IsTradeCentre(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.TradeCentre;

    /// <summary>
    /// Whether a Building is a shop-house, on a shop-house parade or off a high-street block's south face.
    /// </summary>
    public bool IsShopHouse(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.ShopHouse;

    /// <summary>Whether a Building is a high-street block's department store, on its south face.</summary>
    public bool IsDepartmentStore(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.DepartmentStore;

    /// <summary>Whether a Building stands on a town supermarket's Lot, with either parking.</summary>
    public bool IsSupermarket(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.Supermarket;

    /// <summary>Whether a Building stands on a pad beside a car-park centre.</summary>
    public bool IsPadSite(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.PadSite;

    /// <summary>Whether a Building is a sales yard's shed.</summary>
    public bool IsSalesYard(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.SalesYard;

    /// <summary>Whether a Building is a precinct, of either height.</summary>
    public bool IsPrecinct(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.Precinct;

    /// <summary>Whether a Building is a market hall.</summary>
    public bool IsMarketHall(int buildingSlot) => ResolveForm(buildingSlot) == CommercialForm.MarketHall;

    /// <summary>Whether the Building is a commercial form that only Businesses occupy.</summary>
    public bool IsShopOnly(int buildingSlot) => SpecOf(ResolveForm(buildingSlot)).ShopOnly;

    /// <summary>The Lot's parcel, and the block ground it was carved from.</summary>
    public (Parcel Parcel, BlockGround Ground) ParcelGround(int lotSlot)
    {
        Frontage.BlockOf(
            _world.Roads.Streets, _world.Lots.East[lotSlot], _world.Lots.North[lotSlot],
            (StreetSide)_world.Lots.Side[lotSlot],
            out int column, out int row, out BlockFace face);

        Parcel parcel = new(face, (StreetSide)_world.Lots.Side[lotSlot], Tiles.Zero, _world.Lots.Parcel(lotSlot));

        return (parcel, _world.Roads.Streets.Block(column, row));
    }

    /// <summary>
    /// Computes declared tenancy occupancy for a commercial form; returns <see langword="false"/>
    /// for ordinary equal-unit buildings.
    /// </summary>
    internal bool TryCommercialOccupancy(int buildingSlot, out int occupants)
    {
        switch (ResolveForm(buildingSlot))
        {
            case CommercialForm.TradeCentre:
                occupants = CentreUnitCount(buildingSlot);
                return true;
            case CommercialForm.ShopHouse:
                occupants = 1 + ShopHouseHomes(buildingSlot);
                return true;
            case CommercialForm.Supermarket:
            case CommercialForm.PadSite:
            case CommercialForm.SalesYard:
                occupants = 1;
                return true;
            case CommercialForm.DepartmentStore:
                occupants = DepartmentStoreUnitCount(buildingSlot);
                return true;
            case CommercialForm.Precinct:
                occupants = PrecinctUnitCount(buildingSlot);
                return true;
            case CommercialForm.MarketHall:
                occupants = MarketHallUnitCount(buildingSlot);
                return true;
            default:
                occupants = 0;
                return false;
        }
    }

    /// <summary>
    /// Computes declared parking stalls for commercial forms whose parking belongs to the form;
    /// returns <see langword="false"/> when the building kind's <c>parked</c> rate governs instead.
    /// </summary>
    internal bool TryCommercialParking(int buildingSlot, out int spaces)
    {
        CommercialForm form = ResolveForm(buildingSlot);
        if (!SpecOf(form).OwnsParking)
        {
            spaces = 0;
            return false;
        }

        spaces = form switch
        {
            CommercialForm.TradeCentre => CentreStalls(buildingSlot),
            CommercialForm.Supermarket => SupermarketStalls(buildingSlot),
            CommercialForm.PadSite => PadStalls(buildingSlot),
            CommercialForm.SalesYard => SalesYardStalls(buildingSlot),
            CommercialForm.Precinct => PrecinctStalls(buildingSlot),
            CommercialForm.MarketHall => 0,
            _ => 0,
        };
        return true;
    }

    /// <summary>
    /// How many Households a shop-house's upper storeys hold: the floor above its ground-floor Unit
    /// over <c>[capacity] floor_tiles_per_occupant</c>.
    /// </summary>
    internal int ShopHouseHomes(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int ground = _world.Lots.FootprintWide[lotSlot].Raw * _world.Lots.FootprintDeep[lotSlot].Raw;

        return CapacityRuleset.Holds(_world.FloorTilesOf(buildingSlot) - ground, _world.Rules.Capacity.FloorTilesPerOccupant);
    }

    internal void RaiseUnits(int buildingSlot)
    {
        switch (ResolveForm(buildingSlot))
        {
            case CommercialForm.TradeCentre:
                RaiseCentreUnits(buildingSlot);
                break;
            case CommercialForm.ShopHouse:
                RaiseShopHouseUnit(buildingSlot);
                break;
            case CommercialForm.Supermarket:
                RaiseSingleUnit(buildingSlot, anchor: true, BlockFace.South);
                break;
            case CommercialForm.PadSite:
            case CommercialForm.SalesYard:
                RaiseSingleUnit(buildingSlot, anchor: false, FaceOf(_world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot])));
                break;
            case CommercialForm.DepartmentStore:
                RaiseDepartmentStoreUnits(buildingSlot);
                break;
            case CommercialForm.Precinct:
                RaisePrecinctUnits(buildingSlot);
                break;
            case CommercialForm.MarketHall:
                RaiseMarketHallUnits(buildingSlot);
                break;
            default:
                if (_world.TryDeclaredOccupancy(_world.Buildings.Kind[buildingSlot], buildingSlot, out int tenancies))
                {
                    ShapeEqualUnits(buildingSlot, tenancies);
                }
                break;
        }
    }

    /// <summary>
    /// Lets every vacant Unit of a Building to a new Business of its kind's trade.
    /// </summary>
    /// <remarks>
    /// Each Business names the Building as its origin, as the one that comes with a Building does.
    /// </remarks>
    /// <returns>How many Businesses were founded.</returns>
    public int FillUnits(int buildingSlot)
    {
        int founded = 0;

        while (OpenInVacantUnit(buildingSlot))
        {
            founded++;
        }

        return founded;
    }

    /// <summary>
    /// Opens one Business of the Building's trade in its first vacant Unit.
    /// </summary>
    /// <param name="buildingSlot">The Building's slot.</param>
    /// <param name="granted">
    /// Whether the treasury pays the trade's <c>opening_grant</c>, as <see cref="World.CreateBusiness"/>
    /// takes it. Otherwise the Business opens at zero balance.
    /// </param>
    /// <returns>
    /// Whether a Business opened. False when the kind has no trade, no Unit is vacant or the treasury
    /// cannot pay the grant.
    /// </returns>
    public bool OpenInVacantUnit(int buildingSlot, bool granted = false)
    {
        byte trade = _world.Rules.Kind(_world.Buildings.Kind[buildingSlot]).Business;

        if (trade == 0 || VacantUnit(buildingSlot) == Rows.NoSlot)
        {
            return false;
        }

        Handle<Building> building = _world.Buildings.Rows.At(buildingSlot);
        Handle<Business> came = _world.CreateBusiness(building, trade, granted);

        if (came.IsNone)
        {
            return false;
        }

        _world.Businesses.Origin[_world.Businesses.Rows.Resolve(came)] = building;
        _world.FitBusiness(came);

        return true;
    }

    internal void LetUnit(int buildingSlot, int businessSlot)
    {
        int unit = VacantUnit(buildingSlot);

        if (unit == Rows.NoSlot)
        {
            _world.Businesses.Unit[businessSlot] = default;
            return;
        }

        _world.Units.Let(unit, businessSlot);
        _world.Businesses.Unit[businessSlot] = _world.Units.Rows.At(unit);
        _world.Changes?.Building(buildingSlot);
    }

    internal void VacateUnit(int businessSlot)
    {
        if (_world.Units.Rows.TryResolve(_world.Businesses.Unit[businessSlot], out int unit))
        {
            _world.Units.Vacate(unit);
            _world.Changes?.Building(_world.Buildings.Rows.Resolve(_world.Units.Building[unit]));
        }

        _world.Businesses.Unit[businessSlot] = default;
    }

    internal void FreeUnits(int buildingSlot)
    {
        IndexList units = _world.BuildingUnits;
        int unit = units.PopFront(buildingSlot);

        while (unit != Rows.NoSlot)
        {
            int tenant = _world.Units.TenantSlot(unit);

            if (tenant != Rows.NoSlot)
            {
                _world.Businesses.Unit[tenant] = default;
            }

            _world.Units.Rows.Free(_world.Units.Rows.At(unit));
            unit = units.PopFront(buildingSlot);
        }
    }

    /// <summary>
    /// Brings every equal-Unit Building's Units to its current tenancy count after a Ruleset change.
    /// </summary>
    /// <remarks>A trade form's Units are fixed by its geometry and are left alone.</remarks>
    internal void ReshapeUnits()
    {
        for (int slot = 0; slot < _world.Buildings.Rows.SlotCount; slot++)
        {
            if (_world.Buildings.Rows.IsLive(slot)
                && !SpecOf(ResolveForm(slot)).FixedUnits
                && _world.TryDeclaredOccupancy(_world.Buildings.Kind[slot], slot, out int tenancies))
            {
                ShapeEqualUnits(slot, tenancies);
            }
        }
    }

    internal void RebuildUnits()
    {
        _world.Buildings.UnitHead.Span.Clear();
        _world.Buildings.UnitTail.Span.Clear();
        _world.Units.BuildingNext.Span.Clear();
        _world.Units.Tenant.Span.Clear();

        IndexList units = _world.BuildingUnits;

        for (int slot = 0; slot < _world.Units.Rows.SlotCount; slot++)
        {
            if (_world.Units.Rows.IsLive(slot)
                && _world.Buildings.Rows.TryResolve(_world.Units.Building[slot], out int buildingSlot))
            {
                units.Append(buildingSlot, slot);
            }
        }

        for (int slot = 0; slot < _world.Businesses.Rows.SlotCount; slot++)
        {
            if (_world.Businesses.Rows.IsLive(slot)
                && _world.Units.Rows.TryResolve(_world.Businesses.Unit[slot], out int unit))
            {
                _world.Units.Let(unit, slot);
            }
        }
    }

    private int VacantUnit(int buildingSlot)
    {
        foreach (int unit in _world.BuildingUnits.Walk(buildingSlot))
        {
            if (_world.Units.IsVacant(unit))
            {
                return unit;
            }
        }

        return Rows.NoSlot;
    }

    private BlockFace FaceOf(int lotSlot)
    {
        Frontage.BlockOf(
            _world.Roads.Streets, _world.Lots.East[lotSlot], _world.Lots.North[lotSlot],
            (StreetSide)_world.Lots.Side[lotSlot],
            out _, out _, out BlockFace face);

        return face;
    }

    private int MarketHallUnitCount(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);

        return MarketHall.Stalls(_world.Lots.FootprintWide[lotSlot].Raw, _world.Lots.FootprintDeep[lotSlot].Raw);
    }

    private int PrecinctUnitCount(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);

        return Precinct.Units(_world.Lots.FootprintWide[lotSlot].Raw, _world.Lots.FootprintDeep[lotSlot].Raw, _world.Lots.Storeys[lotSlot]);
    }

    /// <summary>How many stalls a precinct's deck holds, over every level.</summary>
    private int PrecinctStalls(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int level = TownSupermarket.Stalls(
            _world.Lots.ParcelBounds(lotSlot).Y, _world.Lots.ParcelDeep[lotSlot].Raw, _world.Lots.FootprintBounds(lotSlot).Y,
            _world.Lots.FootprintWide[lotSlot].Raw, _world.Lots.FootprintDeep[lotSlot].Raw,
            _world.Rules.Lots.StreetHalfWidthTiles, _world.Rules.Parking.Stalls).Stalls;

        return level * TownSupermarket.DeckLevels;
    }

    private int PadStalls(int buildingSlot) =>
        PadSite.Stalls(
            _world.Lots.FootprintWide[_world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot])].Raw,
            _world.Rules.Parking.Stalls).Stalls;

    private int SalesYardStalls(int buildingSlot)
    {
        (Parcel parcel, BlockGround ground) = ParcelGround(_world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]));

        return SalesYard.Stalls(parcel, ground, _world.Rules.Lots.StreetHalfWidthTiles, _world.Rules.Parking.Stalls).Stalls;
    }

    /// <summary>
    /// How many stalls a supermarket's car park holds, over every level of a deck. The kind's
    /// <c>parked</c> does not apply, because the car park is part of the form.
    /// </summary>
    private int SupermarketStalls(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int level = TownSupermarket.Stalls(
            _world.Lots.ParcelBounds(lotSlot).Y, _world.Lots.ParcelDeep[lotSlot].Raw, _world.Lots.FootprintBounds(lotSlot).Y,
            _world.Lots.FootprintWide[lotSlot].Raw, _world.Lots.FootprintDeep[lotSlot].Raw,
            _world.Rules.Lots.StreetHalfWidthTiles, _world.Rules.Parking.Stalls).Stalls;

        return level * TownSupermarket.Levels(_world.Lots.PatternOf(lotSlot));
    }

    private int DepartmentStoreUnitCount(int buildingSlot)
    {
        Span<DepartmentStore.Bay> bays = stackalloc DepartmentStore.Bay[DepartmentStore.MaxUnits];

        return DepartmentStore.Units(_world.Lots.FootprintWide[_world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot])].Raw, bays);
    }

    private int CentreUnitCount(int buildingSlot) =>
        CarParkCentre.UnitCount(_world.Lots.FootprintWide[_world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot])].Raw);

    /// <summary>
    /// How many stalls a car-park centre's surface car park holds. The kind's <c>parked</c> does not
    /// apply, because the car park is part of the form.
    /// </summary>
    private int CentreStalls(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);

        return CarParkCentre.Stalls(
            _world.Lots.ParcelBounds(lotSlot).Y, _world.Lots.FootprintBounds(lotSlot).Y, _world.Lots.FootprintWide[lotSlot].Raw,
            _world.Rules.Lots.StreetHalfWidthTiles, _world.Rules.Parking.Stalls).Stalls;
    }

    /// <summary>
    /// Lays a car-park centre's row of Units along its footprint, west to east, doors facing south.
    /// </summary>
    /// <remarks>
    /// The draw is keyed on the parcel's corner, so the same ground raises the same row.
    /// </remarks>
    private void RaiseCentreUnits(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int wide = _world.Lots.FootprintWide[lotSlot].Raw;
        Tiles deep = _world.Lots.FootprintDeep[lotSlot];
        byte storeys = _world.Lots.Storeys[lotSlot];

        ulong patch = ((ulong)(uint)_world.Lots.ParcelBounds(lotSlot).X << 32) | (uint)_world.Lots.ParcelBounds(lotSlot).Y;
        ulong draw = Randomness.Draw(_world.Key, patch, Ticks.Zero, PurposeTag.CentreUnits);

        int count = CarParkCentre.UnitCount(wide);
        Span<int> widths = count <= 64 ? stackalloc int[64] : new int[count];

        count = CarParkCentre.UnitWidths(wide, draw, widths);

        int anchor = CarParkCentre.AnchorIndex(count, draw);
        int east = 0;

        for (int i = 0; i < count; i++)
        {
            Handle<Unit> added = _world.Units.Create(
                _world.Buildings.Rows.At(buildingSlot), new Tiles(east), new Tiles(0), new Tiles(widths[i]), deep,
                0, storeys, (byte)BlockFace.South, anchor: i == anchor,
                floor: widths[i] * deep.Raw * storeys);

            _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
            east += widths[i];
        }
    }

    /// <summary>
    /// Lays a shop-house's one ground-floor Unit over its whole footprint, its door facing the Street
    /// the Lot fronts.
    /// </summary>
    private void RaiseShopHouseUnit(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        Tiles wide = _world.Lots.FootprintWide[lotSlot];
        Tiles deep = _world.Lots.FootprintDeep[lotSlot];
        Handle<Unit> added = _world.Units.Create(
            _world.Buildings.Rows.At(buildingSlot), Tiles.Zero, Tiles.Zero, wide, deep,
            0, 1, (byte)FaceOf(lotSlot), anchor: false, floor: wide.Raw * deep.Raw);

        _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
    }

    /// <summary>
    /// Lays a single Unit over a Building's footprint.
    /// </summary>
    private void RaiseSingleUnit(int buildingSlot, bool anchor, BlockFace side)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        Tiles wide = _world.Lots.FootprintWide[lotSlot];
        Tiles deep = _world.Lots.FootprintDeep[lotSlot];

        Handle<Unit> added = _world.Units.Create(
            _world.Buildings.Rows.At(buildingSlot), Tiles.Zero, Tiles.Zero, wide, deep,
            0, 1, (byte)side, anchor, floor: wide.Raw * deep.Raw);

        _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
    }

    /// <summary>
    /// Lays a department store's anchor Unit between its two corner Units, each over every storey,
    /// doors facing south onto the high street.
    /// </summary>
    private void RaiseDepartmentStoreUnits(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int wide = _world.Lots.FootprintWide[lotSlot].Raw;
        Tiles deep = _world.Lots.FootprintDeep[lotSlot];
        byte storeys = _world.Lots.Storeys[lotSlot];
        Span<DepartmentStore.Bay> bays = stackalloc DepartmentStore.Bay[DepartmentStore.MaxUnits];
        int count = DepartmentStore.Units(wide, bays);

        for (int i = 0; i < count; i++)
        {
            DepartmentStore.Bay bay = bays[i];
            Handle<Unit> added = _world.Units.Create(
                _world.Buildings.Rows.At(buildingSlot), new Tiles(bay.East), Tiles.Zero, new Tiles(bay.Wide), deep,
                0, storeys, (byte)BlockFace.South, anchor: bay.Anchor,
                floor: bay.Wide * deep.Raw * storeys);

            _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
        }
    }

    private void RaisePrecinctUnits(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int wide = _world.Lots.FootprintWide[lotSlot].Raw;
        int deep = _world.Lots.FootprintDeep[lotSlot].Raw;
        byte storeys = _world.Lots.Storeys[lotSlot];
        Span<Precinct.Row> rows = stackalloc Precinct.Row[Precinct.RowCount(wide)];
        int count = Precinct.Rows(wide, rows);
        int perRow = Precinct.UnitsPerRow(deep);

        for (byte storey = 0; storey < storeys; storey++)
        {
            for (int row = 0; row < count; row++)
            {
                for (int j = 0; j < perRow; j++)
                {
                    int north = j * Precinct.UnitTiles;
                    int along = j == perRow - 1 ? deep - north : Precinct.UnitTiles;
                    Handle<Unit> added = _world.Units.Create(
                        _world.Buildings.Rows.At(buildingSlot), new Tiles(rows[row].East), new Tiles(north),
                        new Tiles(rows[row].Wide), new Tiles(along), storey, 1, (byte)rows[row].Face,
                        anchor: false, floor: rows[row].Wide * along);

                    _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
                }
            }
        }
    }

    private void RaiseMarketHallUnits(int buildingSlot)
    {
        int lotSlot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[buildingSlot]);
        int wide = _world.Lots.FootprintWide[lotSlot].Raw;
        int pairs = MarketHall.Pairs(wide);
        int perColumn = MarketHall.StallsPerColumn(_world.Lots.FootprintDeep[lotSlot].Raw);

        for (int pair = 0; pair < pairs; pair++)
        {
            int west = MarketHall.PairEast(wide, pair);

            for (int column = 0; column < 2; column++)
            {
                BlockFace face = column == 0 ? BlockFace.West : BlockFace.East;

                for (int stall = 0; stall < perColumn; stall++)
                {
                    Handle<Unit> added = _world.Units.Create(
                        _world.Buildings.Rows.At(buildingSlot), new Tiles(west + column), new Tiles(1 + stall),
                        new Tiles(1), new Tiles(1), 0, 1, (byte)face, anchor: false, floor: 1);

                    _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
                }
            }
        }
    }

    /// <summary>
    /// Gives a Building exactly <paramref name="count"/> equal Units, each an equal share of its floor.
    /// </summary>
    /// <remarks>
    /// A surplus Unit is removed only while vacant, so the caller brings the tenant count within
    /// <paramref name="count"/> first. Every surviving Business keeps the Unit it holds.
    /// </remarks>
    private void ShapeEqualUnits(int buildingSlot, int count)
    {
        IndexList units = _world.BuildingUnits;
        int held = units.Length(buildingSlot);

        while (held > count)
        {
            int surplus = Rows.NoSlot;

            foreach (int unit in units.Walk(buildingSlot))
            {
                if (_world.Units.IsVacant(unit))
                {
                    surplus = unit;
                }
            }

            if (surplus == Rows.NoSlot)
            {
                break;
            }

            units.Remove(buildingSlot, surplus);
            _world.Units.Rows.Free(_world.Units.Rows.At(surplus));
            held--;
        }

        int lotSlot = _world.Lots.Rows.TryResolve(_world.Buildings.Lot[buildingSlot], out int resolved)
            ? resolved
            : Rows.NoSlot;
        Tiles wide = lotSlot >= 0 ? _world.Lots.FootprintWide[lotSlot] : new Tiles(1);
        Tiles deep = lotSlot >= 0 ? _world.Lots.FootprintDeep[lotSlot] : new Tiles(1);
        byte storeys = lotSlot >= 0 ? _world.Lots.Storeys[lotSlot] : (byte)1;

        for (; held < count; held++)
        {
            Handle<Unit> added = _world.Units.Create(
                _world.Buildings.Rows.At(buildingSlot), new Tiles(0), new Tiles(0), wide, deep,
                0, storeys, 0, anchor: false, floor: 0);

            _world.BuildingUnits.InsertOrdered(buildingSlot, _world.Units.Rows.Resolve(added));
        }

        units = _world.BuildingUnits;

        int share = count > 0
            ? IntegerMath.FloorDiv(_world.FloorTilesOf(buildingSlot), count)
            : 0;

        foreach (int unit in units.Walk(buildingSlot))
        {
            _world.Units.Floor[unit] = share;
        }
    }
}
