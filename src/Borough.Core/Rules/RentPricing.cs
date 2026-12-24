using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Space;

namespace Borough.Core.Rules;

/// <summary>
/// Rent pricing queries for tenancies, Households, and Businesses (<c>plans/money-circulation.md</c> L7).
/// </summary>
public static class RentPricing
{
    /// <summary>
    /// What a tenancy of <paramref name="floorTiles"/> Tiles in a Building of
    /// <paramref name="kind"/> on <paramref name="lotSlot"/> pays a Day: the kind's
    /// <c>rent_per_floor_tile</c> times that floor, times one plus the land value at the Lot.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The one place rent is priced</b> (<c>plans/money-circulation.md</c> L7). Placement, the
    /// choice model and housing-need matching all come through here, so a dwelling's rent is the same
    /// number whoever asks.
    /// </para>
    /// <para>
    /// <b>Land value adjusts the rate rather than being it</b>, which is
    /// <see cref="World.DemolitionPrice"/>'s arithmetic and its reasoning. Amenity is not built, so inland
    /// ground sits at or just below zero and land value can only discount rent today. Land value of
    /// minus one or below prices the tenancy at zero.
    /// </para>
    /// <para>
    /// <b>It is a price and not a charge.</b> Placement and the choice model read it to compare
    /// dwellings; what a standing tenant actually pays each Day is <see cref="ResidentRent"/> and
    /// <see cref="BusinessRent"/> through <see cref="RentEngine"/>, which charge it only where the Ruleset
    /// states <c>[rent]</c>.
    /// </para>
    /// </remarks>
    public static Money TenancyRent(World world, byte kind, int lotSlot, int floorTiles)
    {
        ArgumentNullException.ThrowIfNull(world);

        // A derelict Building keeps its tenants after a reload that dropped its kind, and
        // reconsideration still prices what they live in. An undeclared kind has no rate.
        if (!world.Rules.Declares(kind))
        {
            return Money.Zero;
        }

        long rate = world.Rules.Kind(kind).RentPerFloorTile.Raw;

        if (rate <= 0 || floorTiles <= 0 || lotSlot < 0 || !world.Lots.Rows.IsLive(lotSlot))
        {
            return Money.Zero;
        }

        long factor = (long)Fixed.One
            + world.Layers.LandValue(
                CellGrid.ToCells(world.Lots.East[lotSlot]), CellGrid.ToCells(world.Lots.North[lotSlot]));

        return factor <= 0
            ? Money.Zero
            : new Money(IntegerMath.MulDivFloor(factor * floorTiles, rate, Fixed.One));
    }

    /// <summary>
    /// <inheritdoc cref="TenancyRent(World, byte, int, int)" path="/summary"/>
    /// </summary>
    /// <remarks>
    /// Zero where the Building's Lot is gone, as <see cref="World.FloorTilesOf"/> is — a Building with no
    /// ground under it stands on no land value either.
    /// </remarks>
    public static Money TenancyRent(World world, int buildingSlot, int floorTiles)
    {
        ArgumentNullException.ThrowIfNull(world);

        return buildingSlot >= 0
            && world.Buildings.Rows.IsLive(buildingSlot)
            && world.Lots.Rows.TryResolve(world.Buildings.Lot[buildingSlot], out int lotSlot)
                ? TenancyRent(world, world.Buildings.Kind[buildingSlot], lotSlot, floorTiles)
                : Money.Zero;
    }

    /// <summary>
    /// A Household tenancy's floor in <paramref name="buildingSlot"/>, in Tiles: the Building's floor
    /// over the tenancy count its kind declares.
    /// </summary>
    /// <remarks>
    /// <b>The declared count rather than the tenants standing there now</b>, so a neighbour moving out
    /// does not reprice the floor a family lives on — and so a Household and a Business holding the
    /// same floor in the same Building pay the same, which is what
    /// <c>UnitLayout.ShapeEqualUnits</c> gives a Unit from the same division.
    /// </remarks>
    public static int HouseholdFloorOf(World world, int buildingSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        return buildingSlot >= 0
            && world.Buildings.Rows.IsLive(buildingSlot)
            && world.TryDeclaredOccupancy(world.Buildings.Kind[buildingSlot], buildingSlot, out int tenancies)
            && tenancies > 0
                ? IntegerMath.FloorDiv(world.FloorTilesOf(buildingSlot), tenancies)
                : 0;
    }

