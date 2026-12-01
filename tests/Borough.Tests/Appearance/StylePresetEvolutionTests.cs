using Borough.Appearance;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Space;

namespace Borough.Tests.Appearance;

/// <summary>
/// Tests for Lane 3: reusable [[palette]], [[facade_rule]], [[roof_rule]], declarative [[group]],
/// terrace per-house paint anti-clumping, Voronoi spatial district coherence, and multi-file presets.
/// </summary>
public sealed class StylePresetEvolutionTests
{
    private static readonly WorldKey World = WorldKey.FromSeed(19);

    [Fact]
    public void Named_palette_facade_rule_and_roof_rule_resolve_across_files_in_any_order()
    {
        const string familiesFile = """
            [preset]
            name = "split"
            era_days = 30
            attached = ["perimeter"]

            [[family]]
            id = "row-a"
            palette = "brick"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            facade_rule = "row-bays"
            roof_rule = "row-roof"
            terrace = "side-gable"

            [[family]]
            id = "row-b"
            palette = "brick"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            facade_rule = "row-bays"
            bay_metres = 4.0
            roof_rule = "row-roof"
            terrace = "side-gable"
            [[family.paint]]
            wall = "112233"
            """;

        const string defsFile = """
            [[palette]]
            id = "brick"
            [[palette.scheme]]
            wall = "aa4433"
            trim = "f0ece0"
            [[palette.scheme]]
            wall = "889977"
            trim = "e8e4d8"

            [[facade_rule]]
            id = "row-bays"
            bay_metres = 3.5
            steps = true
            openings = { window = [2.2, 1.6, 0.9], door = [1.0, 2.3] }
            street_ground = ["door", "window*"]
            street_upper = ["window*"]

            [[roof_rule]]
            id = "row-roof"
            pitch_degrees = [20, 40]
            chimney = true
            """;

        // Intentionally pass families BEFORE definitions to verify two-pass resolution.
        StylePresetResult result = StylePresetReader.Read([("a-families.toml", familiesFile), ("z-defs.toml", defsFile)]);
        Assert.Empty(result.Errors);
        StylePreset preset = result.Preset!;

        AppearanceFamily rowA = preset.Families[0];
        AppearanceFamily rowB = preset.Families[1];
        Assert.Equal(2, rowA.Paints!.Length);
        Assert.Equal(3, rowB.Paints!.Length); // 2 from palette + 1 inline appended
        Assert.Equal(3.5f, rowA.Body!.BayMetres);
        Assert.Equal(4.0f, rowB.Body!.BayMetres); // inline override wins
        Assert.True(rowA.Body.Steps);
        Assert.True(rowA.Body.Chimney);
        Assert.Equal(new Bounds(20, 40), rowA.Body.Terrace!.PitchDegrees);
        Assert.Equal(2.2f, rowA.Body.Openings[BayKind.Window].Width);
    }

    [Fact]
    public void Invalid_reusable_references_and_empty_palettes_are_refused()
    {
        StylePresetResult missing = StylePresetReader.Read([("x.toml", """
            [preset]
            name = "bad"
            era_days = 30
            [[palette]]
            id = "empty-pal"
            [[family]]
            id = "f1"
            palette = "no-such-palette"
            group = "no-such-group"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            facade_rule = "no-such-facade"
            roof_rule = "no-such-roof"
            bay_metres = 3.5
            """)]);

        Assert.Null(missing.Preset);
        Assert.Contains(missing.Errors, e => e.Message.Contains("empty-pal", StringComparison.Ordinal));
        Assert.Contains(missing.Errors, e => e.Message.Contains("no-such-palette", StringComparison.Ordinal));
        Assert.Contains(missing.Errors, e => e.Message.Contains("no-such-group", StringComparison.Ordinal));
        Assert.Contains(missing.Errors, e => e.Message.Contains("no-such-facade", StringComparison.Ordinal));
        Assert.Contains(missing.Errors, e => e.Message.Contains("no-such-roof", StringComparison.Ordinal));
    }

