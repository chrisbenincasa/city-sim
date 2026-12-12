using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Internal term adapter for local and global Bin terms, per-Day consumption remainders,
/// application bands, emissions, Need recovery, and rent-arrears settlement on balance credits.
/// </summary>
internal static class BinTerms
{
    /// <summary>The band one evaluation of this Rule may apply within.</summary>
    internal static (long Floor, long Ceiling) Band(
        World world, in RuleDefinition definition, int building)
    {
        if (!definition.Apply.IsDerived)
        {
            return (definition.Apply.Min, definition.Apply.Max);
        }

        long readout = Readouts.Read(world, building, definition.Apply.Derived);
        long count = IntegerMath.FloorDiv(readout * definition.Apply.Percent, 100);

        return (count, count);
    }

    /// <summary>Whether a term names the treasury's Bin for a conserved Resource.</summary>
    internal static bool IsTreasuryMoney(World world, BinRef reference) =>
        reference.Scope == Scope.Global && world.Rules.IsConserved(reference.Resource);

    internal static bool IsLabour(World world, int bin) =>
        world.Rules.Family(world.Bins.Resource[bin]) == ResourceFamily.Labour;

    /// <summary>
    /// The whole units an input term takes on this firing, which is its amount unless the amount is
    /// stated per Day.
    /// </summary>
    internal static long PerFiring(
        World world,
        RuleEvalScratch scratch,
        int bin,
        in Term term,
        RuleId rule,
        in RuleDefinition definition)
    {
        if (!term.PerDay)
        {
            return term.Amount;
        }

        if (!definition.Apply.Derived.IsNone || definition.Apply.Min != 1 || definition.Apply.Max != 1)
        {
            throw new InvalidOperationException(
                $"rule {rule.Raw} states a per-Day quantity for Resource {term.Bin.Resource.Raw} "
                + "under an apply count that is not fixed at one. A daily quantity is spent once per "
                + "firing, so a Rule free to apply twice would take twice the Day's amount. The "
                + "refusal belongs at load, with a file and a line; it is here because the loader has "
                + "no such check yet.");
        }

        int at = scratch.FindAccrued(bin);
        long scaled = (at >= 0 ? scratch.Accrued[at].Remainder : world.Bins.Progress[bin])
            + ((long)term.Amount * definition.Rate);
        int remainder = (int)(scaled % Ticks.PerDay);

        scratch.SetAccrued(at, bin, remainder);

        return IntegerMath.FloorDiv(scaled, Ticks.PerDay);
    }

    /// <summary>Resolves which Bin a term addresses.</summary>
    internal static int ResolveBin(World world, int instance, in BinRef reference, RuleId rule)
    {
        switch (reference.Scope)
        {
            case Scope.Local:
                int slot = world.FindLocalBin(instance, reference.Resource);

                if (slot == Rows.NoSlot)
                {
                    throw new InvalidOperationException(
                        $"rule {rule.Raw} names local Resource {reference.Resource.Raw}, and the "
                        + "subject running it holds no Bin for it. The kind's Bin set and the Rules "
                        + "attached to it are stated in one file and could be checked against each "
                        + "other at load; no refusal does so yet.");
                }

                return slot;

            case Scope.Pool:
                int row = MarketTrade.MarketRow(world, instance, reference.Resource);

                return row != Rows.NoSlot
                    && world.Bins.Rows.TryResolve(world.DistrictPools.Bin[row], out int pool)
                        ? pool
                        : Rows.NoSlot;

            case Scope.Global:
                int treasury = world.FindTreasuryBin(reference.Resource);

                if (treasury == Rows.NoSlot)
                {
                    throw new InvalidOperationException(
                        $"rule {rule.Raw} names global Resource {reference.Resource.Raw}, and the "
                        + "treasury holds no Bin for it. World.FitTreasury gives the treasury one Bin "
                        + "per CONSERVED Resource, so this is a money term naming a Resource whose "
                        + "[[resource]] family is not money -- which 02 §4.3 does not describe: "
                        + "global is the far end of an explicit transfer, local money out and global "
                        + "money in. A city-wide larder of Food is a different mechanism and nothing "
                        + "has designed it.");
                }

                return treasury;

            case Scope.Map:
            default:
                throw new InvalidOperationException(
                    "a map term is a MapEmission and never a Bin term. Reaching here means the loader "
                    + "put one in the wrong array.");
        }
    }

