using System.Numerics;
using Borough.Appearance;

namespace Borough.Tests.Appearance;

/// <summary>
/// Geometry, winding, bounds, articulation, parity and TOML parsing tests for the Lane 5
/// two-stage composable pipeline (<see cref="MassPlan"/> -> Roof/Facade/Corner/Socket grammars).
/// </summary>
public sealed class ComposedGrammarTests
{
    private static FamilyBody MakeBody(ComposedBody composed, float bay = 3.2f) => new(
        "test-street/corridor-apartments",
        new Dictionary<string, (float, float)>(),
        new Dictionary<string, string> { ["wall"] = "bricks-088", ["roof"] = "clay-roof-tiles-02", ["membrane"] = "bitumen" },
        bay,
        composed.Roof == ComposedRoof.FlatParapet ? .65f : 0f,
        false,
        0,
        new WallRule(BayRow.Blank, BayRow.Blank),
        new WallRule(BayRow.Blank, BayRow.Blank),
        new WallRule(BayRow.Blank, BayRow.Blank),
        false,
        0,
        new Dictionary<BayKind, OpeningSize>(),
        composed.PitchDegrees,
        false,
        false,
        Composed: composed);

    public static TheoryData<PlanForm, ComposedRoof, FacadeStyle, CornerForm> GrammarMatrix()
    {
        var data = new TheoryData<PlanForm, ComposedRoof, FacadeStyle, CornerForm>();
        PlanForm[] plans = Enum.GetValues<PlanForm>();
        ComposedRoof[] roofs = Enum.GetValues<ComposedRoof>();
        FacadeStyle[] facades = Enum.GetValues<FacadeStyle>();
        CornerForm[] corners = Enum.GetValues<CornerForm>();
        int count = Math.Max(plans.Length, roofs.Length);
        for (int i = 0; i < count; i++)
        {
            data.Add(plans[i % plans.Length], roofs[i % roofs.Length], facades[i % facades.Length], corners[i % corners.Length]);
        }

        // Also cover every roof paired with Block + every facade + every corner explicitly (deduplicated).
        var seen = new HashSet<(PlanForm, ComposedRoof, FacadeStyle, CornerForm)>();
        for (int i = 0; i < count; i++) seen.Add((plans[i % plans.Length], roofs[i % roofs.Length], facades[i % facades.Length], corners[i % corners.Length]));
        foreach (ComposedRoof r in roofs) if (seen.Add((PlanForm.Block, r, FacadeStyle.PunchedBay, CornerForm.Square))) data.Add(PlanForm.Block, r, FacadeStyle.PunchedBay, CornerForm.Square);
        foreach (FacadeStyle f in facades) if (seen.Add((PlanForm.Forecourt, ComposedRoof.FlatParapet, f, CornerForm.CantileverBalcony))) data.Add(PlanForm.Forecourt, ComposedRoof.FlatParapet, f, CornerForm.CantileverBalcony);
        foreach (CornerForm c in corners) if (seen.Add((PlanForm.BayProjection, ComposedRoof.Mansard, FacadeStyle.ArticulatedBrick, c))) data.Add(PlanForm.BayProjection, ComposedRoof.Mansard, FacadeStyle.ArticulatedBrick, c);
        return data;
    }

    [Theory]
    [MemberData(nameof(GrammarMatrix))]
    public void Every_composed_triangle_faces_the_way_its_normal_says_and_stays_bounded(
        PlanForm plan, ComposedRoof roof, FacadeStyle facade, CornerForm corner)
    {
        float frontage = plan is PlanForm.PerimeterRing or PlanForm.PodiumTower ? 48f : 16f;
        float depth = plan is PlanForm.PerimeterRing or PlanForm.PodiumTower ? 48f : 12f;
        int storeys = plan == PlanForm.PodiumTower ? 8 : 4;
        var spec = new ComposedBody(plan, roof, facade, corner, PitchDegrees: 26f, GroundShops: facade == FacadeStyle.ShopfrontBase);
        FamilyBody body = MakeBody(spec);

        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(body, frontage, depth, storeys,
            AttachedSides.None, corner: true, ring: plan == PlanForm.PerimeterRing);

        Assert.NotEmpty(mesh.Parts);
        int totalTris = 0;
        foreach ((_, ShellMesh part) in mesh.Parts)
        {
            ReadOnlySpan<Vector3> p = part.Positions;
            ReadOnlySpan<int> idx = part.Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                totalTris++;
                Vector3 winding = Vector3.Cross(p[idx[t + 2]] - p[idx[t]], p[idx[t + 1]] - p[idx[t]]);
                Assert.True(Vector3.Dot(winding, part.Normals[idx[t]]) > 0f,
                    $"Inverted triangle in {plan}/{roof}/{facade}/{corner}");
            }

            foreach (Vector3 v in p)
            {
                Assert.InRange(v.X, -(frontage / 2f) - 2.6f, (frontage / 2f) + 2.6f);
                Assert.InRange(v.Z, -(depth / 2f) - 2.6f, (depth / 2f) + 2.6f);
                Assert.InRange(v.Y, -0.5f, (storeys * ShellBuilder.StoreyMetres) + 9f);
            }
        }

