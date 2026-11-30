using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Internal term adapter for delivered Utilities: network demand/supply recording, brownout
/// delivery ratio, and firing-time utility tariff billing.
/// </summary>
internal static class UtilityDelivery
{
    /// <summary>Records a delivered Utility this firing draws, and lowers the fraction the Rule will run at.</summary>
    internal static void Draw(World world, RuleEvalScratch scratch, int instance, in Term term)
    {
        int network = world.UtilityFlowOf(instance, term.Bin.Resource);

        if (network == Rows.NoSlot)
        {
            scratch.Delivered = Ratio.Zero;
            return;
        }

        scratch.AddDrawn(network, term.Bin.Resource, term.Amount);

        Ratio fraction = world.UtilityFlows.Delivered[network];

        if (fraction < scratch.Delivered)
        {
            scratch.Delivered = fraction;
        }
    }

    /// <summary>Records a delivered Utility this firing feeds into its District's network.</summary>
    internal static void Feed(World world, RuleEvalScratch scratch, int instance, in Term term)
    {
        int network = world.UtilityFlowOf(instance, term.Bin.Resource);

        if (network == Rows.NoSlot)
        {
            return;
        }

        scratch.AddFed(network, term.Amount);
    }

    internal static void ApplyDrawn(
        World world,
        int instance,
        ReadOnlySpan<DrawnUtilityRecord> drawn,
        long drawnFull,
        long applications,
        Ticks tick,
        ref long tickTariff)
    {
        for (int i = 0; i < drawn.Length; i++)
        {
            world.UtilityFlows.Demand(drawn[i].Network, drawn[i].Amount, drawnFull);
            BillUtility(world, instance, drawn[i].Utility, drawn[i].Amount, applications, tick, ref tickTariff);
        }
    }

    internal static void ApplyFed(
        World world, ReadOnlySpan<FedUtilityRecord> fed, long applications)
    {
        for (int i = 0; i < fed.Length; i++)
        {
            world.UtilityFlows.Produce(fed[i].Network, fed[i].Amount, applications);
        }
    }

    private static void BillUtility(
        World world,
        int instance,
        ResourceId utility,
        long amount,
        long applications,
        Ticks tick,
        ref long tickTariff)
    {
        int tariff = world.Rules.TariffOf(utility);
        if (tariff < 0 || applications == 0) { return; }

        PolicyDefinition policy = world.Rules.Policies[tariff];
        long price = long.Max(0, world.Policies.AmountOf(tariff, policy));
        long units = (long)Int128.Min(long.MaxValue, (Int128)amount * applications);
        long bill = (long)Int128.Min(long.MaxValue, (Int128)units * price);
        int business = world.Businesses.Rows.TryResolve(world.RuleInstances.Business[instance], out int firm)
            ? firm : Rows.NoSlot;
        Handle<Bin> purse = world.Households.Rows.TryResolve(world.RuleInstances.Household[instance], out int household)
            ? world.Households.Balance[household]
            : world.Businesses.Balance[business];
        int payer = world.Bins.Rows.Resolve(purse);
        long paid = long.Min(bill, world.Bins.LevelAt(payer));
        if (paid > 0)
        {
            world.Withdraw(purse, paid, tick);
            int treasury = world.FindTreasuryBin(policy.Resource);
            world.Deposit(world.Bins.Rows.At(treasury), paid, tick);
            BusinessAccounts.Consume(world, business, paid, tick);
            tickTariff = checked(tickTariff + paid);
        }

        int building = world.Buildings.Rows.Resolve(world.RuleInstances.Building[instance]);
        world.UtilityBills.Record(world.Buildings, building, world.Rules.ResourceKey(utility),
            BusinessAccounts.DayOf(tick), paid, bill - paid);
    }
}