    [Fact]
    public void Terrace_houses_never_share_paint_with_immediate_neighbors()
    {
        StylePreset preset = StylePresetReader.Read([("t.toml", """
            [preset]
            name = "terrace-paint"
            era_days = 30
            attached = ["perimeter"]
            terrace_houses = [3, 6]

            [[palette]]
            id = "eight"
            [[palette.scheme]]
            wall = "b9ad97"
            [[palette.scheme]]
            wall = "8e9b86"
            [[palette.scheme]]
            wall = "6f8290"
            [[palette.scheme]]
            wall = "4a4f52"
            [[palette.scheme]]
            wall = "7c3b33"
            [[palette.scheme]]
            wall = "a9b4b8"
            [[palette.scheme]]
            wall = "d6ccb4"
            [[palette.scheme]]
            wall = "7a7a5c"

            [[family]]
            id = "row"
            palette = "eight"
            kinds = ["dwelling"]
            patterns = ["perimeter"]
            [family.body]
            library = "l"
            bay_metres = 3.5
            terrace = "side-gable"
            pitch_degrees = [20, 40]
            """)])!.Preset!;

        AppearanceFamily row = preset.Families[0];
        var usedSchemes = new HashSet<int>();
        for (ulong face = 1; face <= 200; face++)
        {
            var lots = Enumerable.Range(0, 14).Select(i => new BuildingFacts(
                (face * 100) + (ulong)i, "dwelling", 8, 12, 2, BlockPattern.Perimeter,
                LotTable.Housing, 0, face, StreetSide.Left, Offset: (2 * i) + 1, ParcelFrontage: 2)).ToArray();
            var picked = lots.Select(f => (
                Terrace: FamilyPicker.TerraceOf(preset, World, f)!.Value,
                Paint: FamilyPicker.Paint(row, preset, World, f))).ToArray();

            for (int i = 0; i < picked.Length; i++)
            {
                usedSchemes.Add(picked[i].Paint);
                if (i > 0 && picked[i].Terrace.Cell == picked[i - 1].Terrace.Cell)
                {
                    Assert.NotEqual(picked[i - 1].Paint, picked[i].Paint);
                }
            }
        }

        Assert.Equal(8, usedSchemes.Count);
    }

    [Fact]
    public void Declarative_group_runs_group_lots_and_avoid_neighboring_repeats()
    {
        StylePreset preset = StylePresetReader.Read([("g.toml", """
            [preset]
            name = "groups"
            era_days = 30
            attached = ["perimeter"]

            [[group]]
            id = "custom-parade"
            lots = [2, 4]
            by_era = false
            pool_by_form = true
            avoid_neighbor_repeat = true

            [[family]]
            id = "p-a"
            group = "custom-parade"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 3.5

            [[family]]
            id = "p-b"
            group = "custom-parade"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 4.0

            [[family]]
            id = "p-c"
            group = "custom-parade"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 4.5
            """)])!.Preset!;

        Assert.Single(preset.Groups!);
        for (ulong face = 1; face <= 100; face++)
        {
            var lots = Enumerable.Range(0, 12).Select(i => new BuildingFacts(
                (face * 100) + (ulong)i, "dwelling", 12, 16, 3, BlockPattern.Detached,
                LotTable.Housing, 0, face, StreetSide.Left, Offset: (3 * i) + 1, ParcelFrontage: 3)).ToArray();
            var picks = lots.Select(f =>
            {
                AppearanceFamily fam = FamilyPicker.Pick(preset, World, f).Family!;
                Terrace run = FamilyPicker.FormRunOf(fam, preset, World, f)!.Value;
                return (Family: fam.Id, run.Cell);
            }).ToArray();

            for (int i = 1; i < picks.Length; i++)
            {
                if (picks[i].Cell == picks[i - 1].Cell)
                {
                    Assert.Equal(picks[i - 1].Family, picks[i].Family);
                }
                else
                {
                    Assert.NotEqual(picks[i - 1].Family, picks[i].Family);
                }
            }
        }
    }