    /// <summary>The Bin one of a Rule's terms names, by position across its inputs and then its outputs.</summary>
    internal static int BinAt(
        World world,
        int instance,
        RuleId rule,
        ReadOnlySpan<Term> inputs,
        ReadOnlySpan<Term> outputs,
        int position)
    {
        BinRef addressed = position < inputs.Length
            ? inputs[position].Bin
            : outputs[position - inputs.Length].Bin;

        if (world.Rules.IsDeliveredUtility(addressed.Resource))
        {
            return Rows.NoSlot;
        }

        return addressed.Scope == Scope.Local
            && world.Rules.Family(addressed.Resource) == ResourceFamily.Service
                ? Rows.NoSlot
                : ResolveBin(world, instance, addressed, rule);
    }

    /// <summary>What this Rule needs from one named Bin, in one direction, under the Ruleset in force.</summary>
    internal static long Requirement(World world, int instance, int binSlot, Blocking blocking)
    {
        RuleId rule = world.RuleInstances.Rule[instance];
        RuleDefinition definition = world.Rules.Rule(rule);
        int building = world.Buildings.Rows.Resolve(world.RuleInstances.Building[instance]);

        (long floor, _) = Band(world, definition, building);

        if (floor <= 0)
        {
            return 0;
        }

        long net = 0;

        foreach (Term term in world.Rules.Inputs(rule))
        {
            if (term.Bin.Scope == Scope.Pool)
            {
                net += MarketTrade.PoolDraw(world, instance, term, rule, binSlot);
                continue;
            }

            if (ResolveBin(world, instance, term.Bin, rule) == binSlot)
            {
                net -= term.Amount;
            }
        }

        foreach (Term term in world.Rules.Outputs(rule))
        {
            if (world.Rules.Family(term.Bin.Resource) == ResourceFamily.Service
                || world.Rules.IsDeliveredUtility(term.Bin.Resource))
            {
                continue;
            }

            if (ResolveBin(world, instance, term.Bin, rule) == binSlot)
            {
                net += term.Amount;
            }
        }

        if (blocking == Blocking.Supply)
        {
            return net < 0 ? floor * -net : 0;
        }

        return net > 0 ? floor * net : 0;
    }

    internal static void ApplyDeltas(
        World world,
        int instance,
        ReadOnlySpan<TouchedBin> touched,
        Ticks tick)
    {
        for (int i = 0; i < touched.Length; i++)
        {
            ref readonly TouchedBin entry = ref touched[i];
            Handle<Bin> bin = world.Bins.Rows.At(entry.Bin);
            long delta = entry.Delta;

            if (delta < 0)
            {
                world.Withdraw(bin, -delta, tick);

                if (entry.Treasury)
                {
                    world.Settlement.Record(MoneyChannel.RuleFromTreasury, -delta, tick);
                }

                MoveNeed(world, instance, entry.Bin, met: true);
            }
            else if (delta > 0)
            {
                world.Deposit(bin, delta, tick);

                if (entry.Treasury)
                {
                    world.Settlement.Record(MoneyChannel.RuleToTreasury, delta, tick);
                }
            }
        }
    }

    internal static void ApplyAccrued(World world, ReadOnlySpan<AccruedProgress> accrued)
    {
        for (int i = 0; i < accrued.Length; i++)
        {
            int bin = accrued[i].Bin;
            world.Bins.Progress[bin] = accrued[i].Remainder;
            world.StampBinMoved(bin);
        }
    }

