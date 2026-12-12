namespace Borough.Core.Rules;

using System.Runtime.CompilerServices;
using Borough.Core.Arithmetic;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

/// <summary>
/// The Ruleset the interpreter runs: ids and integers, validated, with no string anywhere in it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Built by <c>Borough.Formats</c>, never read from disk here</b> (<c>adr/0048</c>). The parser
/// resolves every name to an id and runs every refusal, because a refusal's entire output is a
/// sentence a human reads and <c>adr/0002</c> forbids the core from producing one. What crosses the
/// boundary is integers and strings, and what survives the crossing is only the integers.
/// </para>
/// <para>
/// <b>The core's whole defence against drift is one cheap assertion</b> — <see cref="Rule"/> refuses
/// an id it does not know — and nothing beyond it. A second validator here would be the same rules
/// implemented twice, which is two things to keep in step rather than one.
/// </para>
/// <para>
/// <b>Not simulation state, and not folded into the State Hash.</b> What names a Ruleset in the hash
/// is its <em>content</em> hash, carried in the Input Log (<c>05 §7</c>), because two runs against
/// different Rules are two different simulations and the log is where that is recorded.
/// </para>
/// </remarks>
public sealed record Ruleset
{
    private readonly ResourceDefinition[] _resources;
    private readonly RuleDefinition[] _rules;
    private readonly KindDefinition[] _kinds;
    private readonly Term[] _inputs;
    private readonly Term[] _outputs;
    private readonly MapEmission[] _emissions;
    private readonly BinDeclaration[] _bins;
    private readonly RuleId[] _kindRules;
    private readonly ZoneRuleDefinition[] _zoneRules;

    // Precomputed O(1) lookup caches derived from _kinds, _policies and _lifeStages.
    private readonly bool _declaresSchoolLevels;
    private readonly bool[] _taughtLevels;
    private readonly bool[] _isServiceTrade;
    private PolicyDefinition[] _policies = [];
    private int[] _tariffByResource = [];
    private LifeStageDefinition[] _lifeStages = [];
    private bool _centralityVaries;

    /// <param name="resources">One definition per Resource, indexed by <c>ResourceId.Raw - 1</c>.</param>
    /// <param name="rules">One per Rule, indexed by <c>RuleId.Raw - 1</c>.</param>
    /// <param name="kinds">One per Building kind, indexed by <c>kind - 1</c>.</param>
    /// <param name="inputs">Every Rule's inputs, concatenated.</param>
    /// <param name="outputs">Every Rule's Bin outputs, concatenated.</param>
    /// <param name="emissions">Every Rule's Map Layer writes, concatenated.</param>
    /// <param name="bins">Every kind's Bin declarations, concatenated.</param>
    /// <param name="kindRules">Every kind's Rules, concatenated.</param>
    /// <param name="zoneRules">One per Zone Rule, in declaration order.</param>
    [OverloadResolutionPriority(1)]
    public Ruleset(
        ResourceDefinition[] resources,
        RuleDefinition[] rules,
        KindDefinition[] kinds,
        Term[] inputs,
        Term[] outputs,
        MapEmission[] emissions,
        BinDeclaration[] bins,
        RuleId[] kindRules,
        ZoneRuleDefinition[] zoneRules)
    {
        ArgumentNullException.ThrowIfNull(zoneRules);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(outputs);
        ArgumentNullException.ThrowIfNull(emissions);
        ArgumentNullException.ThrowIfNull(bins);
        ArgumentNullException.ThrowIfNull(kindRules);
        ArgumentNullException.ThrowIfNull(resources);

        _resources = resources;
        _rules = rules;
        _kinds = kinds;
        _inputs = inputs;
        _outputs = outputs;
        _emissions = emissions;
        _bins = bins;
        _kindRules = kindRules;
        _zoneRules = zoneRules;

        BuildKindLookups(kinds, out _declaresSchoolLevels, out _taughtLevels, out _isServiceTrade);
    }

    /// <summary>
    /// Convenience constructor for code-built fixtures that state only each Resource's family.
    /// </summary>
    public Ruleset(
        ResourceFamily[] resources,
        RuleDefinition[] rules,
        KindDefinition[] kinds,
        Term[] inputs,
        Term[] outputs,
        MapEmission[] emissions,
        BinDeclaration[] bins,
        RuleId[] kindRules,
        ZoneRuleDefinition[] zoneRules)
        : this(
            ToDefinitions(resources),
            rules,
            kinds,
            inputs,
            outputs,
            emissions,
            bins,
            kindRules,
            zoneRules)
    {
    }

    private static ResourceDefinition[] ToDefinitions(ResourceFamily[] resources)
    {
        ArgumentNullException.ThrowIfNull(resources);

        if (resources.Length == 0)
        {
            return [];
        }

        var definitions = new ResourceDefinition[resources.Length];

        for (int i = 0; i < resources.Length; i++)
        {
            definitions[i] = new ResourceDefinition(resources[i]);
        }

        return definitions;
    }

    private static void BuildKindLookups(
        KindDefinition[] kinds,
        out bool declaresSchoolLevels,
        out bool[] taughtLevels,
        out bool[] isServiceTrade)
    {
        declaresSchoolLevels = false;
        int maxSchoolLevel = -1;
        int maxServiceTrade = -1;

        for (int i = 0; i < kinds.Length; i++)
        {
            KindDefinition kind = kinds[i];

            if (kind.Serves == Need.Education)
            {
                if (kind.SchoolLevel != 0)
                {
                    declaresSchoolLevels = true;
                }

                if (kind.SchoolLevel > maxSchoolLevel)
                {
                    maxSchoolLevel = kind.SchoolLevel;
                }
            }

            if (kind.IsService && kind.Business > maxServiceTrade)
            {
                maxServiceTrade = kind.Business;
            }
        }

        taughtLevels = maxSchoolLevel < 0 ? [] : new bool[maxSchoolLevel + 1];
        isServiceTrade = maxServiceTrade < 0 ? [] : new bool[maxServiceTrade + 1];

        for (int i = 0; i < kinds.Length; i++)
        {
            KindDefinition kind = kinds[i];

            if (kind.Serves == Need.Education)
            {
                taughtLevels[kind.SchoolLevel] = true;
            }

            if (kind.IsService)
            {
                isServiceTrade[kind.Business] = true;
            }
        }
    }

    private static int[] BuildTariffs(PolicyDefinition[] policies)
    {
        int max = -1;

        for (int i = 0; i < policies.Length; i++)
        {
            if (policies[i].Tool == PolicyTool.Tariff && policies[i].Utility.Raw > max)
            {
                max = policies[i].Utility.Raw;
            }
        }

        if (max < 0)
        {
            return [];
        }

        var tariffs = new int[max + 1];
        Array.Fill(tariffs, -1);

        // Preserve first-declaration-wins semantics from the original linear scan.
        for (int i = 0; i < policies.Length; i++)
        {
            if (policies[i].Tool == PolicyTool.Tariff)
            {
                int raw = policies[i].Utility.Raw;

                if (tariffs[raw] < 0)
                {
                    tariffs[raw] = i;
                }
            }
        }

        return tariffs;
    }

