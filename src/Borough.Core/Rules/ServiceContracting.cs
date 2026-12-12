using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Internal term adapter for Professional Service contracting, office reach search, daily allowance
/// accounting, and office service output (<c>adr/0179</c>).
/// </summary>
internal static class ServiceContracting
{
    private const long Unbounded = long.MaxValue;

    /// <summary>
    /// Resolves one <c>pool</c> input for a Professional Service into a payment to the firm's
    /// provider, or names the market row the firm waits on when no provider will supply it.
    /// </summary>
    internal static int Retain(
        World world,
        WorldKey key,
        RuleEvalScratch scratch,
        int instance,
        RuleId rule,
        in Term term,
        long floor)
    {
        scratch.RetainCeiling = Unbounded;

        int market = BinTerms.ResolveBin(world, instance, term.Bin, rule);

        if (market == Rows.NoSlot)
        {
            return MarketTrade.Marketless;
        }

        Handle<Business> trader = world.RuleInstances.Business[instance];

        if (trader.IsNone)
        {
            throw new InvalidOperationException(
                $"rule {rule.Raw} buys a service and no Business runs it. "
                + "RulesetLoader.RefuseServiceBoughtWithoutAFirm refuses this at load.");
        }

        int business = world.Businesses.Rows.Resolve(trader);
        ResourceId service = term.Bin.Resource;
        long batch = floor * term.Amount;

        int contract = world.FindContract(business, service);
        int office = Rows.NoSlot;
        int hinterland = -1;

        if (contract != Rows.NoSlot)
        {
            if (world.Businesses.Rows.TryResolve(
                world.ServiceContracts.Provider[contract], out int kept))
            {
                if (world.UnitsLeft(world.FindAllowance(kept, service)) >= batch
                    && InReach(world, scratch, business, kept, service, out _))
                {
                    office = kept;
                }
            }
            else
            {
                hinterland = world.ServiceContracts.Hinterland[contract];
            }
        }

        bool searched = false;

        if (office == Rows.NoSlot)
        {
            searched = true;
            office = Office(world, key, scratch, instance, business, service, batch);
        }

        if (office == Rows.NoSlot
            && !world.Supplies(hinterland, service)
            && !world.TryImportFrom(service, out hinterland, out _))
        {
            return market;
        }

        if (!world.TryMoneyResource(out ResourceId money))
        {
            throw new InvalidOperationException(
                "a pool term reached the RuleEngine without a money Resource. RulesetLoader refuses "
                + "pool terms when the Ruleset declares no Resource whose family is money.");
        }

        int purse = world.FindLocalBin(instance, money);

        if (purse == Rows.NoSlot)
        {
            throw new InvalidOperationException(
                $"rule {rule.Raw} buys a service and its Business holds no balance to pay from.");
        }

        scratch.AddWatchedService(business, service, searched);

        long payment;

        if (office == Rows.NoSlot)
        {
            payment = term.Amount * world.Rules.ImportPrice(hinterland, service).Raw;
            scratch.Touch(purse, -payment);
        }
        else
        {
            int row = MarketTrade.MarketRow(world, instance, service);
            int allowance = world.FindAllowance(office, service);

            payment = term.Amount * world.DistrictPools.Price[row].Raw;

            scratch.Touch(purse, -payment);
            scratch.Touch(world.Bins.Rows.Resolve(world.Businesses.Balance[office]), payment);

            scratch.RetainCeiling = IntegerMath.FloorDiv(world.UnitsLeft(allowance), term.Amount);

            scratch.AddBought(row, term.Amount);
            scratch.AddSold(allowance, term.Amount);
        }

        scratch.AddTrade(
            office,
            Rows.NoSlot,
            Rows.NoSlot,
            term.Amount,
            payment,
            office == Rows.NoSlot ? Rows.NoSlot : business);

        if (Rebound(world, contract, office, hinterland))
        {
            scratch.AddRetained(business, service, office, hinterland);
        }

        return Rows.NoSlot;
    }

    internal static void RecordMade(
        World world, RuleEvalScratch scratch, int instance, RuleId rule, in Term term)
    {
        Handle<Business> maker = world.RuleInstances.Business[instance];

        if (maker.IsNone)
        {
            throw new InvalidOperationException(
                $"rule {rule.Raw} makes a service and no Business runs it. "
                + "RulesetLoader.RefuseServiceMadeWithoutAStaffedFirm refuses this at load.");
        }

        scratch.AddMade(world.Businesses.Rows.Resolve(maker), term.Bin.Resource, term.Amount);
    }

