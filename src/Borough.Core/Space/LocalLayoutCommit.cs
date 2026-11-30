using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>The simulation's one-Building transition; all ordinary refusals precede retirement.</summary>
internal static class LocalLayoutCommit
{
    /// <param name="zoned">Whether a Zone Rule raises it, as <c>World.CreateBuilding</c> takes it.</param>
    internal static LocalLayoutCheck Apply(World world, LocalLayoutProposal proposal, WorldKey key,
        out Handle<Building> building, bool zoned = false, bool revalidated = false)
    {
        building = default;
        if (!revalidated)
        {
            LocalLayoutCheck check = LocalLayout.Revalidate(world, proposal);
            if (!check.Accepted) { return check; }
        }
        LocalLayoutCheck ownership = world.AssemblyOwner(proposal, out int owner);
        if (!ownership.Accepted) { return ownership; }
        if (!Prepare(world, proposal)) { return new(LocalLayoutRefusal.Storage); }

        LocalLot door = proposal.Sources[0];
        int buyer = Rows.NoSlot;
        if (zoned && world.Rules.Lots.LandSales)
        {
            HousingConstruction.ProposalCost(world, proposal, out Money land, out Money charge);
            buyer = world.ConstructionBuyer(world.Lots.Rows.Resolve(door.Handle), owner, land, charge, world.Tick, draw: true);
            if (buyer == Rows.NoSlot) { return new(LocalLayoutRefusal.NoCapital); }
            world.PayConstruction(buyer, owner, land, charge, world.Tick);
        }

        // The merged Lot keeps the door's Address, so read its saved frontage before the sources go.
        // Every source fronts the same Segment -- LocalLayout refuses IncompatibleFrontage otherwise.
        int doorRow = world.Lots.Rows.Resolve(door.Handle);
        Handle<RoadSegment> fronts = world.Lots.FrontageSegment[doorRow];
        Tiles offset = world.Lots.FrontageOffset[doorRow];
        foreach (LocalLot source in proposal.Sources)
        {
            int srcRow = world.Lots.Rows.Resolve(source.Handle);
            int seg = world.Lots.FrontageOn(srcRow);
            if (seg != Rows.NoSlot) { world.Frontage.Remove(world.Lots, seg, srcRow); }
            world.LotsInCells.Remove(srcRow);
            world.Lots.Rows.Free(source.Handle);
        }
        // Zone is a transitional discovery summary. Geographic permissions remain unchanged.
        Handle<Lot> lot = world.Lots.Create(new Tiles(door.East), new Tiles(door.North), LotTable.Housing,
            (StreetSide)door.Side);
        int row = world.Lots.Rows.Resolve(lot);
        if (world.Rules.Lots.LandSales)
        {
            int landowner = buyer == Rows.NoSlot ? owner : buyer;
            world.Lots.Landowner[row] = landowner == Rows.NoSlot ? default : world.Households.Rows.At(landowner);
        }
        world.Lots.Front(row, fronts, offset);
        LandRectangle site = proposal.Site;
        LandRectangle footprint = proposal.Building.Footprint;
        world.Lots.ParcelEastQ16[row] = Fixed.FromInt(site.X);
        world.Lots.ParcelNorthQ16[row] = Fixed.FromInt(site.Y);
        world.Lots.ParcelWide[row] = new Tiles(site.Width);
        world.Lots.ParcelDeep[row] = new Tiles(site.Height);
        world.Lots.FootprintEastQ16[row] = Fixed.FromInt(footprint.X);
        world.Lots.FootprintNorthQ16[row] = Fixed.FromInt(footprint.Y);
        world.Lots.FootprintWide[row] = new Tiles(footprint.Width);
        world.Lots.FootprintDeep[row] = new Tiles(footprint.Height);
        world.Lots.Storeys[row] = proposal.Building.Storeys;
        world.Lots.PodiumStoreys[row] = world.Rules.Lots.PodiumOn(world.Key, new Tiles(site.X), new Tiles(site.Y));
        world.Lots.Pattern[row] = (byte)((int)proposal.Building.Form + 1);
        world.LotsInCells.Add(world.Lots, row);
        int frontedSegment = world.Lots.FrontageOn(row);
        if (frontedSegment != Rows.NoSlot) { world.Frontage.Add(world.Lots, frontedSegment, row); }
        world.RefreshPermissionSummaries(site);
        building = world.CreateBuilding(lot, proposal.Building.Kind, world.Tick, key, zoned);
        return default;
    }

    private static bool Prepare(World world, LocalLayoutProposal proposal)
    {
        byte kind = proposal.Building.Kind;
        bool business = world.Rules.Kind(kind).Business != 0 && proposal.Occupancy > 1;
        int bins = business && world.TryMoneyResource(out _) ? 1 : 0;
        int rules = 0;
        foreach (BinDeclaration bin in world.Rules.BinsOf(kind))
        {
            if (bin.Tenancy == BinTenancy.Premises
                || (business && bin.Tenancy == BinTenancy.Business && !world.Rules.IsConserved(bin.Resource))) { bins++; }
        }
        foreach (RuleId rule in world.Rules.RulesOf(kind))
        {
            BinTenancy tenancy = world.Rules.Rule(rule).Tenancy;
            if (tenancy == BinTenancy.Premises || (business && tenancy == BinTenancy.Business)) { rules++; }
        }
        int parking = world.Rules.Kind(kind).Parked
            && CapacityRuleset.Holds(proposal.FloorTiles, world.Rules.Capacity.FloorTilesPerParkingSpace) > 0 ? 1 : 0;
        LandRectangle f = proposal.Building.Footprint;
        int cells = 0;
        int x0 = CellGrid.ToCells(new Tiles(f.X)).Raw, x1 = CellGrid.ToCells(new Tiles(f.X + f.Width - 1)).Raw;
        int y0 = CellGrid.ToCells(new Tiles(f.Y)).Raw, y1 = CellGrid.ToCells(new Tiles(f.Y + f.Height - 1)).Raw;
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (world.Layers.Residency.Slot(new Cells(x), new Cells(y)) == CellSlotMap.NotResident) { cells++; }
            }
        }
        // Fit creates only these tables. Check every allocator before reserving any column capacity.
        if (!world.Lots.Rows.AllocationSlots(1, proposal.SourceCount, out int lots)
            || !world.Buildings.Rows.AllocationSlots(1, 0, out int buildings)
            || !world.Bins.Rows.AllocationSlots(bins, 0, out int binSlots)
            || !world.Businesses.Rows.AllocationSlots(business ? 1 : 0, 0, out int businesses)
            || !world.RuleInstances.Rows.AllocationSlots(rules, 0, out int instances)
            || !world.CarParks.Rows.AllocationSlots(parking, 0, out int parks)
            || !world.Layers.Cells.Rows.AllocationSlots(cells, 0, out int layerCells)) { return false; }
        world.Lots.Rows.PrepareCapacity(lots, int.MaxValue);
        world.Buildings.Rows.PrepareCapacity(buildings, int.MaxValue);
        world.Bins.Rows.PrepareCapacity(binSlots, int.MaxValue);
        world.Businesses.Rows.PrepareCapacity(businesses, int.MaxValue);
        world.RuleInstances.Rows.PrepareCapacity(instances, int.MaxValue);
        world.CarParks.Rows.PrepareCapacity(parks, int.MaxValue);
        world.Layers.Cells.Rows.PrepareCapacity(layerCells, int.MaxValue);
        return true;
    }
}