    [Fact]
    public void Spatial_coherence_increases_same_district_family_and_palette_agreement()
    {
        const string body = """
            [[palette]]
            id = "mixed"
            [[palette.scheme]]
            wall = "a55c48"
            [[palette.scheme]]
            wall = "ceba94"
            [[palette.scheme]]
            wall = "e2ded4"
            [[palette.scheme]]
            wall = "889882"
            [[palette.scheme]]
            wall = "6a7c8c"
            [[palette.scheme]]
            wall = "4e545c"

            [[family]]
            id = "f-a"
            palette = "mixed"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 3.5

            [[family]]
            id = "f-b"
            palette = "mixed"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 4.0

            [[family]]
            id = "f-c"
            palette = "mixed"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 4.5

            [[family]]
            id = "f-d"
            palette = "mixed"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            bay_metres = 5.0
            """;

        StylePresetResult uncoheredRes = StylePresetReader.Read([("a.toml", """
            [preset]
            name = "none"
            era_days = 30

            """ + body)]);
        Assert.True(uncoheredRes.Errors.Count == 0, string.Join('\n', uncoheredRes.Errors));
        StylePreset uncohered = uncoheredRes.Preset!;

        StylePresetResult coheredRes = StylePresetReader.Read([("b.toml", """
            [preset]
            name = "coherent"
            era_days = 30
            coherence = { cell_metres = 160, family_bias = 5.0, palette_bias = 6.0 }

            """ + body)]);
        Assert.True(coheredRes.Errors.Count == 0, string.Join('\n', coheredRes.Errors));
        StylePreset cohered = coheredRes.Preset!;

        // Measure pair agreement within the same 20 m cluster across 40 different districts.
        double Agreement(StylePreset p, bool paint)
        {
            int same = 0, total = 0;
            for (int d = 0; d < 40; d++)
            {
                int east = d * 320;
                int north = (d % 7) * 320;
                int[] picks = new int[16];
                for (int i = 0; i < 16; i++)
                {
                    var facts = new BuildingFacts((ulong)((d * 100) + i + 1), "dwelling", 12, 16, 2,
                        BlockPattern.Detached, LotTable.Housing, 0, 0, StreetSide.Left,
                        EastMetres: east + ((i % 4) * 4), NorthMetres: north + ((i / 4) * 4));
                    AppearanceFamily fam = FamilyPicker.Pick(p, World, facts).Family!;
                    picks[i] = paint
                        ? FamilyPicker.Paint(p.Families[0], p, World, facts)
                        : Array.IndexOf(p.Families, fam);
                }

                for (int a = 0; a < picks.Length; a++)
                {
                    for (int b = a + 1; b < picks.Length; b++)
                    {
                        total++;
                        if (picks[a] == picks[b]) same++;
                    }
                }
            }

            return (double)same / total;
        }

        Assert.True(Agreement(cohered, paint: false) > Agreement(uncohered, paint: false) + 0.08);
        Assert.True(Agreement(cohered, paint: true) > Agreement(uncohered, paint: true) + 0.08);
    }

    [Theory]
    [InlineData("test-street", 147)]
    [InlineData("warm-stone", 140)]
    public void Shipped_and_regional_presets_load_and_dress_cleanly(string presetName, int expectedFamilies)
    {
        string root = RepoRoot();
        StylePresetResult read = StylePresetReader.Read(Path.Combine(root, "appearance", presetName));
        Assert.True(read.Errors.Count == 0, string.Join('\n', read.Errors));
        Assert.NotNull(read.Preset);
        Assert.Equal(expectedFamilies, read.Preset!.Families.Length);

        TextureLibrary library = TextureLibrary.Read(File.ReadAllText(Path.Combine(root, "src", "Borough.Godot", "assets", "city", "library", "materials.json")));
        StylePresetResult dressed = library.Dress(read.Preset);
        Assert.True(dressed.Errors.Count == 0, string.Join('\n', dressed.Errors));
    }

    private static string RepoRoot()
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "CLAUDE.md"))) at = at.Parent;
        Assert.NotNull(at);
        return at!.FullName;
    }
}