    /// <summary>Whether the provider just chosen is not the one the contract already names.</summary>
    private static bool Rebound(World world, int contract, int office, int hinterland)
    {
        if (contract == Rows.NoSlot)
        {
            return true;
        }

        return world.Businesses.Rows.TryResolve(
            world.ServiceContracts.Provider[contract], out int named)
            ? named != office
            : office != Rows.NoSlot || world.ServiceContracts.Hinterland[contract] != hinterland;
    }

    /// <summary>
    /// The city office a firm takes as its provider, or <see cref="Rows.NoSlot"/> when none in reach
    /// can serve a whole batch today. Walks <see cref="ServiceAllowanceIndex"/> in ascending slot
    /// order so tie-break draws match a full table scan identically.
    /// </summary>
    private static int Office(
        World world,
        WorldKey key,
        RuleEvalScratch scratch,
        int instance,
        int buyer,
        ResourceId service,
        long batch)
    {
        if (batch <= 0)
        {
            return Rows.NoSlot;
        }

        TravelTime best = TravelTime.Impassable;
        int tied = 0;
        scratch.ReachCandidateCount = 0;

        for (int row = world.ServiceAllowanceIndex.FirstForService(world, service);
            row != Rows.NoSlot;
            row = world.ServiceAllowanceIndex.NextForService(row))
        {
            if (!Candidate(world, scratch, row, buyer, service, batch, out TravelTime cost))
            {
                continue;
            }

            scratch.AddReachCandidate(row, cost);

            if (tied == 0 || cost < best)
            {
                best = cost;
                tied = 1;
            }
            else if (cost == best)
            {
                tied++;
            }
        }

        if (tied == 0)
        {
            return Rows.NoSlot;
        }

        ulong entity = Randomness.Mix(
            world.RuleInstances.Rows.IdAt(instance) ^ ((ulong)(uint)service.Raw << 32));

        ulong draw = Randomness.Draw(key, entity, world.Tick, PurposeTag.ProviderChoice);
        int take = (int)(draw % (ulong)tied);

        for (int i = 0; i < scratch.ReachCandidateCount; i++)
        {
            if (scratch.ReachCandidates[i].Cost == best && take-- == 0)
            {
                int row = scratch.ReachCandidates[i].Row;
                return world.Businesses.Rows.Resolve(world.ServiceAllowances.Provider[row]);
            }
        }

        return Rows.NoSlot;
    }

    private static bool Candidate(
        World world,
        RuleEvalScratch scratch,
        int row,
        int buyer,
        ResourceId service,
        long batch,
        out TravelTime cost)
    {
        cost = TravelTime.Impassable;

        return world.ServiceAllowances.Rows.IsLive(row)
            && world.ServiceAllowances.Service[row] == service
            && world.UnitsLeft(row) >= batch
            && world.Businesses.Rows.TryResolve(
                world.ServiceAllowances.Provider[row], out int provider)
            && provider != buyer
            && InReach(world, scratch, buyer, provider, service, out cost);
    }

    private static bool InReach(
        World world,
        RuleEvalScratch scratch,
        int buyer,
        int provider,
        ResourceId service,
        out TravelTime cost)
    {
        ServiceReach reach = world.Rules.ReachOf(service);

        if (reach.IsUnlimited)
        {
            cost = TravelTime.Zero;
            return true;
        }

        cost = TravelTime.Impassable;

        if (!world.Buildings.Rows.TryResolve(world.Businesses.Building[buyer], out int from)
            || !world.Buildings.Rows.TryResolve(world.Businesses.Building[provider], out int to))
        {
            return false;
        }

        TravelTime budget = TravelTime.FromMinutes(reach.Minutes);

        if (!InBox(world, from, to, budget))
        {
            return false;
        }

        cost = WalkRouting.Cost(
            world.Roads,
            TravelMode.Foot,
            world.AccessPoint(from, TravelMode.Foot),
            world.AccessPoint(to, TravelMode.Foot),
            world.Rules.Trips.CrossingCost,
            scratch.ReachWalk,
            maxCost: budget);

        return !cost.IsImpassable && cost <= budget;
    }

    private static bool InBox(World world, int from, int to, TravelTime budget)
    {
        if (!world.Lots.Rows.TryResolve(world.Buildings.Lot[from], out int here)
            || !world.Lots.Rows.TryResolve(world.Buildings.Lot[to], out int there))
        {
            return false;
        }

        CellRect box = CellRect.At(
                CellGrid.ToCellsClamped(world.Lots.East[here]),
                CellGrid.ToCellsClamped(world.Lots.North[here]))
            .Dilate(EmploymentEngine.Radius(budget, world.Rules.Roads.WalkSpeed))
            .Clamp();

        return box.Contains(
            CellGrid.ToCellsClamped(world.Lots.East[there]),
            CellGrid.ToCellsClamped(world.Lots.North[there]));
    }
}