    /// <summary>
    /// Settles the running tenant's rent arrears where this Rule's own output credited its money
    /// balance (<c>plans/money-circulation.md</c> L16).
    /// </summary>
    internal static void SettleRent(
        World world, int instance, ReadOnlySpan<TouchedBin> touched, Ticks tick)
    {
        if (!world.Rules.Rent.Collects || !world.TryMoneyResource(out ResourceId money))
        {
            return;
        }

        int household = world.Households.Rows.TryResolve(
            world.RuleInstances.Household[instance], out int housed) ? housed : Rows.NoSlot;

        int business = world.Businesses.Rows.TryResolve(
            world.RuleInstances.Business[instance], out int premised) ? premised : Rows.NoSlot;

        if (household == Rows.NoSlot && business == Rows.NoSlot)
        {
            return;
        }

        for (int i = 0; i < touched.Length; i++)
        {
            int bin = touched[i].Bin;

            if (touched[i].Delta <= 0 || world.Bins.Resource[bin] != money)
            {
                continue;
            }

            if (household != Rows.NoSlot && Purse(world, world.Households.Balance[household]) == bin)
            {
                world.Arrears.SettleHousehold(household, tick);
            }
            else if (business != Rows.NoSlot && Purse(world, world.Businesses.Balance[business]) == bin)
            {
                world.Arrears.SettleBusiness(business, tick);
            }
        }
    }

    internal static void MoveNeed(World world, int instance, int bin, bool met)
    {
        NeedRuleset needs = world.Rules.Needs;

        if (!needs.Runs)
        {
            return;
        }

        Handle<Household> household = world.RuleInstances.Household[instance];

        if (household.IsNone)
        {
            return;
        }

        Need need = world.Rules.NeedOf(world.Bins.Resource[bin]);

        if (need == Need.None)
        {
            return;
        }

        int slot = world.Households.Rows.Resolve(household);
        Column<int>? column = world.Households.NeedColumn(need);

        if (column is null)
        {
            return;
        }

        int moved = met
            ? column[slot] + needs.RecoverOf(need)
            : column[slot] - needs.DegradeOf(need);

        WriteNeed(column, slot, moved, needs.Floor);
    }

    internal static void WriteNeed(Column<int> column, int slot, int value, int floor)
    {
        if (value > 0)
        {
            value = 0;
        }
        else if (value < floor)
        {
            value = floor;
        }

        column[slot] = value;
    }

    internal static void Emit(
        World world, int building, in MapEmission emission, long applications, Ticks tick)
    {
        Handle<Lot> lot = world.Buildings.Lot[building];
        int lotSlot = world.Lots.Rows.Resolve(lot);

        Cells east = CellGrid.ToCells(world.Lots.East[lotSlot]);
        Cells north = CellGrid.ToCells(world.Lots.North[lotSlot]);

        if (!MapEmission.IsEmittable(emission.Layer))
        {
            throw new NotSupportedException(
                $"layer {(int)emission.Layer} is not an emittable Map Layer. Only pollution accumulates "
                + "from a source; land value is chased towards a target and Sealing is a property of a "
                + "footprint, so neither is a quantity a Rule adds per application.");
        }

        long emitted = emission.Amount * applications;

        if (emitted > int.MaxValue)
        {
            throw new InvalidOperationException(
                $"a Rule emitted {emitted} into a Map Layer, which is more than a Cell can hold. An "
                + "emission is per application and an application count is derived from a Readout, so "
                + "this is a Readout returning a stock where the Layer expects a count.");
        }

        world.Layers.EmitPollution(east, north, (int)emitted);
        world.Buildings.Emit(building, BusinessAccounts.DayOf(tick), emitted);
    }

    private static int Purse(World world, Handle<Bin> balance) =>
        world.Bins.Rows.TryResolve(balance, out int slot) ? slot : Rows.NoSlot;
}