        Assert.True(totalTris > 20);
    }

    [Theory]
    [InlineData(ComposedRoof.FlatParapet)]
    [InlineData(ComposedRoof.SideGable)]
    [InlineData(ComposedRoof.FrontGable)]
    [InlineData(ComposedRoof.Hipped)]
    [InlineData(ComposedRoof.Mansard)]
    [InlineData(ComposedRoof.MonoPitch)]
    [InlineData(ComposedRoof.Butterfly)]
    [InlineData(ComposedRoof.Sawtooth)]
    [InlineData(ComposedRoof.SetbackAttic)]
    public void Attached_party_walls_never_overhang_past_lot_line(ComposedRoof roof)
    {
        var spec = new ComposedBody(PlanForm.Block, roof, FacadeStyle.PunchedBay, CornerForm.Square, PitchDegrees: 28f);
        FamilyBody body = MakeBody(spec);
        float frontage = 8f, depth = 12f;
        AttachedSides attached = AttachedSides.Left | AttachedSides.Right;

        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(body, frontage, depth, 3, attached);

        float halfX = frontage / 2f;
        foreach ((_, ShellMesh part) in mesh.Parts)
        {
            foreach (Vector3 v in part.Positions)
            {
                Assert.InRange(v.X, -halfX - 1e-3f, halfX + 1e-3f);
            }
        }
    }

    [Fact]
    public void Long_street_facades_over_24m_emit_automatic_recessed_shadow_breaks()
    {
        var spec = new ComposedBody(PlanForm.Block, ComposedRoof.FlatParapet, FacadeStyle.GridFrame, ArticulationMetres: 24f);
        FamilyBody body = MakeBody(spec);

        FamilyBodyMesh shortMesh = FamilyBodyBuilder.BuildComposed(body, 18f, 12f, 4);
        FamilyBodyMesh longMesh = FamilyBodyBuilder.BuildComposed(body, 36f, 12f, 4);

        Assert.DoesNotContain(shortMesh.Parts, p => p.Part == "reveal");
        Assert.Contains(longMesh.Parts, p => p.Part == "reveal");
    }

    [Fact]
    public void Far_composed_body_has_fewer_triangles_and_zero_sockets()
    {
        var spec = new ComposedBody(PlanForm.PerimeterRing, ComposedRoof.FlatParapet, FacadeStyle.ArticulatedBrick, GroundShops: true);
        FamilyBody body = MakeBody(spec);

        FamilyBodyMesh near = FamilyBodyBuilder.BuildComposed(body, 56f, 56f, 5, ring: true, detail: FamilyBodyDetail.Near);
        FamilyBodyMesh far = FamilyBodyBuilder.BuildComposed(body, 56f, 56f, 5, ring: true, detail: FamilyBodyDetail.Far);

        int nearTris = near.Parts.Sum(p => p.Mesh.Indices.Length / 3);
        int farTris = far.Parts.Sum(p => p.Mesh.Indices.Length / 3);
        Assert.True(farTris > 0 && farTris < nearTris / 3, $"Expected farTris ({farTris}) << nearTris ({nearTris})");
        Assert.NotEmpty(near.Sockets);
        Assert.Empty(far.Sockets);
    }

    [Fact]
    public void MassPlan_DescribeExisting_projects_every_test_street_family_archetype()
    {
        StylePresetResult read = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "test-street"));
        Assert.Empty(read.Errors);
        StylePreset preset = read.Preset!;

        string[] sampleIds =
        [
            "rowhouses", "rowhouses-mansard", "corridor-apartments", "corridor-apartments-forecourt",
            "prewar-apartments", "panel-slab", "perimeter-brick-loggia", "tower-point", "corner-shops-with-flats",
        ];
        foreach (string id in sampleIds)
        {
            FamilyBody body = preset.Families.Single(f => f.Id == id).Body!;
            MassPlan plan = MassPlan.DescribeExisting(body, 24f, 16f, 5, AttachedSides.None, ring: false, podiumStoreys: 2, 14f, 12f);
            Assert.NotEmpty(plan.Volumes);
            Assert.NotEmpty(plan.Faces);
            Assert.NotEmpty(plan.Roofs);
        }
    }

    [Fact]
    public void Composed_showcase_preset_parses_cleanly_and_builds_all_14_recipes()
    {
        string dir = Path.Combine(RepoRoot(), "appearance", "composed-showcase");
        StylePresetResult read = StylePresetReader.Read(dir);
        Assert.Empty(read.Errors);
        StylePreset preset = read.Preset!;

        AppearanceFamily[] composed = [.. preset.Families.Where(f => f.Body?.Composed is not null)];
        Assert.True(composed.Length >= 14, $"Expected at least 14 composed recipes, got {composed.Length}");

        foreach (AppearanceFamily fam in composed)
        {
            float w = fam.FrontageMetres is { } f ? MathF.Round((f.Low + f.High) * .5f) : 16f;
            float d = fam.DepthMetres is { } dp ? MathF.Round((dp.Low + dp.High) * .5f) : 12f;
            int s = fam.Storeys is { } st ? (int)((st.Low + st.High) / 2) : 3;
            FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(fam.Body!, w, d, Math.Max(2, s),
                AttachedSides.None, corner: true, ring: w >= 48f && d >= 48f);
            Assert.NotEmpty(mesh.Parts);
        }
    }

    [Fact]
    public void Reader_rejects_invalid_composed_keys_with_clear_diagnostics()
    {
        const string bad = """
            [preset]
            name = "bad-composed"
            era_days = 10

            [[family]]
            id = "bad"
            kinds = ["dwelling"]

            [family.body]
            library = "test-street/rowhouses"
            shape = "composed"
            plan = "hexagonal"
            roof = "dome"
            facade = "baroque"
            corner = "spiky"
            """;

        StylePresetResult read = StylePresetReader.Read([("bad.toml", bad)]);
        Assert.Null(read.Preset);
        Assert.Equal(4, read.Errors.Count);
    }

    private static string RepoRoot()
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "CLAUDE.md"))) at = at.Parent;
        Assert.NotNull(at);
        return at!.FullName;
    }
}