    /// <summary>
    /// A Household tenancy's floor, in Tiles, in the dwelling a Zone Rule would raise on
    /// <paramref name="lotSlot"/> — the Lot's floor over the tenancies that floor divides into.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Somebody weighing vacant land has no Building to measure</b>, so this measures the ground.
    /// It takes the ordinary equal division and not a trade form's geometry, which is what
    /// <c>HousingKindFor</c> admits anyway.
    /// </para>
    /// <para>
    /// ⚠ <b>An estimate, not the price the dwelling will charge.</b> It divides the Lot's carve
    /// geometry, which is the footprint and storeys the subdivider sealed. A <c>[[housing_form]]</c>
    /// raised here can measure differently, and then the standing Building's floor is what
    /// <see cref="HouseholdFloorOf"/> reads.
    /// </para>
    /// </remarks>
    public static int HouseholdFloorOnLot(World world, int lotSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (lotSlot < 0 || !world.Lots.Rows.IsLive(lotSlot))
        {
            return 0;
        }

        int floor = world.Lots.FloorTiles(lotSlot);
        int tenancies = CapacityRuleset.Holds(floor, world.Rules.Capacity.FloorTilesPerOccupant);

        return tenancies > 0 ? IntegerMath.FloorDiv(floor, tenancies) : 0;
    }

    /// <summary>What a Household tenancy in <paramref name="buildingSlot"/> pays a Day.</summary>
    /// <remarks>
    /// <b>The same figure for a resident and for somebody only considering the dwelling</b>, because
    /// the share divides by the declared count and not by who is in it. What placement compares is
    /// therefore what the tenancy costs after the move.
    /// </remarks>
    public static Money HouseholdRent(World world, int buildingSlot) =>
        TenancyRent(world, buildingSlot, HouseholdFloorOf(world, buildingSlot));

    /// <summary>
    /// What the Household in <paramref name="householdSlot"/> is charged a Day for its home, which is
    /// zero where it holds the ground under it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A resident Landowner pays none</b> (<c>plans/money-circulation.md</c> L7). Rent is a
    /// payment from a tenant to the Lot's Landowner, and a Household paying itself would move money
    /// out of one Bin and back into the same one — an entry that reads as a market in land while
    /// being nothing of the kind.
    /// </para>
    /// <para>
    /// ⚠ <b>The exemption is per tenancy and not per Building.</b> A Landowner living in one tenancy
    /// of its own block pays nothing for that one and collects from every other Household in it, so
    /// <see cref="HouseholdRent"/> stays the <em>price</em> of a tenancy there and this is what one
    /// named resident is charged.
    /// </para>
    /// </remarks>
    public static Money ResidentRent(World world, int householdSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (householdSlot < 0
            || !world.Households.Rows.IsLive(householdSlot)
            || !world.Buildings.Rows.TryResolve(world.Households.Dwelling[householdSlot], out int buildingSlot)
            || !world.Lots.Rows.TryResolve(world.Buildings.Lot[buildingSlot], out int lotSlot))
        {
            return Money.Zero;
        }

        return world.Lots.LandownerOn(lotSlot) == householdSlot
            ? Money.Zero
            : HouseholdRent(world, buildingSlot);
    }

    /// <summary>What the Business in <paramref name="businessSlot"/> pays a Day for its Unit.</summary>
    public static Money BusinessRent(World world, int businessSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        return businessSlot >= 0
            && world.Businesses.Rows.IsLive(businessSlot)
            && world.Buildings.Rows.TryResolve(world.Businesses.Building[businessSlot], out int buildingSlot)
                ? TenancyRent(world, buildingSlot, world.UnitLayout.UnitFloorOf(businessSlot))
                : Money.Zero;
    }
}
