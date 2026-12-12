using Borough.Core.Arithmetic;
using Borough.Core.Entities;
using Borough.Core.Quantities;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

/// <summary>
/// Internal term adapter for surplus Good exports to price-taking Hinterlands when a firm's output
/// Bin is full.
/// </summary>
internal static class ExportTrade
{
    /// <summary>
    /// Sells a firing's output to a Hinterland when the firm has no room to store it, and returns
    /// how many applications the Hinterland's budget covers.
    /// </summary>
    internal static long TryExport(
        World world,
        RuleEvalScratch scratch,
        int instance,
        RuleId rule,
        int bin,
        long perApplication,
        long floor)
    {
        ResourceId resource = world.Bins.Resource[bin];
        Handle<Business> firm = world.RuleInstances.Business[instance];

        if (scratch.ExportHinterland >= 0
            || firm.IsNone
            || world.Bins.OwnerKind[bin] != BinOwnerKind.Business
            || world.Rules.Family(resource) != ResourceFamily.Good
            || Restocks(world, rule, resource)
            || !world.TryExportTo(
                resource, floor * perApplication, out int hinterland, out Money price, out Money left))
        {
            return 0;
        }

        long payment = perApplication * price.Raw;
        long applications = IntegerMath.FloorDiv(left.Raw, payment);

        if (applications > 0)
        {
            scratch.ExportHinterland = hinterland;
            scratch.ExportBusiness = world.Businesses.Rows.Resolve(firm);
            scratch.ExportPayment = payment;
        }

        return applications;
    }

    internal static void ApplyExport(
        World world,
        int exportBusiness,
        int exportHinterland,
        long exportPayment,
        long applications,
        Ticks tick)
    {
        if (applications > 0 && exportHinterland >= 0)
        {
            world.PayForExport(
                exportBusiness,
                exportHinterland,
                new Money(exportPayment * applications),
                tick);
        }
    }

    private static bool Restocks(World world, RuleId rule, ResourceId resource)
    {
        foreach (Term term in world.Rules.Inputs(rule))
        {
            if (term.Bin.Scope == Scope.Pool && term.Bin.Resource == resource)
            {
                return true;
            }
        }

        return false;
    }
}
