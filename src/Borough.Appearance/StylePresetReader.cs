using System.Globalization;
using Borough.Core.Space;
using Borough.Core.Entities;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace Borough.Appearance;

/// <summary>One problem found in a Style Preset, located in its source file.</summary>
public sealed record AppearanceDiagnostic(string File, int Line, string Message)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{File}:{Line}: {Message}");
}

/// <summary>A preset read from its directory, or the errors that refused it.</summary>
public sealed record StylePresetResult(StylePreset? Preset, IReadOnlyList<AppearanceDiagnostic> Errors);

/// <summary>
/// Reads and checks a Style Preset directory. Every <c>*.toml</c> file in it is read in ordinal name
/// order; exactly one declares <c>[preset]</c>, and any may declare <c>[[family]]</c> tables.
/// </summary>
/// <remarks>
/// The reader walks Tomlyn's syntax tree rather than a model so that every refusal carries a line,
/// as <c>RulesetLoader</c> does. It refuses unknown keys rather than ignoring them.
/// </remarks>
public static class StylePresetReader
{
    private static readonly Dictionary<string, BlockPattern> PatternNames = new()
    {
        ["detached"] = BlockPattern.Detached,
        ["perimeter"] = BlockPattern.Perimeter,
        ["back-to-back"] = BlockPattern.BackToBack,
        ["courtyard"] = BlockPattern.Courtyard,
        ["slab"] = BlockPattern.Slab,
        ["tower"] = BlockPattern.Tower,
        ["car-park-centre"] = BlockPattern.CarParkCentre,
        ["shop-house-parade"] = BlockPattern.ShopHouseParade,
        ["supermarket"] = BlockPattern.Supermarket,
        ["decked-supermarket"] = BlockPattern.DeckedSupermarket,
        ["high-street-block"] = BlockPattern.HighStreetBlock,
        ["pad-site"] = BlockPattern.PadSite,
        ["sales-yard"] = BlockPattern.SalesYard,
        ["precinct"] = BlockPattern.Precinct,
        ["gallery-precinct"] = BlockPattern.GalleryPrecinct,
        ["market-hall"] = BlockPattern.MarketHall,
    };

    private static readonly Dictionary<string, ParkingForm> ParkingNames = new()
    {
        ["none"] = ParkingForm.None,
        ["surface"] = ParkingForm.Surface,
        ["deck"] = ParkingForm.Deck,
    };

    private static readonly Dictionary<string, ushort> ZoneNames = new()
    {
        ["housing"] = LotTable.Housing,
        ["trade"] = LotTable.Trade,
    };

    private static readonly string[] Rows = ["street_ground", "street_upper", "back_ground", "back_upper", "side_ground", "side_upper"];

    private static readonly Dictionary<string, BayKind> BayNames = new()
    {
        ["blank"] = BayKind.Blank,
        ["window"] = BayKind.Window,
        ["shop"] = BayKind.Shop,
        ["entry"] = BayKind.Entry,
        ["door"] = BayKind.Door,
        ["roller"] = BayKind.Roller,
        ["stair"] = BayKind.Stair,
        ["hall"] = BayKind.Hall,
        ["balcony"] = BayKind.Balcony,
    };

    private static readonly Dictionary<string, BayKind> SizedOpenings = new()
    {
        ["window"] = BayKind.Window,
        ["door"] = BayKind.Door,
        ["stair"] = BayKind.Stair,
        ["shop"] = BayKind.Shop,
        ["roller"] = BayKind.Roller,
        ["balcony"] = BayKind.Balcony,
    };

    private static readonly string[] Conditions = ["storeys", "frontage_metres", "depth_metres", "raised_day", "patterns", "zones", "units", "anchored", "parking", "corner"];

    private static readonly string[] LowRiseBodyKeys =
    [
        "bay_metres", .. Rows, "openings", "gable_degrees", "chimney", "steps", "pilasters", "party_line", "shopfront",
        "panels", "rooflights", "receiving_canopy", "plant", "vents", "roof_hatch", "parapet_metres", "terrace", "apartment", "workshop", "pitch_degrees",
        "facade_rule", "roof_rule",
    ];

    internal static IReadOnlyList<string> BlockOnlyBodyKeys => LowRiseBodyKeys;

    private static readonly string[] MidriseBodyKeys = ["module_metres", "street_openings", "shops", "attic", "galleries"];
    private static readonly string[] MansionYardKeys = ["yard_metres", "shallow_yard_metres", "least_house_metres"];

    internal static IReadOnlyList<string> MidriseOnlyBodyKeys => MidriseBodyKeys;

    public static StylePresetResult Read(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var errors = new List<AppearanceDiagnostic>();
        if (!Directory.Exists(directory))
        {
            errors.Add(new AppearanceDiagnostic(directory, 0, "no such Style Preset directory."));
            return new StylePresetResult(null, errors);
        }

        string[] files = Directory.GetFiles(directory, "*.toml");
        Array.Sort(files, StringComparer.Ordinal);
        return Read(files.Select(f => (f, File.ReadAllText(f))));
    }

    private sealed record PaletteDef(string Id, string File, int Line, List<PaintScheme> Schemes);

    private sealed record FacadeRuleDef(
        string Id,
        string File,
        int Line,
        float? BayMetres,
        Dictionary<BayKind, OpeningSize> Openings,
        BayRow? StreetGround,
        BayRow? StreetUpper,
        BayRow? BackGround,
        BayRow? BackUpper,
        BayRow? SideGround,
        BayRow? SideUpper,
        bool? Pilasters,
        bool? Steps,
        bool? PartyLine,
        bool? Shopfront,
        bool? Panels,
        bool? ReceivingCanopy);

    private sealed record RoofRuleDef(
        string Id,
        string File,
        int Line,
        float? ParapetMetres,
        float? GableDegrees,
        Bounds? PitchDegrees,
        bool? Chimney,
        long? Plant,
        long? Vents,
        bool? RoofHatch,
        bool? Rooflights);

    private sealed record GroupDef(GroupRule Rule, string File, int Line);

