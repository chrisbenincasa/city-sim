using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Internal term adapter for District Pool Good purchases, seller selection, market consumption
/// accounting, and trader revenue/cost posting.
/// </summary>
internal static class MarketTrade
{
    /// <summary>Returned by <see cref="Buy"/> and <see cref="ServiceContracting.Retain"/> when premises stand in no District.</summary>
    internal const int Marketless = -2;

    /// <summary>
    /// Resolves one <c>pool</c> Good input into a seller, payment, and three Bin deltas, or names
    /// the market row nobody could supply from.
    /// </summary>
    internal static int Buy(
        World world,
        WorldKey key,
        RuleEvalScratch scratch,
        int instance,
        RuleId rule,
        in Term term,
        long floor)
    {
        int market = BinTerms.ResolveBin(world, instance, term.Bin, rule);

        if (market == Rows.NoSlot)
        {
            return Marketless;
        }

        int row = MarketRow(world, instance, term.Bin.Resource);
        Offer seller = Seller(world, key, instance, row, floor * term.Amount);

        if (seller.Bin == Rows.NoSlot && !world.TryImportPrice(term.Bin.Resource, out _))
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
                $"rule {rule.Raw} buys from a District Pool and the subject running it holds no "
                + "balance to pay from. A balance is a Bin belonging to a Household or a Business "
                + "(adr/0113, adr/0114) and a Building never holds money, so this is a PREMISES Rule "
                + "with a pool term -- the landlord shopping. Give the Rule a local term whose Bin is "
                + "owner = \"occupant\" or owner = \"business\" and RulesetLoader.ApplyTenancies will "
                + "derive the payer.");
        }

        long price;

        if (seller.Bin != Rows.NoSlot)
        {
            price = world.DistrictPools.Price[row].Raw;
        }
        else
        {
            world.TryImportPrice(term.Bin.Resource, out Money imported);
            price = imported.Raw;

            // A buyer that can meet the city price but not the import price waits on the market row,
            // because a restock lowers what it owes without depositing into its purse.
            long held = world.Bins.LevelAt(purse);

            if (world.Markets.SellerCount(world, row) > 0
                && held < floor * term.Amount * price
                && held >= floor * term.Amount * world.DistrictPools.Price[row].Raw)
            {
                return market;
            }
        }

        long payment = term.Amount * price;

        if (seller.Bin != Rows.NoSlot)
        {
            scratch.Touch(seller.Bin, -term.Amount, market);
            scratch.Touch(purse, -payment);
            scratch.Touch(world.Bins.Rows.Resolve(world.Businesses.Balance[seller.Business]), payment);
        }
        else
        {
            scratch.Touch(purse, -payment);
        }

        scratch.AddBought(row, term.Amount);
        scratch.AddTrade(
            seller.Business,
            seller.Bin,
            Landing(world, instance, rule, term.Bin.Resource),
            term.Amount,
            payment,
            Rows.NoSlot);

        return Rows.NoSlot;
    }

    /// <summary>The city seller that will fill a batch, or no seller when none holds one.</summary>
    internal static Offer Seller(World world, WorldKey key, int instance, int row, long batch)
    {
        var none = new Offer(Rows.NoSlot, Rows.NoSlot);
        int sellers = world.Markets.SellerCount(world, row);

        if (sellers == 0 || world.Markets.Largest(world, row) < batch)
        {
            return none;
        }

        ulong draw = Randomness.Draw(
            key, world.RuleInstances.Rows.IdAt(instance), world.Tick, PurposeTag.SellerChoice);

        int start = (int)(draw % (ulong)sellers);

        return world.Markets.FindSeller(world, row, start, batch);
    }

    /// <summary>The Bin a <c>pool</c> purchase's Good lands in on the buyer's side, or <see cref="Rows.NoSlot"/>.</summary>
    internal static int Landing(World world, int instance, RuleId rule, ResourceId resource)
    {
        foreach (Term term in world.Rules.Outputs(rule))
        {
            if (term.Bin.Scope == Scope.Local && term.Bin.Resource == resource)
            {
                return BinTerms.ResolveBin(world, instance, term.Bin, rule);
            }
        }

        return Rows.NoSlot;
    }

    /// <summary>The <c>DistrictPoolTable</c> row marketing a Resource where a Rule Instance stands.</summary>
    internal static int MarketRow(World world, int instance, ResourceId resource)
    {
        int building = world.Buildings.Rows.Resolve(world.RuleInstances.Building[instance]);

        if (!world.Lots.Rows.TryResolve(world.Buildings.Lot[building], out int lotSlot))
        {
            return Rows.NoSlot;
        }

        Handle<District> district = world.DistrictsInCells.Of(
            world.DistrictCells,
            CellGrid.ToCells(world.Lots.East[lotSlot]),
            CellGrid.ToCells(world.Lots.North[lotSlot]));

        return world.Districts.Rows.TryResolve(district, out int districtSlot)
            ? world.Markets.Row(world, districtSlot, resource)
            : Rows.NoSlot;
    }

    /// <summary>
    /// What one application of a <see cref="Scope.Pool"/> term draws from <paramref name="binSlot"/>,
    /// negative for a draw and zero when this Bin is not on either side of the purchase.
    /// </summary>
    internal static long PoolDraw(
        World world, int instance, in Term term, RuleId rule, int binSlot)
    {
        if (world.Rules.IsDeliveredUtility(term.Bin.Resource))
        {
            return 0;
        }

        if (BinTerms.ResolveBin(world, instance, term.Bin, rule) == binSlot)
        {
            return -term.Amount;
        }

        if (!world.Rules.IsConserved(world.Bins.Resource[binSlot]))
        {
            return 0;
        }

        if (!world.TryMoneyResource(out ResourceId money)
            || world.FindLocalBin(instance, money) != binSlot)
        {
            return 0;
        }

        int row = MarketRow(world, instance, term.Bin.Resource);

        if (row == Rows.NoSlot)
        {
            return 0;
        }

        if (world.Markets.Largest(world, row) < term.Amount
            && world.TryImportPrice(term.Bin.Resource, out Money imported))
        {
            return -(term.Amount * imported.Raw);
        }

        return -(term.Amount * world.DistrictPools.Price[row].Raw);
    }

    internal static void ApplyTrades(
        World world, ReadOnlySpan<TradeRecord> trades, long applications, Ticks tick)
    {
        for (int i = 0; i < trades.Length; i++)
        {
            ref readonly TradeRecord trade = ref trades[i];
            long sold = trade.Amount * applications;
            long paid = trade.Payment * applications;

            if (trade.Seller == Rows.NoSlot)
            {
                world.Settlement.LeaveOutside(paid, MoneyChannel.Import, tick);
            }
            else if (trade.Stock == Rows.NoSlot)
            {
                BusinessAccounts.Serve(world, trade.Seller, paid, tick);
            }
            else
            {
                BusinessAccounts.Deliver(
                    world,
                    trade.Seller,
                    trade.Stock,
                    sold,
                    world.Bins.LevelAt(trade.Stock),
                    paid,
                    tick);
            }

            BusinessAccounts.Stock(world, trade.Landing, paid);
            BusinessAccounts.Consume(world, trade.Buyer, paid, tick);
        }
    }

    internal static void SettleTradeRent(World world, ReadOnlySpan<TradeRecord> trades, Ticks tick)
    {
        for (int i = 0; i < trades.Length; i++)
        {
            if (trades[i].Seller != Rows.NoSlot)
            {
                world.Arrears.SettleBusiness(trades[i].Seller, tick);
            }
        }
    }

    internal static void ApplyBought(
        World world, ReadOnlySpan<MarketDraw> bought, long applications)
    {
        for (int i = 0; i < bought.Length; i++)
        {
            world.DistrictPools.Consumed[bought[i].Row] += bought[i].Amount * applications;
        }
    }
}