    private static bool ComputeCentralityVaries(LifeStageDefinition[] stages)
    {
        for (int stage = 0; stage < stages.Length; stage++)
        {
            if (stages[stage].CentralitySpreadPercent != 0
                || stages[stage].CentralityBasePercent != CentralityNeutralPercent)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The Ruleset a world has before one is loaded. Declares nothing and runs nothing.</summary>
    public static Ruleset Empty { get; } = new(Array.Empty<ResourceDefinition>(), [], [], [], [], [], [], [], []);

    /// <summary>
    /// Everything the Map Layers take from the Ruleset: the cadence, the rates, and the kernel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An init property rather than a positional parameter, following
    /// <see cref="KindDefinition.CondemnAfterTicks"/>'s precedent</b>, and for the same reason:
    /// <see cref="LayerRuleset.Default"/> is what every Ruleset written before slice 8 ran on, so the
    /// default is the existing behaviour rather than a placeholder. A file with no <c>[layers]</c>
    /// table is a complete Ruleset.
    /// </para>
    /// <para>
    /// <b>It is what makes the cadence hot-reloadable at all.</b> Before this the schedule reached
    /// <c>World</c> only as a constructor argument and could therefore only be set once.
    /// <c>adr/0044</c> measured the cadence hash-bearing <em>and</em> ordinary tuning, and tuning that
    /// cannot be changed without recreating the world fails <c>adr/0015</c>'s acceptance test.
    /// </para>
    /// <para>
    /// <b>It carries a world-creation number as well</b> — <see cref="LayerConstants"/> — which is
    /// deliberate. The two categories travel in one file because a designer edits them in one sitting;
    /// keeping them in separate <em>types</em> is what lets the reload path apply one and refuse the
    /// other without either being a special case somebody has to remember.
    /// </para>
    /// </remarks>
    public LayerRuleset Layers { get; init; } = LayerRuleset.Default;

    /// <summary>
    /// How the Pool is drained into standing vacancy — <c>02 §5.2</c> step 2, <c>adr/0069</c>.
    /// </summary>
    /// <remarks>
    /// <b>An init property on <see cref="Layers"/>' precedent, and the default is the opposite one.</b>
    /// A Ruleset with no <c>[placement]</c> houses nobody, where a Ruleset with no <c>[layers]</c>
    /// diffuses on the standing schedule. The difference is that a Layer default is the behaviour every
    /// earlier Ruleset already had, and placement has no earlier behaviour to preserve — inventing one
    /// would put three hash-bearing numbers in the binary.
    /// </remarks>
    public PlacementRuleset Placement { get; init; } = PlacementRuleset.None;

    /// <summary>
    /// The shape and speed of the road network — <c>06</c> milestone 5a, <c>plans/0020</c>.
    /// </summary>
    /// <remarks>
    /// <b>An init property on <see cref="Placement"/>'s precedent, and it takes the same polarity for
    /// the same reason.</b> A Ruleset with no <c>[roads]</c> has no Road Graph, because there is no
    /// earlier behaviour to preserve and inventing one would put eight hash-bearing numbers in the
    /// binary that nobody authored. The difference from <c>[placement]</c> is only in how loudly the
    /// absence reads: a city that houses nobody grows a Pool, and a city with no roads cannot answer a
    /// catchment query at all.
    /// </remarks>
    public RoadRuleset Roads { get; init; } = RoadRuleset.None;

    /// <summary>
    /// <b>Where the generator lays Street lattices</b> — every <c>[[lattice]]</c> table, in
    /// declaration order.
    /// </summary>
    /// <remarks>
    /// <b>Empty means one Lattice at the origin corner</b>, which is the only world this build could
    /// generate until milestone 12 task 1, so no shipped Ruleset moves by this arriving. Order is
    /// content here, unlike <see cref="Hinterlands"/>: a Lattice is never looked up, it is
    /// <em>laid</em>, and consecutive ones are linked by a Street corridor — so swapping two tables
    /// swaps which pair the corridor joins and moves the State Hash.
    /// </remarks>
    public LatticeDefinition[] Lattices { get; init; } = [];

    /// <summary>
    /// When a concentration of Buildings is a centre of its own. <b>Absent means no Districts.</b>
    /// </summary>
    public DistrictRuleset Districts { get; init; } = DistrictRuleset.None;

    /// <summary>
    /// The <c>[lots]</c> table in force — how zoned land is carved into parcels (<c>adr/0078</c>).
    /// </summary>
    public LotRuleset Lots { get; init; } = LotRuleset.None;

    /// <summary>The <c>[capacity]</c> table — how much floor one tenancy, job or car takes.</summary>
    public CapacityRuleset Capacity { get; init; } = CapacityRuleset.None;

    /// <summary>Optional bounded automatic local housing construction.</summary>
    public HousingConstructionRuleset? HousingConstruction { get; init; }

    /// <summary>Provisional default for [land_permissions] max_records when omitted.</summary>
    public const int DefaultPermissionRecordLimit = 1_048_576;

    private int _permissionRecordLimit = DefaultPermissionRecordLimit;

    /// <summary>Provisional world-wide geographic permission record budget, [land_permissions] max_records.</summary>
    public int PermissionRecordLimit
    {
        get => _permissionRecordLimit;
        init
        {
            if (value < 8 || value > CellGrid.WorldTiles * CellGrid.WorldTiles)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            _permissionRecordLimit = value;
        }
    }

    /// <summary>
    /// The <c>[[band]]</c> tables in declaration order — <b>the density bands</b> (<c>adr/0025</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An init property defaulting to empty</b>, on <see cref="Layers"/>' rule: a file with no
    /// <c>[[band]]</c> is a complete Ruleset and behaves exactly as it did before bands existed. That
    /// is what keeps <c>plans/0053</c> step 2 from being an edit to every shipped file.
    /// </para>
    /// <para>
    /// ⚠ <b>Read a band through <see cref="Band"/> rather than indexing this</b>, because the index a
    /// block carries is <b>one-based</b> — zero is <em>no band</em> and is the value every block in a
    /// bandless world holds.
    /// </para>
    /// </remarks>
    public BandDefinition[] Bands { get; init; } = [];

    /// <summary>Whether this Ruleset declares any density band at all.</summary>
    public bool HasBands => Bands.Length > 0;

    /// <summary>
    /// The band an index names, or one admitting <b>everything</b> where there is none.
    /// </summary>
    /// <remarks>
    /// 🔴 <b>An absent band admits EVERYTHING and does not refuse.</b> A band is a <em>cap</em>, and
    /// the intersection that applies it has to be the identity when no cap was painted — otherwise a
    /// world with no <c>[[band]]</c> would have every Lot admitting nothing and would build no city at
    /// all. ***The permissive answer is the correct one here precisely because the mechanism is
    /// subtractive***, which is the opposite of how most absences in this Ruleset read.
    /// </remarks>
    /// <param name="index">A one-based band index; <c>0</c> means the block carries no band.</param>
    public BandDefinition Band(int index) =>
        index >= 1 && index <= Bands.Length
            ? Bands[index - 1]
            : new BandDefinition { Admits = ushort.MaxValue };

    /// <summary>
    /// The <c>[trips]</c> table in force — the crossing cost and the Commute Budget (5b-bis task 3).
    /// </summary>
    /// <remarks>
    /// <b>An init property on <see cref="Roads"/>' precedent, and it takes the same polarity.</b> A
    /// Ruleset with no <c>[trips]</c> has no Trip model, so the <c>trip</c> command and
    /// <c>--trips</c> refuse rather than costing a journey against numbers nobody authored.
    /// </remarks>
    public TripRuleset Trips { get; init; } = TripRuleset.None;

    /// <summary>
    /// <b>How a Citizen with no Workplace comes to have one</b> — the <c>[jobs]</c> table.
    /// </summary>
    /// <remarks>
    /// <see cref="JobRuleset.None"/> when the file states no <c>[jobs]</c>, and that is a city where
    /// nobody is ever assigned work rather than one where everybody is. <b>A <c>[jobs]</c> table is
    /// refused in a Ruleset with no <c>[trips] commute_budget_minutes</c></b>: the pass's search box
    /// is derived from the Budget, so without one it has no bound at all.
    /// </remarks>
    public JobRuleset Jobs { get; init; } = JobRuleset.None;

    /// <summary>
    /// <b>What a Household is, beyond where it lives</b> — the <c>[households]</c> table (5c task 5).
    /// </summary>
    /// <remarks>
    /// <see cref="HouseholdRuleset.None"/> when the file states no <c>[households]</c>, and that is a
    /// city where nobody keeps a car rather than one where everybody does — <see cref="Jobs"/>'
    /// polarity, for <see cref="Jobs"/>' reason.
    /// </remarks>
    public HouseholdRuleset Households { get; init; } = HouseholdRuleset.None;

    /// <summary>
    /// <b>Whether tenancies are charged rent, and how long arrears run before eviction</b> — the
    /// <c>[rent]</c> table (<c>plans/money-circulation.md</c> L8, L16).
    /// </summary>
    /// <remarks>
    /// <see cref="RentRuleset.None"/> when the file states no <c>[rent]</c>, and that is a city where
    /// nothing is charged for a home — <see cref="Jobs"/>' polarity, for <see cref="Jobs"/>' reason.
    /// <see cref="KindDefinition.RentPerFloorTile"/> still prices a tenancy for the comparisons
    /// placement makes; this is what decides whether anybody pays it.
    /// </remarks>
    public RentRuleset Rent { get; init; } = RentRuleset.None;

    /// <summary>
    /// <b>What the city is founded with</b> — the <c>[treasury]</c> table (<c>plans/0070</c> row 32).
    /// </summary>
    /// <remarks>
    /// <see cref="TreasuryRuleset.None"/> when the file states no <c>[treasury]</c>, and that is the
    /// empty opening treasury <c>adr/0116</c> chose — <see cref="Jobs"/>' polarity, for
    /// <see cref="Jobs"/>' reason. ⚠ <b>It is read once, at world creation.</b> A reload that found a
    /// different balance is refused in <c>World.Adopt</c> rather than applied.
    /// </remarks>
    public TreasuryRuleset Treasury { get; init; } = TreasuryRuleset.None;

    /// <summary>
    /// <b>How far a driver will walk from a Car Park</b> — the <c>[parking]</c> table (milestone 7
    /// task 2).
    /// </summary>
    /// <remarks>
    /// <see cref="ParkingRuleset.None"/> when the file states no <c>[parking]</c>, and that is a city
    /// with no Parking Shed rather than one whose sheds are empty — <see cref="Jobs"/>' polarity, for
    /// <see cref="Jobs"/>' reason. ⚠ <b>It is independent of <see cref="Capacity"/>'s
    /// <c>floor_tiles_per_parking_space</c></b>, which is the <em>supply</em>: a file may state a rate
    /// and no radius, which is a city whose parking exists and cannot be reached, and the two are
    /// separate keys because a designer retunes them for separate reasons.
    /// </remarks>
    public ParkingRuleset Parking { get; init; } = ParkingRuleset.None;

    /// <summary>
    /// <b>What each sort of ground is worth before anything is built on it</b> — the
    /// <c>[[terrain]]</c> tables (milestone 24 task 2).
    /// </summary>
    /// <remarks>
    /// <see cref="TerrainRuleset.None"/> when the file states no <c>[[terrain]]</c>. ⚠ <b>That is a
    /// Ruleset declining to price its ground and never a world without terrain in it</b> — the
    /// polarity is unlike <see cref="Parking"/>'s, and deliberately: every world has ground
    /// (<c>adr/0021</c>), so the per-Cell type column is written from the <c>WorldKey</c> whatever
    /// this says. What absence removes is the <em>lookup</em>, and
    /// <see cref="TerrainRuleset.BaseFertility"/> throws rather than returning zero for it.
    /// </remarks>
    public TerrainRuleset Terrain { get; init; } = TerrainRuleset.None;

    /// <summary>
    /// Where the sea stands — <c>[water]</c>, or <see cref="WaterRuleset.None"/> when unstated.
    /// </summary>
    /// <remarks>
    /// ⚠ <b>Absence means the world genuinely has no water in it</b>, which is the opposite polarity
    /// to <see cref="Terrain"/> and the same as <see cref="Parking"/>'s. Every world has ground; not
    /// every world has a coast. <c>adr/0160</c>.
    /// </remarks>
    public WaterRuleset Water { get; init; } = WaterRuleset.None;

    /// <summary>
    /// How often the ground floods — <c>[disasters]</c>, or <see cref="DisasterRuleset.None"/>.
    /// </summary>
    /// <remarks>
    /// ⚠ <b>Separable from <see cref="Water"/> in one direction only.</b> A world may have a
    /// floodplain and never flood — <c>coastal.toml</c> is one, and a hazard overlay with nothing
    /// behind it is exactly what <c>01 §5.3</c>'s posted price looks like before the first Act of
    /// God. A world that floods with no floodplain is refused at the parse site, because the Hazard
    /// Region is generated from <c>[water] flood_level_percent</c> and there would be nowhere for it
    /// to happen.
    /// </remarks>
    public DisasterRuleset Disasters { get; init; } = DisasterRuleset.None;

    /// <summary>
    /// <b>What a Segment costs to drive when other people are on it</b> — the <c>[traffic]</c> table
    /// (5c task 6).
    /// </summary>
    /// <remarks>
    /// <see cref="TrafficRuleset.None"/> when the file states no <c>[traffic]</c>, and that is a city
    /// whose roads never slow down — which is also the city every Ruleset described before this table
    /// existed, so omission preserves behaviour exactly.
    /// </remarks>
    public TrafficRuleset Traffic { get; init; } = TrafficRuleset.None;

    /// <summary>
    /// <b>The Policies in force</b> — every <c>[[policy]]</c> table, in declaration order
    /// (<c>plans/0033</c> task 5).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An <c>init</c> property rather than a tenth constructor parameter, and the reason is not
    /// laziness.</b> This class already argues the split: a positional parameter is for something a
    /// Ruleset is <em>not complete without</em>, and an empty Policy set is a complete Ruleset — it is
    /// every Ruleset written before this task. A tenth parameter would also have touched 56
    /// construction sites, all but one of them fixtures, to say <c>[]</c>.
    /// </para>
    /// <para>
    /// <b>Declaration order is load-bearing</b>, as it is for <see cref="ZoneRules"/>: the index is a
    /// coordinate of the scan-start draw, so reordering <c>[[policy]]</c> tables changes which
    /// Households a Policy reaches first when its payer runs dry, and moves the State Hash. That is
    /// the Ruleset being content rather than configuration.
    /// </para>
    /// <para>
    /// <b>No id lookup</b>, for <see cref="ZoneRules"/>' reason: nothing in a Ruleset refers to a
    /// Policy, so giving it an id would invent a reference nothing holds. Its name exists in
    /// <c>Borough.Formats</c> for refusal messages and nowhere else. An array rather than a span
    /// because a span cannot be <c>init</c>.
    /// </para>
    /// </remarks>
    public PolicyDefinition[] Policies
    {
        get => _policies;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _policies = value;
            _tariffByResource = BuildTariffs(value);
        }
    }

    /// <summary>
    /// <b>The Hinterlands behind the map's edges</b> — every <c>[[hinterland]]</c> table, at most one
    /// per edge (<c>adr/0131</c>, milestone 11 task 2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An <c>init</c> property on <see cref="Policies"/>' argument</b>: a positional parameter is
    /// for something a Ruleset is not complete without, and a Ruleset with no Outside is every
    /// Ruleset written before this milestone.
    /// </para>
    /// <para>
    /// ⚠ <b>Order is not content here, and that is the difference from <see cref="Policies"/>.</b>
    /// A Policy's index is a coordinate of its scan-start draw, so reordering <c>[[policy]]</c>
    /// tables moves the State Hash. Nothing draws on a Hinterland's index: it is reached through
    /// <see cref="TryHinterland"/> by the edge a gate stands on, and the loader refuses two tables
    /// for one edge — so the array is a lookup with four slots at most and its order is incidental.
    /// </para>
    /// <para>
    /// <b>Empty means the city has no Outside authored</b>, which is not the same as having no gate.
    /// A gate is a Building kind and a Hinterland is a market; a world can hold the first with the
    /// second missing, and what that costs is paid at arrival rather than at load.
    /// </para>
    /// </remarks>
    public HinterlandDefinition[] Hinterlands { get; init; } = [];

    /// <summary>
    /// The economy behind <paramref name="edge"/>, when one is authored.
    /// </summary>
    /// <remarks>
    /// <b>A walk rather than an index, because there are at most four</b> and
    /// <see cref="MapEdge"/> is not dense from zero — <see cref="MapEdge.None"/> occupies the first
    /// slot and is never a Hinterland's edge. A four-element linear scan is cheaper than the
    /// arithmetic that would avoid it, and it needs no invariant tying an array position to an enum
    /// value.
    /// </remarks>
    /// <param name="edge">The edge a gate stands on. <see cref="MapEdge.None"/> matches nothing.</param>
    /// <param name="hinterland">The market behind it, when there is one.</param>
    public bool TryHinterland(MapEdge edge, out HinterlandDefinition hinterland)
    {
        if (edge != MapEdge.None)
        {
            foreach (HinterlandDefinition candidate in Hinterlands)
            {
                if (candidate.Edge == edge)
                {
                    hinterland = candidate;
                    return true;
                }
            }
        }

        hinterland = default;
        return false;
    }

    /// <summary>
    /// <b>What each Hinterland charges for each Good</b> — every <c>[[hinterland]]</c> table's
    /// <c>prices</c> array, flattened (<c>adr/0135</c>, milestone 12 task 6).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Hinterland-major, one <see cref="Ruleset.ResourceCount"/> stride apiece</b>, so the price
    /// the Hinterland at index <c>h</c> charges for <c>resource</c> is at
    /// <c>h * ResourceCount + resource.Raw - 1</c>. Empty when no <c>[[hinterland]]</c> is declared,
    /// and otherwise exactly <c>Hinterlands.Length * ResourceCount</c> long — the loader fills a
    /// non-Good's slot with zero rather than leaving the array ragged.
    /// </para>
    /// <para>
    /// ⚠ <b>This is where the price lives and <see cref="HinterlandDefinition"/> is not</b>, which is
    /// the one structural decision in the key. A <c>Money[]</c> inside that record struct would give
    /// it reference equality and an array's default hash code, and the struct is the type this file
    /// hands out by value everywhere. ***A per-item array belongs beside the collection and not
    /// inside the item*** when the item is a struct.
    /// </para>
    /// <para>
    /// <b>Three readers, at three widths.</b> <see cref="ImportCeiling"/> takes the minimum across
    /// every declared Hinterland and caps District Pool prices. <c>World.TryImportPrice</c> is what a
    /// purchase pays the Outside, which is the minimum across the edges that have a gate.
    /// <c>World.TryEdgeImportPrice</c> is what one gate pays for a delivered Utility, which is the
    /// minimum over a <em>single</em> edge and applies no gate-presence test of its own — the caller
    /// is already walking that edge's gates. ⚠ <b>Only the third acts on a delivered Utility's
    /// price</b>: <c>World.CreateDistrictPoolBin</c> opens such a Pool row at zero rather than at the
    /// ceiling, and every purchase path <c>TryImportPrice</c> feeds is gated on
    /// <see cref="IsDeliveredUtility"/>. Carriage is free, so every gated edge is equally near
    /// (<c>adr/0135</c>); when <c>adr/0133</c>'s charge ships, all three become a per-District
    /// <c>min(price + haul)</c>. ***Collapsing the four to their minimum at load would have thrown
    /// away the content that makes the Outside legible*** — <c>CONTEXT.md</c> → Hinterland's *four
    /// comparable markets are each other's referent.*
    /// </para>
    /// </remarks>
    public Money[] HinterlandPrices { get; init; } = [];

    /// <summary>
    /// Every Hinterland's opening population, flattened, indexed by
    /// <see cref="HinterlandDefinition.PopulationFirst"/> and its count.
    /// </summary>
    /// <remarks>
    /// Contiguous per Hinterland in declaration order; kept outside the unmanaged definition.
    /// </remarks>
    public HinterlandPopulationDefinition[] HinterlandPopulations { get; init; } = [];

    /// <summary>
    /// <c>[immigration]</c>, or a world whose arrivals all come from a caller.
    /// </summary>
    public ImmigrationRuleset Immigration { get; init; } = ImmigrationRuleset.None;

    /// <summary>
    /// The <c>[market]</c> table — <b>how a Pool price moves</b>. <see cref="MarketRuleset.None"/>
    /// when the file states none, which is a city whose prices never leave the ceiling.
    /// </summary>
    public MarketRuleset Market { get; init; } = MarketRuleset.None;

    /// <summary>
    /// The <c>[income_tax]</c> table — <b>what a Citizen keeps of a Day's earnings</b>.
    /// <see cref="IncomeTaxSchedule.None"/> when the file states none, which is a city that levies
    /// no income tax at all.
    /// </summary>
    /// <remarks>
    /// <b>Absent means nothing is withheld</b>, reached by omitting the table rather than by a
    /// defaulted key — <see cref="Market"/>'s shape and <see cref="Traffic"/>'s. A defaulted
    /// allowance or rate would be a hash-bearing number arriving at a setting no designer picked,
    /// and every Ruleset shipped before this table existed is the absent city.
    /// </remarks>
    public IncomeTaxSchedule IncomeTax { get; init; } = IncomeTaxSchedule.None;

    /// <summary>
    /// The <c>[business_tax]</c> table — <b>what a Business keeps of a Day's profit</b>.
    /// <see cref="BusinessTaxSchedule.None"/> when the file states none, which is a city that taxes
    /// no profit at all.
    /// </summary>
    /// <remarks>
    /// <b>Absent means nothing is taken</b>, reached by omitting the table rather than by a
    /// defaulted key — <see cref="IncomeTax"/>'s shape one table along. ⚠ <b>It has two bands where
    /// the Citizen schedule has three</b>, and the missing one is the tax-free allowance: a lower
    /// rate of zero is how an author writes one (<c>plans/0072</c> D8), so an allowance key would be
    /// a second spelling of a city that is already writable.
    /// </remarks>
    public BusinessTaxSchedule BusinessTax { get; init; } = BusinessTaxSchedule.None;

    /// <summary>How far each Need moves, and how deep it may go. <c>[needs]</c>.</summary>
    /// <remarks>
    /// <b>Absent means no Household in this city has a Need</b>, reached by omitting the table rather
    /// than by a defaulted key — <see cref="Market"/>'s shape. Every Ruleset shipped before milestone
    /// 28 is such a city.
    /// </remarks>
    public NeedRuleset Needs { get; init; } = NeedRuleset.None;

    public ShoppingRuleset Shopping { get; init; }
    public SchoolRuleset School { get; init; }
    public CareRuleset Care { get; init; }

    /// <summary>
    /// The <c>[schooling]</c> table — <b>absent means a childhood is worth nothing here</b>, which is
    /// every Ruleset shipped before this row.
    /// </summary>
    public SchoolingRuleset Schooling { get; init; } = SchoolingRuleset.None;

    /// <summary>Which school level a kind teaches, or zero when it teaches none.</summary>
    public byte SchoolLevelOf(byte kind) => Declares(kind) ? Kind(kind).SchoolLevel : (byte)0;

    /// <summary>Which school level this Life Stage's children attend, or zero when they attend none.</summary>
    public byte SchoolLevelOfStage(byte stage) =>
        stage != 0 && stage <= LifeStageCount ? LifeStage(stage).SchoolLevel : (byte)0;

    /// <summary>
    /// Whether any education kind in this Ruleset names a level at all.
    /// </summary>
    /// <remarks>
    /// <b>Absence is what keeps every world shipped before this row behaving exactly as it did</b>:
    /// one undifferentiated school kind, every family matching every school, and no stage owing a
    /// level. A file that names one level owes them on every education kind and on every stage whose
    /// children attend, and the loader refuses the half-authored middle.
    /// </remarks>
    public bool DeclaresSchoolLevels => _declaresSchoolLevels;

    /// <summary>Whether any kind in this Ruleset teaches the given level.</summary>
    public bool TeachesLevel(byte level) => level < _taughtLevels.Length && _taughtLevels[level];

    /// <summary>Every declared Resource, in declaration order (<c>ResourceId.Raw - 1</c>).</summary>
    public ReadOnlySpan<ResourceDefinition> Resources => _resources;

    /// <summary>The full definition of <paramref name="resource"/>.</summary>
    public ResourceDefinition Resource(ResourceId resource) => _resources[resource.Raw - 1];

    /// <summary>Which Need this Resource feeds, or <see cref="Need.None"/>.</summary>
    public Need NeedOf(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length
            ? _resources[resource.Raw - 1].Need
            : Need.None;

    /// <summary>The tariff Policy for a Utility, or -1 when it is unbilled.</summary>
    public int TariffOf(ResourceId resource) =>
        resource.Raw < _tariffByResource.Length ? _tariffByResource[resource.Raw] : -1;

    /// <summary>Whether this Resource is a Utility delivered over a road network.</summary>
    public bool IsDeliveredUtility(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length && _resources[resource.Raw - 1].IsDeliveredUtility;

    /// <summary>Whether a delivered Utility keeps stock between Days.</summary>
    public UtilityStorage StorageOf(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length
            ? _resources[resource.Raw - 1].Storage
            : UtilityStorage.None;

    /// <summary>Whether this delivered Utility keeps a reserve in Building Bins.</summary>
    public bool HasReserve(ResourceId resource) =>
        IsDeliveredUtility(resource) && StorageOf(resource) == UtilityStorage.Reserve;

    /// <summary>Delivered Utility link capacity per road crossing, or zero.</summary>
    public int LinkPerCrossing(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length ? _resources[resource.Raw - 1].LinkPerCrossing : 0;

    /// <summary>Delivered Utility loss per road Tile, or zero.</summary>
    public int LossPerRoadTile(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length ? _resources[resource.Raw - 1].LossPerRoadTile : 0;

    /// <summary>
    /// What one Outside Connection may import of this delivered Utility per Day, or zero when no gate can import it.
    /// </summary>
    public int ImportPerConnection(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length
            ? _resources[resource.Raw - 1].ImportPerConnection
            : 0;

    /// <summary>How far this service reaches, or <c>default</c> when it is not a service.</summary>
    public ServiceReach ReachOf(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length
            ? _resources[resource.Raw - 1].Reach
            : default;

    /// <summary>How long this Resource keeps, or <c>default</c> when it keeps for ever.</summary>
    public ShelfLife ShelfLifeOf(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length
            ? _resources[resource.Raw - 1].ShelfLife
            : default;

    /// <summary>
    /// The <c>[founding]</c> table, or <see cref="FoundingRuleset.None"/> when the file states none —
    /// which is a city in which no Household ever founds a shop.
    /// </summary>
    /// <remarks>
    /// <b>Absent is the ten shipped files and it is a real city rather than a broken one</b>
    /// (<c>adr/0145</c>): the founding channel is one of two ways a Business enters, so a file with no
    /// <c>[founding]</c> table still gets shops if it declares a gate. ⚠ <b>A file with NEITHER gets
    /// no Businesses at all</b>, which is every world that existed before milestone 27 task 8.
    /// </remarks>
    public FoundingRuleset Founding { get; init; } = FoundingRuleset.None;

    /// <summary>
    /// What the Hinterland at <paramref name="hinterland"/> charges for <paramref name="resource"/>.
    /// </summary>
    /// <remarks>
    /// <b>An index into <see cref="Hinterlands"/>, not a <see cref="MapEdge"/></b>, because this is
    /// the raw authored figure and the edge lookup is <see cref="TryHinterland"/>'s job. Zero for a
    /// Resource no <c>prices</c> entry names, which the loader permits only outside the
    /// <c>good</c> family.
    /// </remarks>
    /// <param name="hinterland">A position in <see cref="Hinterlands"/>.</param>
    /// <param name="resource">The Resource being priced.</param>
    public Money ImportPrice(int hinterland, ResourceId resource)
    {
        int index = (hinterland * ResourceCount) + resource.Raw - 1;
        return (uint)index < (uint)HinterlandPrices.Length ? HinterlandPrices[index] : default;
    }

    /// <summary>
    /// <b>The ceiling on what <paramref name="resource"/> can cost inside the city</b> — the lowest
    /// price any declared Hinterland charges for it (<c>adr/0050</c>, <c>adr/0135</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The minimum, and it is derived rather than chosen.</b> <c>adr/0135</c> ships no haulage
    /// term at 12, so importing from the far edge costs exactly what importing from the near one
    /// does and a rational city buys at the cheapest. ***With carriage free there is nothing to
    /// choose between four gates***, so <c>min</c> is the only answer that is not an invention.
    /// ⚠ <b>Its own revisit trigger is <c>adr/0133</c>'s charge shipping</b>, at which point the
    /// ceiling stops being a property of the Ruleset and becomes a property of a District — the
    /// signature moves, not just the body.
    /// </para>
    /// <para>
    /// <b>Zero when no Hinterland is declared</b>, and that is the honest answer rather than a
    /// missing one: a world with no door in it can import nothing, so no import bounds its prices.
    /// ⚠ <b>A zero ceiling pins every Pool price to zero</b>, which is why the loader refuses a file
    /// that states <c>[districts]</c> and leaves a Good unpriced — see <c>RulesetLoader</c>. ***An
    /// anchor that is absent does not fail loudly on its own***; it produces a market in which
    /// everything is free, and <c>adr/0050</c>'s runaway arrives from the other direction.
    /// </para>
    /// </remarks>
    /// <param name="resource">The Resource being priced.</param>
    public Money ImportCeiling(ResourceId resource)
    {
        Money lowest = default;
        bool found = false;
        for (int hinterland = 0; hinterland < Hinterlands.Length; hinterland++)
        {
            Money price = ImportPrice(hinterland, resource);
            if (!found || price < lowest)
            {
                lowest = price;
                found = true;
            }
        }

        return lowest;
    }

    /// <summary>
    /// What each Building kind <em>is</em>, independent of the id this Ruleset filed it under.
    /// </summary>
    /// <remarks>
    /// Content hash of the authored name; empty means positional (for code-built fixtures).
    /// </remarks>
    public ulong[] KindKeys { get; init; } = [];

    /// <summary>What the Resource with this id is, as a key comparable across Rulesets.</summary>
    public ulong ResourceKey(ResourceId resource) =>
        resource.Raw >= 1 && resource.Raw <= _resources.Length && _resources[resource.Raw - 1].Key != 0
            ? _resources[resource.Raw - 1].Key
            : resource.Raw;

    /// <summary>What the Building kind with this id is, as a key comparable across Rulesets.</summary>
    public ulong KindKey(byte kind) => KindKeys.Length == 0 ? kind : KindKeys[kind - 1];

    /// <summary>
    /// What each Business kind <em>is</em>, independent of the id this Ruleset filed it under.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ⚠ <b>A separate key family from <see cref="KindKeys"/>, and it has to be.</b> The two kind
    /// namespaces are independent (<c>adr/0141</c>), so a file may name a <c>[[building]]</c> and a
    /// <c>[[business]]</c> the same word. Hashing them into one family would make a bakery <em>the
    /// premises</em> on reload.
    /// </para>
    /// </remarks>
    public ulong[] BusinessKindKeys { get; init; } = [];

    /// <summary>What the Business kind with this id is, as a key comparable across Rulesets.</summary>
    public ulong BusinessKindKey(byte kind) =>
        BusinessKindKeys.Length == 0 ? kind : BusinessKindKeys[kind - 1];

    /// <summary>What each Business kind declares, indexed by <c>kind - 1</c>.</summary>
    /// <remarks>
    /// <b>An <c>init</c> property rather than a constructor argument, on
    /// <see cref="BusinessKindKeys"/>' precedent and for its reason.</b> The nine positional arrays
    /// are the structure a Ruleset is built from; the second kind namespace arrived after them and
    /// grows the same way it did. ⚠ <b>Empty is the ordinary case</b> — twelve of the fourteen shipped
    /// files declare no trade at all — and an empty array here means exactly what
    /// <see cref="BusinessKindCount"/> zero means.
    /// </remarks>
    public BusinessKindDefinition[] BusinessKinds { get; init; } = [];

    /// <summary>What the Business kind with this id declares.</summary>
    /// <remarks>
    /// ⚠ <b>Throws where <see cref="BusinessKindKey"/> defaults, and the difference is deliberate.</b>
    /// A key is asked for by migration code walking two Rulesets that may disagree about how many
    /// kinds exist, so it answers for an id it does not hold. <b>A definition is asked for by a caller
    /// that has already resolved a live Business's kind column</b>, where an out-of-range id is a
    /// corrupt row rather than a question — <see cref="Kind"/>'s shape exactly.
    /// </remarks>
    public BusinessKindDefinition BusinessKind(byte kind)
    {
        if (kind == 0 || kind > BusinessKinds.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                $"no Business kind carries id {kind}; this Ruleset declares {BusinessKinds.Length}.");
        }

        return BusinessKinds[kind - 1];
    }

    /// <summary>What each Life Stage declares, indexed by <c>stage - 1</c>.</summary>
    /// <remarks>
    /// <b>Empty is the ordinary case and means the city has no demographics at all.</b> Every shipped
    /// file declares none, on <c>[[hinterland]]</c>'s precedent: a mechanism arrives as a table a
    /// Ruleset may state rather than as a default every world inherits. ⚠ <b>A world declaring no
    /// stage never advances one</b>, which is what keeps <c>plans/0046</c> stage 1 off thirteen
    /// standing baselines.
    /// </remarks>
    public LifeStageDefinition[] LifeStages
    {
        get => _lifeStages;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _lifeStages = value;
            _centralityVaries = ComputeCentralityVaries(value);
        }
    }

    /// <summary>How many Life Stages are declared. Ids run <c>1..LifeStageCount</c>.</summary>
    public int LifeStageCount => _lifeStages.Length;

    /// <summary>
    /// The band a Citizen's age is drawn from when it becomes an adult, or <c>false</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One band for the world, found rather than authored as one.</b> It is stated on the stage a
    /// <c>children_become</c> names, because that is the stage adults are formed in — and in practice
    /// exactly one stage is ever named, so the scan finds one band. ⚠ <b>The FIRST is taken if a file
    /// states several</b>, which is a Ruleset saying that adults formed in different stages carry
    /// different ages; nothing in the design says that, and nothing refuses it either.
    /// </para>
    /// <para>
    /// <b>Read by the populator as well as by the spawn</b>, and that is the point: a founding city
    /// whose Citizens all carried age zero would be a city of children under
    /// <c>plans/0046</c> stage 4's gate. ***Zero is the marker of childhood, so every adult needs a
    /// real one.***
    /// </para>
    /// </remarks>
    public bool TryAdultAge(out int min, out int max)
    {
        for (int i = 0; i < LifeStageCount; i++)
        {
            if (LifeStages[i].AdultAgeMaxDays > 0)
            {
                min = LifeStages[i].AdultAgeMinDays;
                max = LifeStages[i].AdultAgeMaxDays;

                return true;
            }
        }

        min = 0;
        max = 0;

        return false;
    }

    /// <summary>The authored name of each Life Stage, indexed by <c>stage - 1</c>.</summary>
    /// <remarks>
    /// <b>Held for the same reason <see cref="BusinessKindKeys"/> is</b>: a reload compares two
    /// Rulesets that may disagree about how many stages exist and about their order, and a name is the
    /// only thing that survives a renumbering. <c>Core</c> returns ids and never strings, so nothing
    /// in the simulation reads these — the shell and the migration do.
    /// </remarks>
    public ulong[] LifeStageKeys { get; init; } = [];

    /// <summary>What the Life Stage with this id is, as a key comparable across Rulesets.</summary>
    public ulong LifeStageKey(byte stage) =>
        stage >= 1 && stage <= LifeStageKeys.Length ? LifeStageKeys[stage - 1] : stage;

    /// <summary>The authored name of each Policy, indexed by its position in declaration order.</summary>
    /// <remarks>
    /// <para>
    /// <b>Held because <c>CommandKind.Govern</c> made a Policy the first one anything points
    /// at.</b> Until the verb shipped, this type's own remark was true — <em>nothing in a Ruleset
    /// refers to a Policy</em> — so declaration order was identity enough and the loader read the name
    /// for refusal text and threw it away. ***A governed amount is saved state naming a Policy across
    /// a reload***, and an index is not a name: inserting a <c>[[policy]]</c> above another shifts
    /// every index below it, and <see cref="RulesetShape"/> reports that as
    /// <c>RulesetChange.PolicyCount</c> without anything acting on it.
    /// </para>
    /// <para>
    /// ⚠ <b>Zero means unnameable rather than unnamed-and-therefore-first.</b> <c>name</c> stays
    /// non-required at the loader — no shipped file omits it, and making it required would be a
    /// refusal bought for a case nobody writes — so a Policy without one keys to zero and
    /// <c>CommandKind.Govern</c> refuses to address it by name. ***The constraint lands on the
    /// verb that needs identity, not on every file that declares a sweep.***
    /// </para>
    /// </remarks>
    public ulong[] PolicyKeys { get; init; } = [];

    /// <summary>What the Policy at this index is, as a key comparable across Rulesets.</summary>
    /// <remarks>
    /// <b>Zero for a Policy this Ruleset cannot name</b> — an unnamed table, or one from a Ruleset
    /// built in code, where positional fallback cannot apply because a governed row has to survive
    /// a renumbering and a position does not.
    /// </remarks>
    public ulong PolicyKey(int policy) =>
        policy >= 0 && policy < PolicyKeys.Length ? PolicyKeys[policy] : 0;

    /// <summary>Whether this Ruleset has demographics at all.</summary>
    public bool DeclaresLifeStages => LifeStageCount > 0;

    /// <summary>What the Life Stage with this id declares.</summary>
    /// <remarks>
    /// <b>Throws for <see cref="BusinessKind"/>'s reason.</b> A caller here has already resolved a
    /// live Household's <c>life_stage</c> column, so an out-of-range id is a corrupt row rather than
    /// a question. ⚠ <b>Zero is out of range on purpose</b> — it is the terminal marker on
    /// <see cref="LifeStageDefinition.NextStage"/> and the value a Household carries in a world with
    /// no stage table, and both are conditions a caller tests rather than looks up.
    /// </remarks>
    public LifeStageDefinition LifeStage(byte stage)
    {
        if (stage == 0 || stage > LifeStages.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stage),
                stage,
                $"no Life Stage carries id {stage}; this Ruleset declares {LifeStages.Length}.");
        }

        return LifeStages[stage - 1];
    }

    /// <summary>
    /// The taste of a Household that has no opinion — <b>the exact middle of the axis</b>, and the
    /// value every Household carries in a world that authors none.
    /// </summary>
    /// <remarks>
    /// <b>It is load-bearing that this is a real position on the axis and not a sentinel.</b> A
    /// Household here scores every candidate dwelling identically, so placement falls through to the
    /// first-with-room accept it made before <c>adr/0027</c> shipped. ***The neutral taste is what
    /// makes the mechanism a widening of the old behaviour rather than a replacement for it***, and
    /// it is why 27 of the 30 shipped Rulesets produce the same city, State Hash for State Hash,
    /// with this code in the build.
    /// </remarks>
    public const int CentralityNeutral = 1 << (Fixed.FractionalBits - 1);

    /// <summary>The percent that <see cref="CentralityNeutral"/> is written as in a Ruleset.</summary>
    public const int CentralityNeutralPercent = 50;

    /// <summary>The rent weight a Life Stage stating none carries.</summary>
    /// <remarks>
    /// Legacy stages default to 100; stock-enabled worlds must explicitly state their weights.
    /// </remarks>
    public const int RentNeutralPercent = 100;

    /// <summary>
    /// Whether any Life Stage in this Ruleset states an opinion about centrality.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate that keeps this mechanism out of every world that did not ask for it.</b>
    /// Placement checks it once and takes the old path when it is false — ⚠ <b>and the reason is
    /// the draw count rather than the score</b>. A scored accept looks at every candidate in the
    /// budget; the old accept stops at the first with room. Running the scored loop over a city of
    /// neutral Households would produce the same <em>choice</em> and a different <em>stream
    /// position</em>, and a mechanism nobody authored would move every State Hash in the corpus.
    /// </para>
    /// <para>
    /// ⚠ <b>A base of exactly <see cref="CentralityNeutralPercent"/> with a width of zero reads as
    /// silence on purpose.</b> An author who states the neutral value explicitly gets the neutral
    /// city, which is the same city as saying nothing — there is no third state where the key is
    /// present and inert in some other way.
    /// </para>
    /// </remarks>
    public bool CentralityVaries => _centralityVaries;

    /// <summary>How heavily a Household in <paramref name="stage"/> weighs rent.</summary>
    public int RentWeight(byte stage) => stage == 0 || stage > LifeStages.Length
        ? RentNeutralPercent
        : LifeStages[stage - 1].RentWeightPercent;

    /// <summary>
    /// What staying in the city is worth to a Household in <paramref name="stage"/> against a
    /// Hinterland, in Q16.16 utility units, beyond <see cref="PlacementRuleset.StayingPut"/>.
    /// </summary>
    public int LeavingCost(byte stage) =>
        stage == 0 || stage > LifeStages.Length || Placement.RentPerUnit == 0
            ? 0
            : (int)IntegerMath.FloorDiv(
                (long)LifeStages[stage - 1].LeavingCostsRent * Fixed.One, Placement.RentPerUnit);

    /// <summary>This Ruleset with different Map Layer data, and everything else shared.</summary>
    /// <remarks>
    /// Record copy (<c>with</c>) carries every property and precomputed lookup automatically;
    /// arrays are shared because a loaded Ruleset is immutable.
    /// </remarks>
    public Ruleset WithLayers(LayerRuleset layers) => this with { Layers = layers };

    /// <summary>How many Resources are declared. Ids run <c>1..ResourceCount</c>.</summary>
    public int ResourceCount => _resources.Length;

    /// <summary>The family a Resource belongs to.</summary>
    /// <remarks>
    /// <b>Every Resource has one and the loader refuses a declaration without it</b>, so there is no
    /// <see cref="ResourceFamily.None"/> in a loaded Ruleset. Reaching it means a Ruleset was built in
    /// code rather than parsed.
    /// </remarks>
    public ResourceFamily Family(ResourceId resource) => _resources[resource.Raw - 1].Family;

    /// <summary>Whether every District opens a Pool for this Resource: a Good or a service.</summary>
    public bool IsTraded(ResourceId resource) =>
        Family(resource) is ResourceFamily.Good or ResourceFamily.Service;

    /// <summary>Whether this Resource is conserved — never created or destroyed inside the city.</summary>
    /// <remarks>
    /// Money and nothing else (<c>adr/0024</c>). Flour legitimately becomes bread; a pound never
    /// becomes anything, it only changes hands.
    /// </remarks>
    public bool IsConserved(ResourceId resource) => Family(resource) == ResourceFamily.Money;

    /// <summary>How many Rules are declared. Ids run <c>1..RuleCount</c>.</summary>
    public int RuleCount => _rules.Length;

    /// <summary>How many Building kinds are declared. Ids run <c>1..KindCount</c>.</summary>
    public int KindCount => _kinds.Length;

    /// <summary>How many Business kinds are declared. Ids run <c>1..BusinessKindCount</c>.</summary>
    public int BusinessKindCount => BusinessKinds.Length;

    /// <summary>
    /// Every Zone Rule, in declaration order — which is the order a trigger evaluates them in.
    /// </summary>
    /// <remarks>
    /// <b>A span rather than an id lookup, because a Zone Rule is never referred to by name.</b>
    /// Nothing points at one: a Bin Rule is named by an <c>on_fail</c> and a kind is named by a Rule,
    /// but a Zone Rule is only ever iterated. So it needs no id type, and giving it one would invent
    /// a reference nothing holds.
    /// <para>
    /// Declaration order is <c>02 §4.2</c>'s tie-break between two Zone Rules contending for one Lot,
    /// and it is a Ruleset-authored order rather than an incidental one — which is why it is stable
    /// here and why the *scan start within a Rule* is rotated per trigger instead.
    /// </para>
    /// </remarks>
    public ReadOnlySpan<ZoneRuleDefinition> ZoneRules => _zoneRules;

    /// <summary>
    /// One Rule, or a throw. <b>This is <c>adr/0048</c>'s drift assertion, and it is the only one.</b>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">No Rule carries that id.</exception>
    public RuleDefinition Rule(RuleId id)
    {
        if (id.IsNone || id.Raw > _rules.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(id),
                id.Raw,
                $"no Rule carries id {id.Raw}; this Ruleset declares {_rules.Length}. "
                + "adr/0048: the interpreter refuses an unknown id rather than trusting the table.");
        }

        return _rules[id.Raw - 1];
    }

    /// <summary>Whether this Ruleset declares a Building kind with that id.</summary>
    /// <remarks>
    /// <b>Asked rather than caught, and it exists so that <see cref="Kind"/> can keep throwing.</b>
    /// An undeclared kind reaching <see cref="BinsOf"/> is <c>adr/0048</c>'s two-sided drift check
    /// firing — the loader refuses an unknown <em>name</em> and the interpreter refuses an unknown
    /// <em>id</em> — and weakening it to an empty span would delete the check to serve one caller.
    /// <para>
    /// The one caller that legitimately needs to ask is Building creation, because a Building of an
    /// undeclared kind is a <em>representable situation the corpus already names</em>: <c>02 §4.3</c>
    /// says a reload marks Buildings whose kind no longer exists <b>derelict rather than deleted</b>.
    /// The commonest instance is the whole of Phase 1 so far — a world running on
    /// <see cref="Empty"/>, where no kind is declared and every Building is unfitted.
    /// </para>
    /// </remarks>
    public bool Declares(byte kind) => kind != 0 && kind <= _kinds.Length;

    /// <summary>Whether this Ruleset declares a Business kind with this id.</summary>
    /// <remarks>
    /// <b>The Business half of <see cref="Declares"/>, and derelict means the same thing here.</b> A
    /// Business whose trade a reloaded Ruleset no longer names keeps its row and its balance — the
    /// money is conserved either way (<c>adr/0024</c>) — and reads as a trade nobody declared, exactly
    /// as <c>02 §4.3</c> has a Building do.
    /// </remarks>
    public bool DeclaresBusiness(byte kind) => kind != 0 && kind <= BusinessKindCount;

    /// <summary>Which Need a Building of this kind is attended for; <c>None</c> if it is not one.</summary>
    /// <remarks>
    /// <b>Total over undeclared kinds rather than throwing</b>, which is <see cref="NeedOf"/>'s
    /// polarity and <c>02 §4.3</c>'s: a Building whose kind a reloaded Ruleset no longer names is
    /// derelict, and a derelict school is a Building nobody can attend rather than a load failure.
    /// </remarks>
    public Need ServedBy(byte kind) => Declares(kind) ? Kind(kind).Serves : Need.None;

    /// <summary>Whether a service kind hosts this trade, so the treasury rather than a founder funds it.</summary>
    public bool IsServiceTrade(byte trade) =>
        trade < _isServiceTrade.Length && _isServiceTrade[trade];

    /// <summary>Whether any declared kind is attended for this Need.</summary>
    /// <remarks>
    /// <b>Asked once at a sweep's front door and not per Household.</b> A city whose Ruleset declares
    /// no school cannot fail a school run — there is no occasion to fail — so
    /// <c>ServiceEngine</c> must be silent rather than degrading everybody, which is the
    /// difference between <em>the city has no schools</em> and <em>the city's schools are
    /// unreachable</em>. ⚠ <b>It walks the kinds and is not cached</b>: the array is short, this runs
    /// once a Day, and a cached flag would be derived state with a rebuild nobody wrote.
    /// </remarks>
    public bool ServesAny(Need need)
    {
        if (need == Need.None)
        {
            return false;
        }

        for (int i = 0; i < _kinds.Length; i++)
        {
            if (_kinds[i].Serves == need)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One Building kind, or a throw.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No kind carries that id.</exception>
    public KindDefinition Kind(byte kind)
    {
        if (kind == 0 || kind > _kinds.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                $"no Building kind carries id {kind}; this Ruleset declares {_kinds.Length}.");
        }

        return _kinds[kind - 1];
    }

    /// <summary>What the Rule spends, per application.</summary>
    public ReadOnlySpan<Term> Inputs(RuleId id) => Slice(_inputs, Rule(id).InputFirst, Rule(id).InputCount);

    /// <summary>What the Rule produces into Bins, per application.</summary>
    public ReadOnlySpan<Term> Outputs(RuleId id) =>
        Slice(_outputs, Rule(id).OutputFirst, Rule(id).OutputCount);

    /// <summary>What the Rule writes to Map Layers, per application. Cannot fail.</summary>
    public ReadOnlySpan<MapEmission> Emissions(RuleId id) =>
        Slice(_emissions, Rule(id).EmissionFirst, Rule(id).EmissionCount);

    /// <summary>The Bins a Building of this kind is given when it is built.</summary>
    public ReadOnlySpan<BinDeclaration> BinsOf(byte kind) =>
        Slice(_bins, Kind(kind).BinFirst, Kind(kind).BinCount);

    /// <summary>The Rules a Building of this kind runs.</summary>
    public ReadOnlySpan<RuleId> RulesOf(byte kind) =>
        Slice(_kindRules, Kind(kind).RuleFirst, Kind(kind).RuleCount);

    private static ReadOnlySpan<T> Slice<T>(T[] all, int first, int count) =>
        all.AsSpan(first, count);
}
