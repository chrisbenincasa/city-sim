namespace Borough.Tests.Rules;

using System.Reflection;
using Borough.Core.Rules;
using Borough.Core.Space;

/// <summary>
/// <see cref="Ruleset.WithLayers"/> carries every property and precomputed lookup across via
/// record <c>with</c> cloning, rather than a hand-written property list that silently drops new
/// fields.
/// </summary>
public sealed class RulesetWithLayersTests
{
    private const string Replaced = nameof(Ruleset.Layers);

    [Fact]
    public void Every_settable_property_is_carried_across()
    {
        // A record copy constructor (`with`) copies every field automatically; verify Ruleset is
        // indeed a record and WithLayers replaces only Layers while preserving every other property.
        Assert.NotNull(typeof(Ruleset).GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance));

        var customLayers = new LayerRuleset(
            new LayerSchedule(
                new LayerCadence(32, 0),
                new LayerCadence(128, 8),
                new LayerCadence(256, 16),
                new LayerCadence(256, 32)),
            LayerRates.Default);

        Ruleset source = Ruleset.Empty with
        {
            PermissionRecordLimit = 1024,
            Policies =
            [
                new PolicyDefinition(
                    PolicySubject.Household, 16, ApplyCount.Band(1, 1), Scope.Local, Scope.Global,
                    new Core.Tables.ResourceId(1), 2, Tool: PolicyTool.Tariff,
                    Utility: new Core.Tables.ResourceId(2)),
            ],
            LifeStages = [new LifeStageDefinition { CentralityBasePercent = 70, CentralitySpreadPercent = 10 }],
            BusinessKinds = [new BusinessKindDefinition()],
        };

        Ruleset relayered = source.WithLayers(customLayers);

        Assert.Equal(customLayers, relayered.Layers);
        Assert.Equal(source.TariffOf(new Core.Tables.ResourceId(2)), relayered.TariffOf(new Core.Tables.ResourceId(2)));
        Assert.Equal(source.CentralityVaries, relayered.CentralityVaries);

        foreach (PropertyInfo property in typeof(Ruleset).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is null || property.Name == Replaced)
            {
                continue;
            }

            Assert.Equal(property.GetValue(source), property.GetValue(relayered));
        }
    }
}