    public static StylePresetResult Read(IEnumerable<(string File, string Text)> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var errors = new List<AppearanceDiagnostic>();
        var parsed = new List<(string File, DocumentSyntax Document)>();
        var palettes = new Dictionary<string, PaletteDef>(StringComparer.Ordinal);
        var facadeRules = new Dictionary<string, FacadeRuleDef>(StringComparer.Ordinal);
        var roofRules = new Dictionary<string, RoofRuleDef>(StringComparer.Ordinal);
        var groups = new Dictionary<string, GroupDef>(StringComparer.Ordinal);
        var groupList = new List<GroupRule>();
        var families = new List<AppearanceFamily>();
        (string Name, int EraDays, BlockPattern[] Attached, HouseRuns? Runs, Bounds? Terraces, Bounds? ApartmentRuns, Bounds? ShopRuns, Bounds? WorkshopRuns, SpatialCoherence? Coherence)? preset = null;
        string? presetAt = null;

        foreach ((string file, string text) in sources)
        {
            DocumentSyntax document = SyntaxParser.Parse(text, file, validate: true);
            foreach (DiagnosticMessage message in document.Diagnostics)
            {
                errors.Add(new AppearanceDiagnostic(file, message.Span.Start.Line + 1, message.Message));
            }

            if (document.HasErrors) continue;

            foreach (KeyValueSyntax loose in document.KeyValues)
            {
                errors.Add(new AppearanceDiagnostic(file, LineOf(loose), $"'{NameOf(loose.Key)}' must sit inside [preset], [[palette]], [[facade_rule]], [[roof_rule]], [[group]] or [[family]]."));
            }

            parsed.Add((file, document));
        }

        // Pass 1: read [preset] and all reusable definitions so references work in any file order.
        foreach ((string file, DocumentSyntax document) in parsed)
        {
            PaletteDef? lastPalette = null;
            bool lastPaletteRefused = false;
            foreach (TableSyntaxBase table in document.Tables)
            {
                var reading = new Reading(file, table, errors);
                switch (NameOf(table.Name), table is TableArraySyntax)
                {
                    case ("preset", false):
                        lastPalette = null;
                        lastPaletteRefused = false;
                        if (presetAt is not null)
                        {
                            reading.Refuse(LineOf(table), $"[preset] is already declared at {presetAt}.");
                            break;
                        }

                        presetAt = $"{file}:{LineOf(table)}";
                        preset = reading.Preset();
                        break;

                    case ("palette", true):
                        string? paletteId = reading.PaletteHeader();
                        lastPaletteRefused = paletteId is null;
                        if (paletteId is not null)
                        {
                            var def = new PaletteDef(paletteId, file, LineOf(table), []);
                            if (!palettes.TryAdd(paletteId, def))
                            {
                                PaletteDef first = palettes[paletteId];
                                reading.Refuse(LineOf(table), $"palette id '{paletteId}' is already declared at {first.File}:{first.Line}.");
                                lastPalette = null;
                                lastPaletteRefused = true;
                            }
                            else
                            {
                                lastPalette = def;
                            }
                        }
                        else
                        {
                            lastPalette = null;
                        }

                        break;

                    case ("palette.scheme", true):
                        PaintScheme? paletteScheme = reading.Scheme();
                        if (lastPalette is null)
                        {
                            if (!lastPaletteRefused) reading.Refuse(LineOf(table), "[[palette.scheme]] must follow the [[palette]] it belongs to.");
                        }
                        else if (paletteScheme is not null)
                        {
                            lastPalette.Schemes.Add(paletteScheme);
                        }

                        break;

                    case ("facade_rule", true):
                        lastPalette = null;
                        lastPaletteRefused = false;
                        if (reading.FacadeRule() is { } fRule)
                        {
                            if (!facadeRules.TryAdd(fRule.Id, fRule))
                            {
                                FacadeRuleDef first = facadeRules[fRule.Id];
                                reading.Refuse(LineOf(table), $"facade_rule id '{fRule.Id}' is already declared at {first.File}:{first.Line}.");
                            }
                        }

                        break;

                    case ("roof_rule", true):
                        lastPalette = null;
                        lastPaletteRefused = false;
                        if (reading.RoofRule() is { } rRule)
                        {
                            if (!roofRules.TryAdd(rRule.Id, rRule))
                            {
                                RoofRuleDef first = roofRules[rRule.Id];
                                reading.Refuse(LineOf(table), $"roof_rule id '{rRule.Id}' is already declared at {first.File}:{first.Line}.");
                            }
                        }

                        break;

                    case ("group", true):
                        lastPalette = null;
                        lastPaletteRefused = false;
                        if (reading.Group() is { } gRule)
                        {
                            if (!groups.TryAdd(gRule.Id, new GroupDef(gRule, file, LineOf(table))))
                            {
                                GroupDef first = groups[gRule.Id];
                                reading.Refuse(LineOf(table), $"group id '{gRule.Id}' is already declared at {first.File}:{first.Line}.");
                            }
                            else
                            {
                                groupList.Add(gRule);
                            }
                        }

                        break;

                    case ("family", true):
                    case ("family.body", false):
                    case ("family.paint", true):
                        lastPalette = null;
                        lastPaletteRefused = false;
                        break;

                    default:
                        lastPalette = null;
                        lastPaletteRefused = false;
                        reading.Refuse(LineOf(table), $"unknown section '{NameOf(table.Name)}'. Expected [preset], [[palette]], [[palette.scheme]], [[facade_rule]], [[roof_rule]], [[group]], [[family]], [family.body] or [[family.paint]].");
                        break;
                }
            }
        }

        foreach (PaletteDef def in palettes.Values)
        {
            if (def.Schemes.Count == 0)
            {
                errors.Add(new AppearanceDiagnostic(def.File, def.Line, $"palette '{def.Id}' must declare at least one [[palette.scheme]]."));
            }
        }

        // Pass 2: read [[family]], [family.body] and [[family.paint]], resolving named references.
        foreach ((string file, DocumentSyntax document) in parsed)
        {
            int? lastFamily = null;
            bool lastFamilyRefused = false;
            foreach (TableSyntaxBase table in document.Tables)
            {
                var reading = new Reading(file, table, errors);
                switch (NameOf(table.Name), table is TableArraySyntax)
                {
                    case ("family", true):
                        AppearanceFamily? family = reading.Family(palettes, groups);
                        lastFamilyRefused = family is null;
                        lastFamily = family is null ? null : families.Count;
                        if (family is not null) families.Add(family);
                        break;

                    case ("family.body", false):
                        FamilyBody? body = reading.Body(facadeRules, roofRules);
                        if (lastFamily is not { } owner)
                        {
                            if (!lastFamilyRefused) reading.Refuse(LineOf(table), "[family.body] must follow the [[family]] it builds.");
                        }
                        else if (families[owner].Body is not null)
                        {
                            reading.Refuse(LineOf(table), $"family '{families[owner].Id}' already has a body.");
                        }
                        else if (families[owner].Fallback)
                        {
                            reading.Refuse(LineOf(table), $"fallback family '{families[owner].Id}' draws the massing and takes no body.");
                        }
                        else if (body is { House.Variant: HouseVariant.Villa }
                            && families[owner].FrontageMetres is not { Low: >= (long)FamilyBodyBuilder.VillaLeastFrontage })
                        {
                            reading.Refuse(LineOf(table),
                                $"family '{families[owner].Id}' builds a villa, so its 'frontage_metres' must start at {FamilyBodyBuilder.VillaLeastFrontage} or more.");
                        }
                        else if (body is not null)
                        {
                            families[owner] = families[owner] with { Body = body };
                        }

                        break;

                    case ("family.paint", true):
                        PaintScheme? scheme = reading.Scheme();
                        if (lastFamily is not { } painted)
                        {
                            if (!lastFamilyRefused) reading.Refuse(LineOf(table), "[[family.paint]] must follow the [[family]] it paints.");
                        }
                        else if (families[painted].Fallback)
                        {
                            reading.Refuse(LineOf(table), $"fallback family '{families[painted].Id}' draws the massing and takes no paint.");
                        }
                        else if (scheme is not null)
                        {
                            families[painted] = families[painted] with { Paints = [.. families[painted].Paints ?? [], scheme] };
                        }

                        break;
                }
            }
        }

        if (presetAt is null && errors.Count == 0)
        {
            errors.Add(new AppearanceDiagnostic("(preset)", 0, "no file declares [preset]."));
        }

        CheckFamilies(families, errors);
        return errors.Count > 0 || preset is not { } found
            ? new StylePresetResult(null, errors)
            : new StylePresetResult(new StylePreset(found.Name, found.EraDays, found.Attached, [.. families], found.Runs, found.Terraces, found.ApartmentRuns, found.ShopRuns, found.WorkshopRuns, found.Coherence, groupList.Count > 0 ? groupList : null), errors);
    }

    /// <summary>
    /// Warnings for one Ruleset: kinds the Ruleset declares that have no fallback family, and kinds a
    /// family names that the Ruleset does not declare. A preset serves many Rulesets, so neither refuses.
    /// </summary>
    public static IReadOnlyList<AppearanceDiagnostic> CheckAgainst(StylePreset preset, IReadOnlyCollection<string> kinds)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(kinds);
        var warnings = new List<AppearanceDiagnostic>();
        foreach (string kind in kinds)
        {
            if (!Array.Exists(preset.Families, f => f.Fallback && Array.IndexOf(f.Kinds, kind) >= 0))
            {
                warnings.Add(new AppearanceDiagnostic("(ruleset)", 0, $"kind '{kind}' has no fallback family."));
            }
        }

        foreach (AppearanceFamily family in preset.Families)
        {
            string[] absent = [.. family.Kinds.Where(k => !kinds.Contains(k))];
            if (absent.Length == 0) continue;
            warnings.Add(new AppearanceDiagnostic(family.File, family.Line,
                $"family '{family.Id}' names kinds this Ruleset does not declare: {string.Join(", ", absent.Select(k => $"'{k}'"))}."));
        }

        return warnings;
    }

    private static void CheckFamilies(List<AppearanceFamily> families, List<AppearanceDiagnostic> errors)
    {
        var ids = new Dictionary<string, AppearanceFamily>(StringComparer.Ordinal);
        var fallbacks = new Dictionary<string, AppearanceFamily>(StringComparer.Ordinal);
        foreach (AppearanceFamily family in families)
        {
            if (!ids.TryAdd(family.Id, family))
            {
                AppearanceFamily first = ids[family.Id];
                errors.Add(new AppearanceDiagnostic(family.File, family.Line,
                    $"family id '{family.Id}' is already declared at {first.File}:{first.Line}."));
            }

            if (family.Paints is not null && family.Body is null)
            {
                errors.Add(new AppearanceDiagnostic(family.File, family.Line,
                    $"family '{family.Id}' has paint but no [family.body] to paint."));
            }

            if (!family.Fallback) continue;
            foreach (string kind in family.Kinds)
            {
                if (!fallbacks.TryAdd(kind, family))
                {
                    AppearanceFamily first = fallbacks[kind];
                    errors.Add(new AppearanceDiagnostic(family.File, family.Line,
                        $"kind '{kind}' already has fallback '{first.Id}' at {first.File}:{first.Line}."));
                }
            }
        }
    }

    private static int LineOf(SyntaxNode node) => node.Span.Start.Line + 1;

    private static string NameOf(KeySyntax? key) =>
        key is null ? string.Empty : string.Join('.', new[] { key.Key }.Concat(key.DotKeys.Select(d => d.Key)).Select(PartOf));

    private static string PartOf(BareKeyOrStringValueSyntax? part) => part switch
    {
        BareKeySyntax bare => bare.Key?.Text ?? string.Empty,
        StringValueSyntax quoted => quoted.Value ?? string.Empty,
        _ => string.Empty,
    };

    private sealed class Reading(string file, TableSyntaxBase table, List<AppearanceDiagnostic> errors)
    {
        private readonly Dictionary<string, KeyValueSyntax> _keys = new(StringComparer.Ordinal);

        public void Refuse(int line, string message) => errors.Add(new AppearanceDiagnostic(file, line, message));

        public (string, int, BlockPattern[], HouseRuns?, Bounds?, Bounds?, Bounds?, Bounds?, SpatialCoherence?)? Preset()
        {
            int before = errors.Count;
            Collect(["name", "era_days", "attached", "runs", "run_houses", "terrace_houses", "apartment_lots", "shop_lots", "workshop_lots", "coherence"]);
            string? name = Text("name", required: true);
            long? era = Integer("era_days", required: true, least: 1);
            BlockPattern[] attached = Names("attached", PatternNames) ?? [];
            HouseRuns? runs = Runs();
            Bounds? terraces = Range("terrace_houses");
            if (terraces is { Low: < 1 }) Refuse(LineOf(_keys["terrace_houses"]), "'terrace_houses' must be [low, high], with low at least 1.");
            if (terraces is not null && attached.Length == 0) Refuse(LineOf(_keys["terrace_houses"]), "'terrace_houses' needs 'attached' patterns to split into terraces.");
            Bounds? apartments = Range("apartment_lots");
            if (apartments is { Low: < 1 }) Refuse(LineOf(_keys["apartment_lots"]), "'apartment_lots' must be [low, high], with low at least 1.");
            Bounds? shops = Range("shop_lots");
            if (shops is { Low: < 1 }) Refuse(LineOf(_keys["shop_lots"]), "'shop_lots' must be [low, high], with low at least 1.");
            Bounds? workshops = Range("workshop_lots");
            if (workshops is { Low: < 1 }) Refuse(LineOf(_keys["workshop_lots"]), "'workshop_lots' must be [low, high], with low at least 1.");
            SpatialCoherence? coherence = Coherence();
            return errors.Count > before || name is null || era is null ? null : (name, (int)era, attached, runs, terraces, apartments, shops, workshops, coherence);
        }

        private SpatialCoherence? Coherence()
        {
            switch (Value("coherence", required: false))
            {
                case null:
                    return null;
                case InlineTableSyntax inline:
                    long? cellMetres = null;
                    float familyBias = 0f;
                    float paletteBias = 0f;
                    foreach (KeyValueSyntax pair in inline.Items.Select(i => i.KeyValue).OfType<KeyValueSyntax>())
                    {
                        string key = NameOf(pair.Key);
                        switch (key)
                        {
                            case "cell_metres":
                                if (pair.Value is IntegerValueSyntax { Value: >= 32 } cm) cellMetres = cm.Value;
                                else Refuse(LineOf(pair), "'coherence.cell_metres' must be a whole number of at least 32 metres.");
                                break;
                            case "family_bias":
                                if (Number(pair.Value) is { } fb && fb >= 0f && fb <= 8f) familyBias = fb;
                                else Refuse(LineOf(pair), "'coherence.family_bias' must be a number between 0 and 8.");
                                break;
                            case "palette_bias":
                                if (Number(pair.Value) is { } pb && pb >= 0f && pb <= 8f) paletteBias = pb;
                                else Refuse(LineOf(pair), "'coherence.palette_bias' must be a number between 0 and 8.");
                                break;
                            default:
                                Refuse(LineOf(pair), $"'coherence.{key}' is not a coherence setting. Expected cell_metres, family_bias or palette_bias.");
                                break;
                        }
                    }

                    if (cellMetres is null)
                    {
                        Refuse(LineOf(_keys["coherence"]), "'coherence' requires 'cell_metres' (at least 32).");
                        return null;
                    }

                    return new SpatialCoherence((int)cellMetres, familyBias, paletteBias);
                default:
                    Refuse(LineOf(_keys["coherence"]), "'coherence' must be an inline table of cell_metres, family_bias and palette_bias.");
                    return null;
            }
        }

        public string? PaletteHeader()
        {
            int before = errors.Count;
            Collect(["id"]);
            string? id = Text("id", required: true);
            return errors.Count > before ? null : id;
        }

        public FacadeRuleDef? FacadeRule()
        {
            int before = errors.Count;
            Collect(["id", "bay_metres", "openings", .. Rows, "pilasters", "steps", "party_line", "shopfront", "panels", "receiving_canopy"]);
            string? id = Text("id", required: true);
            float? bay = Metres("bay_metres", required: false, least: 1f);
            Dictionary<BayKind, OpeningSize> openings = Openings("openings");
            BayRow? streetGround = _keys.ContainsKey("street_ground") ? Row("street_ground") : null;
            BayRow? streetUpper = _keys.ContainsKey("street_upper") ? Row("street_upper") : null;
            BayRow? backGround = _keys.ContainsKey("back_ground") ? Row("back_ground") : null;
            BayRow? backUpper = _keys.ContainsKey("back_upper") ? Row("back_upper") : null;
            BayRow? sideGround = _keys.ContainsKey("side_ground") ? Row("side_ground") : null;
            BayRow? sideUpper = _keys.ContainsKey("side_upper") ? Row("side_upper") : null;
            bool? pilasters = Boolean("pilasters");
            bool? steps = Boolean("steps");
            bool? partyLine = Boolean("party_line");
            bool? shopfront = Boolean("shopfront");
            bool? panels = Boolean("panels");
            bool? receiving = Boolean("receiving_canopy");
            return errors.Count > before || id is null
                ? null
                : new FacadeRuleDef(id, file, LineOf(table), bay, openings, streetGround, streetUpper, backGround, backUpper, sideGround, sideUpper,
                    pilasters, steps, partyLine, shopfront, panels, receiving);
        }

        public RoofRuleDef? RoofRule()
        {
            int before = errors.Count;
            Collect(["id", "parapet_metres", "gable_degrees", "pitch_degrees", "chimney", "plant", "vents", "roof_hatch", "rooflights"]);
            string? id = Text("id", required: true);
            float? parapet = Metres("parapet_metres", required: false, least: 0f);
            float? gable = Metres("gable_degrees", required: false, least: 18f, unit: "degrees");
            Bounds? pitch = Range("pitch_degrees");
            if (pitch is { Low: < 5 } or { High: > 45 })
            {
                Refuse(LineOf(_keys["pitch_degrees"]), "'pitch_degrees' must lie within 5 to 45 degrees.");
            }

            if (gable > 0f && parapet > 0f)
            {
                Refuse(LineOf(_keys["gable_degrees"]), "a roof_rule takes 'gable_degrees' or 'parapet_metres', not both.");
            }

            bool? chimney = Boolean("chimney");
            long? plant = Integer("plant", required: false, least: 0);
            long? vents = Integer("vents", required: false, least: 0);
            bool? hatch = Boolean("roof_hatch");
            bool? rooflights = Boolean("rooflights");
            return errors.Count > before || id is null
                ? null
                : new RoofRuleDef(id, file, LineOf(table), parapet, gable, pitch, chimney, plant, vents, hatch, rooflights);
        }

        public GroupRule? Group()
        {
            int before = errors.Count;
            Collect(["id", "lots", "by_era", "attached_only", "pool_by_form", "avoid_neighbor_repeat"]);
            string? id = Text("id", required: true);
            Bounds? lots = Range("lots");
            if (lots is not { Low: >= 1 })
            {
                Refuse(_keys.TryGetValue("lots", out KeyValueSyntax? l) ? LineOf(l) : LineOf(table), "'lots' is required as [low, high], with low at least 1.");
            }

            bool byEra = Boolean("by_era") ?? false;
            bool attachedOnly = Boolean("attached_only") ?? false;
            bool poolByForm = Boolean("pool_by_form") ?? true;
            bool avoidRepeat = Boolean("avoid_neighbor_repeat") ?? true;
            return errors.Count > before || id is null || lots is not { } span
                ? null
                : new GroupRule(id, span, byEra, attachedOnly, poolByForm, avoidRepeat);
        }

        private HouseRuns? Runs()
        {
            Bounds? houses = Range("run_houses");
            switch (Value("runs", required: false))
            {
                case null:
                    if (houses is not null) Refuse(LineOf(_keys["run_houses"]), "'run_houses' needs 'runs'.");
                    return null;
                case InlineTableSyntax table:
                    var weights = new Dictionary<string, long>(StringComparer.Ordinal);
                    foreach (KeyValueSyntax pair in table.Items.Select(i => i.KeyValue).OfType<KeyValueSyntax>())
                    {
                        string share = NameOf(pair.Key);
                        if (share is not ("alone" or "matched" or "copies"))
                        {
                            Refuse(LineOf(pair), $"'runs.{share}' is not a run. Expected alone, matched or copies.");
                        }
                        else if (pair.Value is IntegerValueSyntax { Value: >= 0 } weight)
                        {
                            weights[share] = weight.Value;
                        }
                        else
                        {
                            Refuse(LineOf(pair), $"'runs.{share}' must be a whole number of at least 0.");
                        }
                    }

                    long alone = weights.GetValueOrDefault("alone");
                    long matched = weights.GetValueOrDefault("matched");
                    long copies = weights.GetValueOrDefault("copies");
                    if (alone + matched + copies <= 0)
                    {
                        Refuse(LineOf(_keys["runs"]), "'runs' must give at least one run a weight above 0.");
                        return null;
                    }

                    if (houses is not { Low: >= 1 } span)
                    {
                        Refuse(LineOf(_keys["runs"]), "'runs' needs 'run_houses' = [low, high], with low at least 1.");
                        return null;
                    }

                    return new HouseRuns((int)alone, (int)matched, (int)copies, span);
                default:
                    Refuse(LineOf(_keys["runs"]), "'runs' must be an inline table of alone, matched and copies weights.");
                    return null;
            }
        }

        public AppearanceFamily? Family(Dictionary<string, PaletteDef> palettes, Dictionary<string, GroupDef> groups)
        {
            int before = errors.Count;
            Collect(["id", "kinds", "weight", "fallback", "model", "palette", "group", .. Conditions]);
            string? id = Text("id", required: true);
            string[]? kinds = Strings("kinds", required: true);
            long weight = Integer("weight", required: false, least: 1) ?? 1;
            bool fallback = Boolean("fallback") ?? false;
            string? model = Text("model", required: false);
            string? paletteId = Text("palette", required: false);
            string? groupId = Text("group", required: false);
            Bounds? storeys = Range("storeys");
            Bounds? frontage = Range("frontage_metres");
            Bounds? depth = Range("depth_metres");
            Bounds? raised = Range("raised_day");
            BlockPattern[]? patterns = Names("patterns", PatternNames);
            ushort[]? zones = Names("zones", ZoneNames);
            Bounds? units = Range("units");
            bool? anchored = Boolean("anchored");
            ParkingForm[]? parking = Names("parking", ParkingNames);
            bool? corner = Boolean("corner");

            PaintScheme[]? initialPaints = null;
            if (paletteId is not null)
            {
                if (fallback)
                {
                    Refuse(LineOf(_keys["palette"]), $"fallback family '{id}' draws the massing and takes no 'palette'.");
                }
                else if (palettes.TryGetValue(paletteId, out PaletteDef? foundPalette))
                {
                    initialPaints = [.. foundPalette.Schemes];
                }
                else
                {
                    Refuse(LineOf(_keys["palette"]), $"unknown palette '{paletteId}'.");
                }
            }

            if (groupId is not null)
            {
                if (fallback)
                {
                    Refuse(LineOf(_keys["group"]), $"fallback family '{id}' takes no 'group'.");
                }
                else if (!groups.ContainsKey(groupId))
                {
                    Refuse(LineOf(_keys["group"]), $"unknown group '{groupId}'.");
                }
            }

            if (fallback)
            {
                foreach (string condition in Conditions.Where(_keys.ContainsKey))
                {
                    Refuse(LineOf(_keys[condition]), $"a fallback family admits every Building of its kinds, so it takes no '{condition}'.");
                }
            }

            if (kinds is not null)
            {
                foreach (IGrouping<string, string> repeat in kinds.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1))
                {
                    Refuse(LineOf(_keys["kinds"]), $"kind '{repeat.Key}' is listed twice.");
                }
            }

            if (errors.Count > before || id is null || kinds is null) return null;
            return new AppearanceFamily(id, file, LineOf(table), kinds, (int)weight, fallback, model,
                storeys, frontage, depth, raised, patterns, (ushort)(zones?.Aggregate(0, (a, z) => a | z) ?? 0),
                Paints: initialPaints, Units: units, Anchored: anchored, Parking: parking, Corner: corner, Group: groupId);
        }

        private static readonly string[] ComposedBodyKeys =
        [
            "plan", "plans", "roof", "roofs", "facade", "facades", "corner", "corners",
            "rhythm", "rhythms", "cladding_split", "variant_pool",
            "articulation_metres", "ground_shops", "balconies", "clerestory", "industrial",
        ];

        private static readonly Dictionary<string, PlanForm> PlanNames = new()
        {
            ["block"] = PlanForm.Block,
            ["forecourt"] = PlanForm.Forecourt,
            ["bay-projection"] = PlanForm.BayProjection,
            ["setback-top"] = PlanForm.SetbackTop,
            ["l-shape"] = PlanForm.LShape,
            ["stepped-terrace"] = PlanForm.SteppedTerrace,
            ["perimeter-ring"] = PlanForm.PerimeterRing,
            ["podium-tower"] = PlanForm.PodiumTower,
            ["recessed-porch"] = PlanForm.RecessedPorch,
            ["rear-outshot"] = PlanForm.RearOutshot,
            ["side-wing"] = PlanForm.SideWing,
            ["staggered-row"] = PlanForm.StaggeredRow,
            ["deep-outrigger"] = PlanForm.DeepOutrigger,
        };

        private static readonly Dictionary<string, ComposedRoof> RoofNames = new()
        {
            ["flat-parapet"] = ComposedRoof.FlatParapet,
            ["side-gable"] = ComposedRoof.SideGable,
            ["front-gable"] = ComposedRoof.FrontGable,
            ["hipped"] = ComposedRoof.Hipped,
            ["mansard"] = ComposedRoof.Mansard,
            ["mono-pitch"] = ComposedRoof.MonoPitch,
            ["butterfly"] = ComposedRoof.Butterfly,
            ["sawtooth"] = ComposedRoof.Sawtooth,
            ["setback-attic"] = ComposedRoof.SetbackAttic,
            ["half-hip"] = ComposedRoof.HalfHip,
            ["gambrel"] = ComposedRoof.Gambrel,
            ["saltbox"] = ComposedRoof.Saltbox,
        };

        private static readonly Dictionary<string, FacadeStyle> FacadeNames = new()
        {
            ["punched-bay"] = FacadeStyle.PunchedBay,
            ["ribbon-band"] = FacadeStyle.RibbonBand,
            ["grid-frame"] = FacadeStyle.GridFrame,
            ["shopfront-base"] = FacadeStyle.ShopfrontBase,
            ["timber-batten"] = FacadeStyle.TimberBatten,
            ["articulated-brick"] = FacadeStyle.ArticulatedBrick,
        };

        private static readonly Dictionary<string, CornerForm> CornerNames = new()
        {
            ["square"] = CornerForm.Square,
            ["splay"] = CornerForm.Splay,
            ["rounded"] = CornerForm.Rounded,
            ["cantilever-balcony"] = CornerForm.CantileverBalcony,
            ["turret"] = CornerForm.Turret,
        };

        private static readonly Dictionary<string, FacadeRhythm> RhythmNames = new()
        {
            ["symmetric"] = FacadeRhythm.Symmetric,
            ["asymmetric-left"] = FacadeRhythm.AsymmetricLeft,
            ["asymmetric-right"] = FacadeRhythm.AsymmetricRight,
            ["wide-glazing"] = FacadeRhythm.WideGlazing,
        };

        public FamilyBody? Body(Dictionary<string, FacadeRuleDef> facadeRules, Dictionary<string, RoofRuleDef> roofRules)
        {
            int before = errors.Count;
            Collect(["library", "shape", "variant", "tile_metres", "materials", "bay_metres", "parapet_metres", "pilasters", "plant", "roof_hatch", "vents", "openings", "gable_degrees", "chimney", "steps", "party_line", "shopfront", "panels", "rooflights", "receiving_canopy", "terrace", "apartment", "workshop", "pitch_degrees", "facade_rule", "roof_rule", "wide", .. ComposedBodyKeys, .. MansionYardKeys, .. MidriseBodyKeys, .. Rows]);
            string? library = Text("library", required: true);
            Dictionary<string, (float, float)> tiles = Tiles("tile_metres");
            Dictionary<string, string> materials = Materials("materials");
            string? authoredShape = Text("shape", required: false);
            string shape = authoredShape ?? (_keys.ContainsKey("shape") ? string.Empty : "block");
            bool towerShape = shape == "tower";
            bool midriseShape = shape == "midrise";
            bool blockShape = shape == "block";
            bool houseShape = shape == "house";
            bool shopShape = shape == "shop";
            bool workshopShape = shape == "workshop";
            bool composedShape = shape == "composed";
            if (!towerShape && !midriseShape && !blockShape && !houseShape && !shopShape && !workshopShape && !composedShape && authoredShape is not null)
            {
                Refuse(LineOf(_keys["shape"]), "'shape' must be \"block\", \"house\", \"shop\", \"workshop\", \"midrise\", \"tower\" or \"composed\".");
            }

            TowerBody? tower = null;
            MidriseBody? midrise = null;
            HouseBody? house = null;
            ShopBody? shop = null;
            WorkshopBody? workshop = null;
            ComposedBody? composed = null;
            if (towerShape)
            {
                string? variant = Text("variant", required: true);
                TowerVariant? parsed = variant switch
                {
                    "point" => TowerVariant.Point,
                    "stepped-point" => TowerVariant.SteppedPoint,
                    "l" => TowerVariant.L,
                    "h" => TowerVariant.H,
                    _ => null,
                };
                if (variant is not null && parsed is null)
                {
                    Refuse(LineOf(_keys["variant"]), "'variant' must be \"point\", \"stepped-point\", \"l\" or \"h\".");
                }
                else if (parsed is { } found)
                {
                    tower = new TowerBody(found);
                }
            }
            else if (midriseShape)
            {
                string? variant = Text("variant", required: true);
                MidriseVariant? parsed = variant switch
                {
                    "prewar-apartments" => MidriseVariant.PrewarApartments,
                    "panel-slab" => MidriseVariant.PanelSlab,
                    "brick-loggia" => MidriseVariant.BrickLoggia,
                    "timber-frame" => MidriseVariant.TimberFrame,
                    "white-render" => MidriseVariant.WhiteRender,
                    "gable-front" => MidriseVariant.GableFront,
                    "ribbon" => MidriseVariant.Ribbon,
                    "crosswall" => MidriseVariant.Crosswall,
                    "school-roof-play" => MidriseVariant.SchoolRoofPlay,
                    "school-ribbon" => MidriseVariant.SchoolRibbon,
                    "school-board" => MidriseVariant.SchoolBoard,
                    "gate-interchange" => MidriseVariant.GateInterchange,
                    "gate-hall" => MidriseVariant.GateHall,
                    "gate-station" => MidriseVariant.GateStation,
                    _ => null,
                };
                if (variant is not null && parsed is null)
                {
                    Refuse(LineOf(_keys["variant"]), "'variant' must be \"prewar-apartments\", \"panel-slab\", \"brick-loggia\", \"timber-frame\", \"white-render\", \"gable-front\", \"ribbon\", \"crosswall\", \"school-roof-play\", \"school-ribbon\", \"school-board\", \"gate-interchange\", \"gate-hall\" or \"gate-station\".");
                }
                else if (parsed is { } found)
                {
                    midrise = Midrise(found);
                }
            }
            else if (houseShape)
            {
                string? variant = Text("variant", required: true);
                HouseVariant? parsed = variant switch
                {
                    "terrace" => HouseVariant.Terrace,
                    "front-gables" => HouseVariant.FrontGables,
                    "villa" => HouseVariant.Villa,
                    "hipped" => HouseVariant.Hipped,
                    "half-hip" => HouseVariant.HalfHip,
                    "cross-gable" => HouseVariant.CrossGable,
                    "saltbox" => HouseVariant.Saltbox,
                    "gambrel" => HouseVariant.Gambrel,
                    "l-plan" => HouseVariant.LPlan,
                    "rear-outshot" => HouseVariant.RearOutshot,
                    "side-wing" => HouseVariant.SideWing,
                    "staggered-gables" => HouseVariant.StaggeredGables,
                    "flat-setback" => HouseVariant.FlatSetback,
                    "sawtooth" => HouseVariant.Sawtooth,
                    "pavilions" => HouseVariant.Pavilions,
                    "span" => HouseVariant.Span,
                    "butterfly" => HouseVariant.Butterfly,
                    "monopitch" => HouseVariant.Monopitch,
                    "low-hip" => HouseVariant.LowHip,
                    "deep-flat" => HouseVariant.DeepFlat,
                    "deep-gables" => HouseVariant.DeepGables,
                    "deep-sawtooth" => HouseVariant.DeepSawtooth,
                    "deep-span" => HouseVariant.DeepSpan,
                    "mansion-colonial" => HouseVariant.MansionColonial,
                    "mansion-tudor" => HouseVariant.MansionTudor,
                    "mansion-queen-anne" => HouseVariant.MansionQueenAnne,
                    "mansion-chateau" => HouseVariant.MansionChateau,
                    "mansion-spanish" => HouseVariant.MansionSpanish,
                    "mansion-prairie" => HouseVariant.MansionPrairie,
                    "mansion-regency" => HouseVariant.MansionRegency,
                    "mansion-mid-century" => HouseVariant.MansionMidCentury,
                    "mansion-farmhouse" => HouseVariant.MansionFarmhouse,
                    "mansion-neo-eclectic" => HouseVariant.MansionNeoEclectic,
                    "mansion-california" => HouseVariant.MansionCalifornia,
                    _ => null,
                };
                bool? wide = Boolean("wide");
                if (variant is not null && parsed is null)
                {
                    Refuse(LineOf(_keys["variant"]), "'variant' must be \"terrace\", \"front-gables\", \"villa\", \"hipped\", \"half-hip\", \"cross-gable\", \"saltbox\", \"gambrel\", \"l-plan\", \"rear-outshot\", \"side-wing\", \"staggered-gables\", \"flat-setback\", \"sawtooth\", \"pavilions\", \"span\", \"butterfly\", \"monopitch\", \"low-hip\", \"deep-flat\", \"deep-gables\", \"deep-sawtooth\", \"deep-span\", \"mansion-colonial\", \"mansion-tudor\", \"mansion-queen-anne\", \"mansion-chateau\", \"mansion-spanish\", \"mansion-prairie\", \"mansion-regency\", \"mansion-mid-century\", \"mansion-farmhouse\", \"mansion-neo-eclectic\" or \"mansion-california\".");
                }
                else if (parsed is { } mansion && FamilyBodyBuilder.IsMansion(mansion))
                {
                    if (wide is not null) Refuse(LineOf(_keys["wide"]), "a mansion is always wide: drop 'wide'.");
                    house = new HouseBody(mansion, Wide: true, Yard: MansionYardOf());
                }
                else if (parsed is { } found)
                {
                    bool old = found is HouseVariant.Terrace or HouseVariant.FrontGables or HouseVariant.Villa;
                    if (wide is not null && !old)
                    {
                        Refuse(LineOf(_keys["wide"]), FamilyBodyBuilder.IsWideForm(found)
                            ? "a wide house form is always wide: drop 'wide'."
                            : "'wide' is only valid on a \"terrace\", \"front-gables\" or \"villa\" house.");
                    }

                    house = new HouseBody(found, FamilyBodyBuilder.IsWideForm(found) || (old && wide == true));
                }
            }
            else if (shopShape)
            {
                shop = Shop();
            }
            else if (workshopShape)
            {
                workshop = Workshop();
            }
            else if (composedShape)
            {
                composed = Composed();
            }
            else if (_keys.TryGetValue("variant", out KeyValueSyntax? strayVariant))
            {
                Refuse(LineOf(strayVariant), "'variant' is only valid when 'shape' is \"tower\", \"midrise\", \"house\", \"shop\" or \"workshop\".");
            }

            if (!composedShape)
            {
                foreach (string key in ComposedBodyKeys)
                {
                    if (_keys.TryGetValue(key, out KeyValueSyntax? refused))
                    {
                        Refuse(LineOf(refused), $"'{key}' is only valid for a composed body.");
                    }
                }
            }

            if (house is null || !FamilyBodyBuilder.IsMansion(house.Variant))
            {
                foreach (string key in MansionYardKeys)
                {
                    if (_keys.TryGetValue(key, out KeyValueSyntax? refused))
                    {
                        Refuse(LineOf(refused), $"'{key}' is only valid for a mansion house body.");
                    }
                }
            }

            if (!houseShape && _keys.TryGetValue("wide", out KeyValueSyntax? strayWide))
            {
                Refuse(LineOf(strayWide), "'wide' is only valid for a house body.");
            }

            if (!midriseShape)
            {
                foreach (string key in MidriseBodyKeys)
                {
                    if (_keys.TryGetValue(key, out KeyValueSyntax? refused))
                    {
                        Refuse(LineOf(refused), $"'{key}' is only valid for a mid-rise body.");
                    }
                }
            }

            if (towerShape || midriseShape || houseShape || shopShape || workshopShape || composedShape)
            {
                foreach (string key in LowRiseBodyKeys)
                {
                    if ((shopShape || workshopShape) && key == "pitch_degrees") continue;
                    if (composedShape && key is "bay_metres" or "parapet_metres" or "gable_degrees" or "pitch_degrees") continue;
                    if (_keys.TryGetValue(key, out KeyValueSyntax? refused))
                    {
                        Refuse(LineOf(refused), $"'{key}' is only valid for a block body.");
                    }
                }
            }

            float bay = 0f;
            float parapet = 0f;
            bool pilasters = false;
            long plant = 0;
            bool hatch = false;
            long vents = 0;
            Dictionary<BayKind, OpeningSize> openings = [];
            float gable = 0f;
            bool chimney = false;
            bool steps = false;
            bool partyLine = false;
            bool shopfront = false;
            bool panels = false;
            bool rooflights = false;
            bool receiving = false;
            BayRow[] rows = [BayRow.Blank, BayRow.Blank, BayRow.Blank, BayRow.Blank, BayRow.Blank, BayRow.Blank];
            TerraceBody? terrace = null;
            ApartmentBody? apartment = null;
            if (blockShape)
            {
                FacadeRuleDef? fRule = null;
                if (Text("facade_rule", required: false) is { } facadeRuleId)
                {
                    if (!facadeRules.TryGetValue(facadeRuleId, out fRule))
                    {
                        Refuse(LineOf(_keys["facade_rule"]), $"unknown facade_rule '{facadeRuleId}'.");
                    }
                }

                RoofRuleDef? rRule = null;
                if (Text("roof_rule", required: false) is { } roofRuleId)
                {
                    if (!roofRules.TryGetValue(roofRuleId, out rRule))
                    {
                        Refuse(LineOf(_keys["roof_rule"]), $"unknown roof_rule '{roofRuleId}'.");
                    }
                }

                float? explicitBay = Metres("bay_metres", required: fRule?.BayMetres is null, least: 1f);
                bay = explicitBay ?? fRule?.BayMetres ?? 0f;
                parapet = Metres("parapet_metres", required: false, least: 0f) ?? rRule?.ParapetMetres ?? 0f;
                pilasters = Boolean("pilasters") ?? fRule?.Pilasters ?? false;
                plant = Integer("plant", required: false, least: 0) ?? rRule?.Plant ?? 0;
                hatch = Boolean("roof_hatch") ?? rRule?.RoofHatch ?? false;
                vents = Integer("vents", required: false, least: 0) ?? rRule?.Vents ?? 0;
                openings = fRule is not null
                    ? new Dictionary<BayKind, OpeningSize>(fRule.Openings)
                    : [];
                foreach ((BayKind ok, OpeningSize ov) in Openings("openings")) openings[ok] = ov;
                gable = Metres("gable_degrees", required: false, least: 18f, unit: "degrees") ?? rRule?.GableDegrees ?? 0f;
                chimney = Boolean("chimney") ?? rRule?.Chimney ?? false;
                steps = Boolean("steps") ?? fRule?.Steps ?? false;
                partyLine = Boolean("party_line") ?? fRule?.PartyLine ?? false;
                shopfront = Boolean("shopfront") ?? fRule?.Shopfront ?? false;
                panels = Boolean("panels") ?? fRule?.Panels ?? false;
                rooflights = Boolean("rooflights") ?? rRule?.Rooflights ?? false;
                receiving = Boolean("receiving_canopy") ?? fRule?.ReceivingCanopy ?? false;
                if (gable > 0f && parapet > 0f)
                {
                    int line = _keys.TryGetValue("gable_degrees", out KeyValueSyntax? gKey) ? LineOf(gKey) : LineOf(table);
                    Refuse(line, "a gable roof takes no parapet: give 'gable_degrees' or 'parapet_metres', not both.");
                }

                terrace = Terrace(rRule?.PitchDegrees);
                apartment = terrace is null ? Apartment(rRule?.PitchDegrees) : null;
                if (terrace is not null && _keys.TryGetValue("apartment", out KeyValueSyntax? both)) Refuse(LineOf(both), "a body takes 'terrace' or 'apartment', not both.");
                workshop = PanelShed();
                if (chimney && gable == 0f && terrace is null)
                {
                    int line = _keys.TryGetValue("chimney", out KeyValueSyntax? cKey) ? LineOf(cKey) : LineOf(table);
                    Refuse(line, "a chimney stands on a gable roof: 'chimney' needs 'gable_degrees'.");
                }

                // The far box takes its cap from these, so a terrace or apartment form gives them its own roof's.
                if ((terrace?.PitchDegrees ?? apartment?.PitchDegrees) is { } pitch) gable = (pitch.Low + pitch.High) / 2f;
                else if (terrace?.Form == TerraceForm.Parapet) parapet = FamilyBodyBuilder.TerraceParapetMetres;
                rows =
                [
                    _keys.ContainsKey("street_ground") ? Row("street_ground") : fRule?.StreetGround ?? BayRow.Blank,
                    _keys.ContainsKey("street_upper") ? Row("street_upper") : fRule?.StreetUpper ?? BayRow.Blank,
                    _keys.ContainsKey("back_ground") ? Row("back_ground") : fRule?.BackGround ?? BayRow.Blank,
                    _keys.ContainsKey("back_upper") ? Row("back_upper") : fRule?.BackUpper ?? BayRow.Blank,
                    _keys.ContainsKey("side_ground") ? Row("side_ground") : fRule?.SideGround ?? BayRow.Blank,
                    _keys.ContainsKey("side_upper") ? Row("side_upper") : fRule?.SideUpper ?? BayRow.Blank,
                ];
            }

            else if (composedShape && composed is not null)
            {
                bay = Metres("bay_metres", required: false, least: 1.5f) ?? 3.2f;
                parapet = Metres("parapet_metres", required: false, least: 0f) ?? (composed.Roof == ComposedRoof.FlatParapet ? .65f : 0f);
                gable = Metres("gable_degrees", required: false, least: 8f, unit: "degrees") ?? composed.PitchDegrees;
                composed = composed with { PitchDegrees = gable };
                shopfront = composed.GroundShops || composed.Facade == FacadeStyle.ShopfrontBase;
            }

            return errors.Count > before || library is null || !blockShape && tower is null && midrise is null && house is null && shop is null && workshop is null && composed is null
                ? null
                : new FamilyBody(library, tiles, materials, bay, parapet, pilasters, (int)plant,
                    new WallRule(rows[0], rows[1]), new WallRule(rows[2], rows[3]), new WallRule(rows[4], rows[5]),
                    hatch, (int)vents, openings, gable, chimney, steps, partyLine, shopfront, panels, rooflights, receiving, tower, midrise, house, terrace, apartment, shop, workshop, composed);
        }

        private ComposedBody? Composed()
        {
            (PlanForm plan, PlanForm[]? plans) = OneOrMany("plan", "plans", PlanNames, required: true, PlanForm.Block, out bool planOk);
            (ComposedRoof roof, ComposedRoof[]? roofs) = OneOrMany("roof", "roofs", RoofNames, required: true, ComposedRoof.FlatParapet, out bool roofOk);
            (FacadeStyle facade, FacadeStyle[]? facades) = OneOrMany("facade", "facades", FacadeNames, required: true, FacadeStyle.PunchedBay, out bool facadeOk);
            (CornerForm corner, CornerForm[]? corners) = OneOrMany("corner", "corners", CornerNames, required: false, CornerForm.Square, out bool cornerOk);
            (FacadeRhythm rhythm, FacadeRhythm[]? rhythms) = OneOrMany("rhythm", "rhythms", RhythmNames, required: false, FacadeRhythm.Symmetric, out bool rhythmOk);

            string? splitName = Text("cladding_split", required: false);
            CladdingSplit claddingSplit = CladdingSplit.None;
            if (splitName is not null)
            {
                CladdingSplit? parsedSplit = splitName switch
                {
                    "none" => CladdingSplit.None,
                    "optional" => CladdingSplit.Optional,
                    "always" => CladdingSplit.Always,
                    _ => null,
                };
                if (parsedSplit is null)
                {
                    Refuse(LineOf(_keys["cladding_split"]), "'cladding_split' must be \"none\", \"optional\" or \"always\".");
                }
                else claddingSplit = parsedSplit.Value;
            }

            long? poolRaw = Integer("variant_pool", required: false, least: 1);
            if (poolRaw > 64)
            {
                Refuse(LineOf(_keys["variant_pool"]), "'variant_pool' must be between 1 and 64.");
            }

            int variantPool = (int)(poolRaw ?? 8);
            Bounds? pitch = Range("pitch_degrees");
            if (pitch is { } p && (p.Low < 5 || p.High > 45))
            {
                Refuse(LineOf(_keys["pitch_degrees"]), "'pitch_degrees' must be [low, high] within 5 to 45 degrees.");
            }

            if (pitch is not null && _keys.ContainsKey("gable_degrees"))
            {
                Refuse(LineOf(_keys["pitch_degrees"]), "give 'gable_degrees' or 'pitch_degrees', not both.");
            }

            float articulation = Metres("articulation_metres", required: false, least: 8f) ?? 24f;
            bool groundShops = Boolean("ground_shops") ?? false;
            bool balconies = Boolean("balconies") ?? true;
            bool clerestory = Boolean("clerestory") ?? false;
            bool industrial = Boolean("industrial") ?? false;
            if (!planOk || !roofOk || !facadeOk || !cornerOk || !rhythmOk) return null;

            float pitchMid = pitch is { } pr ? (pr.Low + pr.High) * .5f : 28f;
            int pitchMin = pitch is { } pMin ? (int)pMin.Low : 0;
            int pitchMax = pitch is { } pMax ? (int)pMax.High : 0;
            bool hasSplit = claddingSplit == CladdingSplit.Always;
            return new ComposedBody(
                plan, roof, facade, corner, pitchMid, articulation, groundShops, balconies, clerestory,
                Plans: plans,
                Roofs: roofs,
                Facades: facades,
                Corners: corners,
                Rhythm: rhythm,
                Rhythms: rhythms,
                PitchMinDegrees: pitchMin,
                PitchMaxDegrees: pitchMax,
                CladdingSplit: claddingSplit,
                HasCladdingSplit: hasSplit,
                VariantPool: variantPool,
                Industrial: industrial);
        }

        private (T Single, T[]? Pool) OneOrMany<T>(string singular, string plural, Dictionary<string, T> allowed,
            bool required, T fallback, out bool ok) where T : struct
        {
            bool hasOne = _keys.ContainsKey(singular);
            bool hasMany = _keys.ContainsKey(plural);
            if (hasOne && hasMany)
            {
                Refuse(LineOf(_keys[plural]), $"give '{singular}' or '{plural}', not both.");
                ok = false;
                return (fallback, null);
            }

            if (hasOne)
            {
                string? name = Text(singular, required: false);
                if (name is null)
                {
                    ok = false;
                    return (fallback, null);
                }

                if (allowed.TryGetValue(name, out T value))
                {
                    ok = true;
                    return (value, null);
                }

                Refuse(LineOf(_keys[singular]), $"'{singular}' must be one of: {string.Join(", ", allowed.Keys)}.");
                ok = false;
                return (fallback, null);
            }

            if (hasMany)
            {
                int before = errors.Count;
                T[]? values = Names(plural, allowed);
                ok = errors.Count == before && values is { Length: > 0 };
                return ok ? (values![0], values) : (fallback, null);
            }

            if (required)
            {
                Refuse(LineOf(table), $"'{singular}' or '{plural}' is required.");
                ok = false;
                return (fallback, null);
            }

            ok = true;
            return (fallback, null);
        }

        private TerraceBody? Terrace(Bounds? inheritedPitch = null)
        {
            string? name = Text("terrace", required: false);
            if (name is null)
            {
                if (_keys.TryGetValue("pitch_degrees", out KeyValueSyntax? alone) && !_keys.ContainsKey("apartment"))
                {
                    Refuse(LineOf(alone), "'pitch_degrees' needs 'terrace' or 'apartment'.");
                }

                return null;
            }

            Bounds? pitch = Range("pitch_degrees") ?? inheritedPitch;
            TerraceForm? form = name switch
            {
                "side-gable" => TerraceForm.SideGable,
                "parapet" => TerraceForm.Parapet,
                "mansard" => TerraceForm.Mansard,
                "front-gable" => TerraceForm.FrontGable,
                "paired-gable" => TerraceForm.PairedGable,
                "bay-front" => TerraceForm.BayFront,
                "eaveless-gable" => TerraceForm.EavelessGable,
                "roof-terrace" => TerraceForm.RoofTerrace,
                "sawtooth" => TerraceForm.Sawtooth,
                "box-front" => TerraceForm.BoxFront,
                "cross-wall" => TerraceForm.CrossWall,
                "butterfly" => TerraceForm.Butterfly,
                "tile-hung" => TerraceForm.TileHung,
                "parapet-infill" => TerraceForm.ParapetInfill,
                "mansard-zinc" => TerraceForm.MansardZinc,
                _ => null,
            };
            if (form is not { } found)
            {
                Refuse(LineOf(_keys["terrace"]), "'terrace' must be \"side-gable\", \"parapet\", \"mansard\", \"front-gable\", \"paired-gable\", "
                    + "\"bay-front\", \"eaveless-gable\", \"roof-terrace\", \"sawtooth\", \"box-front\", \"cross-wall\", \"butterfly\", \"tile-hung\", \"parapet-infill\" or \"mansard-zinc\".");
                return null;
            }

            foreach (string own in (ReadOnlySpan<string>)["gable_degrees", "parapet_metres"])
            {
                if (_keys.TryGetValue(own, out KeyValueSyntax? refused)) Refuse(LineOf(refused), $"a terrace form draws its own roof, so it takes no '{own}'.");
            }

            bool pitched = found is not (TerraceForm.Parapet or TerraceForm.Mansard or TerraceForm.RoofTerrace or TerraceForm.BoxFront
                or TerraceForm.ParapetInfill or TerraceForm.MansardZinc);

            // The mid-century and sawtooth roofs are low by design.
            int least = new TerraceBody(found, null).Period ? 8 : 18;
            if (pitched && (pitch is not { } given || given.Low < least || given.High > 45))
            {
                Refuse(LineOf(_keys["terrace"]), $"a pitched {name} terrace needs 'pitch_degrees' = [low, high] within {least} to 45 degrees.");
                return null;
            }

            if (!pitched && pitch is not null)
            {
                int line = _keys.TryGetValue("pitch_degrees", out KeyValueSyntax? pKey) ? LineOf(pKey) : LineOf(_keys["terrace"]);
                Refuse(line, $"a {name} roof has no pitch, so it takes no 'pitch_degrees'.");
                return null;
            }

            return new TerraceBody(found, pitch);
        }

        private ShopBody? Shop()
        {
            string? name = Text("variant", required: true);
            ShopForm? form = name switch
            {
                "victorian-gable" => ShopForm.VictorianGable,
                "gabled-oriel" => ShopForm.GabledOriel,
                "turret-corner" => ShopForm.TurretCorner,
                "main-street" => ShopForm.MainStreet,
                "mansard" => ShopForm.Mansard,
                "interwar-curve" => ShopForm.InterwarCurve,
                "sixties-canopy" => ShopForm.SixtiesCanopy,
                "setback-modern" => ShopForm.SetbackModern,
                "pantile-hipped" => ShopForm.PantileHipped,
                "glass-base" => ShopForm.GlassBase,
                "gabled-hall" => ShopForm.GabledHall,
                "colonnade" => ShopForm.Colonnade,
                "mono-pitch" => ShopForm.MonoPitch,
                "canopy" => ShopForm.Canopy,
                "folded-plate" => ShopForm.FoldedPlate,
                "commercial-block" => ShopForm.CommercialBlock,
                _ => null,
            };
            if (name is null) return null;
            if (form is not { } found)
            {
                Refuse(LineOf(_keys["variant"]), "a shop 'variant' must be \"victorian-gable\", \"gabled-oriel\", \"turret-corner\", \"main-street\", \"mansard\", \"interwar-curve\", \"sixties-canopy\", \"setback-modern\", \"pantile-hipped\", \"glass-base\", \"gabled-hall\", \"colonnade\", \"mono-pitch\", \"canopy\", \"folded-plate\" or \"commercial-block\".");
                return null;
            }

            bool pitched = FamilyBodyBuilder.ShopPitched(found);
            Bounds? pitch = Range("pitch_degrees");
            int least = FamilyBodyBuilder.IsDetachedShop(found) ? 5 : 18;
            if (pitched && (pitch is not { } given || given.Low < least || given.High > 45))
            {
                Refuse(LineOf(_keys["variant"]), $"a pitched shop form needs 'pitch_degrees' = [low, high] within {least} to 45 degrees.");
                return null;
            }

            if (!pitched && pitch is not null)
            {
                Refuse(LineOf(_keys["pitch_degrees"]), $"a shop {name} has no pitch, so it takes no 'pitch_degrees'.");
                return null;
            }

            return new ShopBody(found, pitch);
        }

        /// <summary>A block body tagged as the panel shed among the workshop forms.</summary>
        private WorkshopBody? PanelShed()
        {
            string? name = Text("workshop", required: false);
            if (name is null) return null;
            if (name != "panel-shed")
            {
                Refuse(LineOf(_keys["workshop"]), "a block body's 'workshop' must be \"panel-shed\"; the other workshop forms are 'shape = \"workshop\"'.");
                return null;
            }

            if (_keys.ContainsKey("terrace") || _keys.ContainsKey("apartment"))
            {
                Refuse(LineOf(_keys["workshop"]), "a body takes one of 'terrace', 'apartment' and 'workshop'.");
                return null;
            }

            return new WorkshopBody(WorkshopForm.PanelShed, null);
        }

        private WorkshopBody? Workshop()
        {
            string? name = Text("variant", required: true);
            WorkshopForm? form = name switch
            {
                "builders-yard" => WorkshopForm.BuildersYard,
                "monitor" => WorkshopForm.Monitor,
                "interwar-garage" => WorkshopForm.InterwarGarage,
                "parapet-roller" => WorkshopForm.ParapetRoller,
                "portal-shed" => WorkshopForm.PortalShed,
                _ => null,
            };
            if (name is null) return null;
            if (form is not { } found)
            {
                Refuse(LineOf(_keys["variant"]), "a workshop 'variant' must be \"builders-yard\", \"monitor\", \"interwar-garage\", \"parapet-roller\" or \"portal-shed\".");
                return null;
            }

            bool pitched = FamilyBodyBuilder.WorkshopPitched(found);
            Bounds? pitch = Range("pitch_degrees");
            if (pitched && pitch is not { Low: >= 5, High: <= 45 })
            {
                Refuse(LineOf(_keys["variant"]), "a pitched workshop form needs 'pitch_degrees' = [low, high] within 5 to 45 degrees.");
                return null;
            }

            if (!pitched && pitch is not null)
            {
                Refuse(LineOf(_keys["pitch_degrees"]), $"a workshop {name} has no pitch, so it takes no 'pitch_degrees'.");
                return null;
            }

            return new WorkshopBody(found, pitch);
        }

        private ApartmentBody? Apartment(Bounds? inheritedPitch = null)
        {
            string? name = Text("apartment", required: false);
            if (name is null) return null;
            ApartmentForm? form = name switch
            {
                "parapet" => ApartmentForm.Parapet,
                "hipped" => ApartmentForm.Hipped,
                "side-gable" => ApartmentForm.SideGable,
                "mansard" => ApartmentForm.Mansard,
                "centre-gable" => ApartmentForm.CentreGable,
                "bay-front" => ApartmentForm.BayFront,
                "forecourt" => ApartmentForm.Forecourt,
                "setback" => ApartmentForm.Setback,
                _ => null,
            };
            if (form is not { } found)
            {
                Refuse(LineOf(_keys["apartment"]), "'apartment' must be \"parapet\", \"hipped\", \"side-gable\", \"mansard\", \"centre-gable\", \"bay-front\", \"forecourt\" or \"setback\".");
                return null;
            }

            bool pitched = found is ApartmentForm.Hipped or ApartmentForm.SideGable or ApartmentForm.CentreGable;
            string[] own = pitched || found == ApartmentForm.Mansard ? ["gable_degrees", "parapet_metres"] : ["gable_degrees"];
            foreach (string key in own)
            {
                if (_keys.TryGetValue(key, out KeyValueSyntax? refused)) Refuse(LineOf(refused), $"an apartment {name} draws its own roof, so it takes no '{key}'.");
            }

            Bounds? pitch = Range("pitch_degrees") ?? inheritedPitch;
            if (pitched && pitch is not { Low: >= 18, High: <= 45 })
            {
                Refuse(LineOf(_keys["apartment"]), "a pitched apartment form needs 'pitch_degrees' = [low, high] within 18 to 45 degrees.");
                return null;
            }

            if (!pitched && pitch is not null)
            {
                int line = _keys.TryGetValue("pitch_degrees", out KeyValueSyntax? pKey) ? LineOf(pKey) : LineOf(_keys["apartment"]);
                Refuse(line, $"an apartment {name} has no pitch, so it takes no 'pitch_degrees'.");
                return null;
            }

            return new ApartmentBody(found, pitch);
        }

        private MidriseBody Midrise(MidriseVariant variant)
        {
            float? module = Metres("module_metres", required: false, least: 2.5f);
            string? openings = Text("street_openings", required: false);
            StreetOpenings street = openings switch
            {
                "balconies" => StreetOpenings.Balconies,
                "windows" => StreetOpenings.Windows,
                _ => StreetOpenings.Loggias,
            };
            if (openings is not null and not ("loggias" or "balconies" or "windows"))
            {
                Refuse(LineOf(_keys["street_openings"]), "'street_openings' must be \"loggias\", \"balconies\" or \"windows\".");
            }

            (string Key, MidriseVariant Variant)[] owned = [("attic", MidriseVariant.PrewarApartments), ("galleries", MidriseVariant.PanelSlab)];
            foreach ((string key, MidriseVariant owner) in owned)
            {
                if (owner != variant && _keys.TryGetValue(key, out KeyValueSyntax? refused))
                {
                    Refuse(LineOf(refused), $"'{key}' is only valid for a {(owner == MidriseVariant.PrewarApartments ? "prewar-apartments" : "panel-slab")} body.");
                }
            }

            if (FamilyBodyBuilder.IsPerimeter(variant) || FamilyBodyBuilder.IsCivic(variant))
            {
                foreach (string key in (string[])["street_openings", "shops"])
                {
                    if (_keys.TryGetValue(key, out KeyValueSyntax? refused))
                    {
                        Refuse(LineOf(refused), $"'{key}' is only valid for a prewar-apartments or panel-slab body.");
                    }
                }
            }

            return new MidriseBody(variant, module, street, Boolean("shops") ?? false,
                Boolean("attic") ?? true, Boolean("galleries") ?? true);
        }

        public PaintScheme? Scheme()
        {
            int before = errors.Count;
            Collect(["weight", .. FamilyBodyBuilder.PartNames]);
            long weight = Integer("weight", required: false, least: 1) ?? 1;
            var parts = new Dictionary<string, Paint>(StringComparer.Ordinal);
            foreach (string part in FamilyBodyBuilder.PartNames)
            {
                string? code = Text(part, required: false);
                if (code is null) continue;
                if (code.Length == 6 && uint.TryParse(code, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
                {
                    parts[part] = new Paint((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                }
                else
                {
                    Refuse(LineOf(_keys[part]), $"'{part}' must be an sRGB colour of six hex digits, such as \"b9ad97\".");
                }
            }

            if (parts.Count == 0 && errors.Count == before) Refuse(LineOf(table), "a paint scheme must colour at least one part.");
            return errors.Count > before ? null : new PaintScheme(parts, (int)weight);
        }

        private Dictionary<BayKind, OpeningSize> Openings(string key)
        {
            var sizes = new Dictionary<BayKind, OpeningSize>();
            switch (Value(key, required: false))
            {
                case null:
                    return sizes;
                case InlineTableSyntax table:
                    foreach (KeyValueSyntax pair in table.Items.Select(i => i.KeyValue).OfType<KeyValueSyntax>())
                    {
                        string name = NameOf(pair.Key);
                        float?[] numbers = pair.Value is ArraySyntax { Items.ChildrenCount: 2 or 3 } array
                            ? [.. array.Items.Select(i => Number(i.Value))]
                            : [];
                        if (!SizedOpenings.TryGetValue(name, out BayKind kind))
                        {
                            Refuse(LineOf(pair), $"'{key}.{name}' names no sized opening. Expected one of: {string.Join(", ", SizedOpenings.Keys)}.");
                        }
                        else if (numbers.Length > 0 && numbers[0] > 0f && numbers[1] > 0f && (numbers.Length == 2 || numbers[2] >= 0f))
                        {
                            sizes[kind] = new OpeningSize(numbers[0]!.Value, numbers[1]!.Value, numbers.Length == 3 ? numbers[2] : null);
                        }
                        else
                        {
                            Refuse(LineOf(pair), $"'{key}.{name}' must be [width, height] or [width, height, sill] in metres: positive sizes and a sill not below the floor.");
                        }
                    }

                    return sizes;
                default:
                    Refuse(LineOf(_keys[key]), $"'{key}' must be an inline table of opening = [width, height] or [width, height, sill].");
                    return sizes;
            }
        }

        private BayRow Row(string key)
        {
            string[]? tokens = Strings(key, required: false);
            if (tokens is null) return BayRow.Blank;
            var laid = new List<BayKind[]>();
            var fills = new List<bool>();
            foreach (string token in tokens)
            {
                bool fill = token.EndsWith('*');
                string[] names = (fill ? token[..^1] : token).Split('+');
                var kinds = new List<BayKind>();
                foreach (string name in names)
                {
                    if (BayNames.TryGetValue(name, out BayKind kind)) kinds.Add(kind);
                }

                if (kinds.Count != names.Length)
                {
                    Refuse(LineOf(_keys[key]), $"'{token}' is not a bay. Expected one of: {string.Join(", ", BayNames.Keys)}, several joined by '+' to alternate, each token optionally ending in '*' to fill.");
                    continue;
                }

                laid.Add([.. kinds]);
                fills.Add(fill);
            }

            return new BayRow([.. laid], [.. fills]);
        }

        private float? Metres(string key, bool required, float least, string unit = "metres")
        {
            ValueSyntax? value = Value(key, required);
            float? metres = value switch
            {
                null => null,
                IntegerValueSyntax whole => whole.Value,
                FloatValueSyntax real => (float)real.Value,
                _ => float.NaN,
            };
            if (metres is { } m && !(m >= least))
            {
                Refuse(LineOf(_keys[key]), $"'{key}' must be a number of at least {least} {unit}.");
                return null;
            }

            return metres;
        }

        private Dictionary<string, (float, float)> Tiles(string key)
        {
            var tiles = new Dictionary<string, (float, float)>(StringComparer.Ordinal);
            switch (Value(key, required: false))
            {
                case null:
                    return tiles;
                case InlineTableSyntax table:
                    foreach (KeyValueSyntax pair in table.Items.Select(i => i.KeyValue).OfType<KeyValueSyntax>())
                    {
                        string part = NameOf(pair.Key);
                        if (Array.IndexOf(FamilyBodyBuilder.PartNames, part) < 0)
                        {
                            Refuse(LineOf(pair), $"'{key}.{part}' names no body part. Expected one of: {string.Join(", ", FamilyBodyBuilder.PartNames)}.");
                        }
                        else if (pair.Value is ArraySyntax { Items.ChildrenCount: 2 } array
                            && Number(array.Items.GetChild(0)?.Value) is { } along and > 0f
                            && Number(array.Items.GetChild(1)?.Value) is { } up and > 0f)
                        {
                            tiles[part] = (along, up);
                        }
                        else
                        {
                            Refuse(LineOf(pair), $"'{key}.{part}' must be [along, up]: two positive numbers of metres.");
                        }
                    }

                    return tiles;
                default:
                    Refuse(LineOf(_keys[key]), $"'{key}' must be an inline table of part = [along, up].");
                    return tiles;
            }
        }

        private Dictionary<string, string> Materials(string key)
        {
            var materials = new Dictionary<string, string>(StringComparer.Ordinal);
            switch (Value(key, required: false))
            {
                case null:
                    return materials;
                case InlineTableSyntax table:
                    foreach (KeyValueSyntax pair in table.Items.Select(i => i.KeyValue).OfType<KeyValueSyntax>())
                    {
                        string part = NameOf(pair.Key);
                        if (Array.IndexOf(FamilyBodyBuilder.PartNames, part) < 0)
                        {
                            Refuse(LineOf(pair), $"'{key}.{part}' names no body part. Expected one of: {string.Join(", ", FamilyBodyBuilder.PartNames)}.");
                        }
                        else if (pair.Value is StringValueSyntax { Value: { Length: > 0 } texture })
                        {
                            materials[part] = texture;
                        }
                        else
                        {
                            Refuse(LineOf(pair), $"'{key}.{part}' must name a texture library entry, such as \"bricks-088\".");
                        }
                    }

                    return materials;
                default:
                    Refuse(LineOf(_keys[key]), $"'{key}' must be an inline table of part = \"texture\".");
                    return materials;
            }
        }

        private static float? Number(ValueSyntax? value) => value switch
        {
            IntegerValueSyntax whole => whole.Value,
            FloatValueSyntax real => (float)real.Value,
            _ => null,
        };

        private void Collect(string[] known)
        {
            foreach (SyntaxNode item in table.Items)
            {
                if (item is not KeyValueSyntax pair) continue;
                string key = NameOf(pair.Key);
                if (Array.IndexOf(known, key) < 0)
                {
                    Refuse(LineOf(pair), $"unknown key '{key}'. Expected one of: {string.Join(", ", known)}.");
                }
                else if (!_keys.TryAdd(key, pair))
                {
                    Refuse(LineOf(pair), $"'{key}' is given twice.");
                }
            }
        }

        private ValueSyntax? Value(string key, bool required)
        {
            if (_keys.TryGetValue(key, out KeyValueSyntax? pair)) return pair.Value;
            if (required) Refuse(LineOf(table), $"'{key}' is required.");
            return null;
        }

        private string? Text(string key, bool required)
        {
            switch (Value(key, required))
            {
                case null: return null;
                case StringValueSyntax { Value: { Length: > 0 } text }: return text;
                default: Refuse(LineOf(_keys[key]), $"'{key}' must be a non-empty string."); return null;
            }
        }

        private bool? Boolean(string key)
        {
            switch (Value(key, required: false))
            {
                case null: return null;
                case BooleanValueSyntax flag: return flag.Value;
                default: Refuse(LineOf(_keys[key]), $"'{key}' must be true or false."); return null;
            }
        }

        private long? Integer(string key, bool required, long least)
        {
            switch (Value(key, required))
            {
                case null: return null;
                case IntegerValueSyntax number when number.Value >= least: return number.Value;
                default: Refuse(LineOf(_keys[key]), $"'{key}' must be a whole number of at least {least}."); return null;
            }
        }

        private string[]? Strings(string key, bool required)
        {
            switch (Value(key, required))
            {
                case null: return null;
                case ArraySyntax array when array.Items.ChildrenCount > 0
                    && array.Items.All(i => i.Value is StringValueSyntax { Value.Length: > 0 }):
                    return [.. array.Items.Select(i => ((StringValueSyntax)i.Value!).Value!)];
                default: Refuse(LineOf(_keys[key]), $"'{key}' must be a non-empty array of non-empty strings."); return null;
            }
        }

        private T[]? Names<T>(string key, Dictionary<string, T> allowed)
        {
            string[]? names = Strings(key, required: false);
            if (names is null) return null;
            var values = new List<T>();
            foreach (string name in names)
            {
                if (allowed.TryGetValue(name, out T? value)) values.Add(value);
                else Refuse(LineOf(_keys[key]), $"'{name}' is not a {key} value. Expected one of: {string.Join(", ", allowed.Keys)}.");
            }

            return [.. values];
        }

        /// <summary>A mansion's yard. Every key is required, so the preset states each distance.</summary>
        private MansionYard? MansionYardOf()
        {
            Bounds? deep = Range("yard_metres");
            Bounds? shallow = Range("shallow_yard_metres");
            float? least = Metres("least_house_metres", required: true, least: 4f);
            foreach (string key in (string[])["yard_metres", "shallow_yard_metres"])
            {
                if (!_keys.ContainsKey(key)) Refuse(LineOf(table), $"'{key}' is required for a mansion house body.");
            }

            if (deep is not { } d || shallow is not { } s || least is not { } l) return null;
            if (s.High > d.Low)
            {
                Refuse(LineOf(_keys["shallow_yard_metres"]), "'shallow_yard_metres' must end at or below where 'yard_metres' begins.");
                return null;
            }

            return new MansionYard((d.Low, d.High), (s.Low, s.High), l);
        }

        private Bounds? Range(string key)
        {
            switch (Value(key, required: false))
            {
                case null: return null;
                case ArraySyntax { Items.ChildrenCount: 2 } array
                    when array.Items.GetChild(0)?.Value is IntegerValueSyntax low
                        && array.Items.GetChild(1)?.Value is IntegerValueSyntax high
                        && low.Value >= 0 && low.Value <= high.Value:
                    return new Bounds(low.Value, high.Value);
                default:
                    Refuse(LineOf(_keys[key]), $"'{key}' must be [low, high]: two whole numbers, not negative, low no greater than high.");
                    return null;
            }
        }
    }
}
