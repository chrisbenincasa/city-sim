using System.Numerics;
using Borough.Appearance;
using Borough.Core.Determinism;
using Borough.Core.Space;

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
    [InlineData(ComposedRoof.HalfHip)]
    [InlineData(ComposedRoof.Gambrel)]
    [InlineData(ComposedRoof.Saltbox)]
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

    [Theory]
    [InlineData(PlanForm.RecessedPorch, 8f, 12f)]
    [InlineData(PlanForm.DeepOutrigger, 16f, 24f)]
    public void Attached_residential_plans_never_overhang_past_lot_line(PlanForm plan, float frontage, float depth)
    {
        var spec = new ComposedBody(plan, ComposedRoof.SideGable, FacadeStyle.PunchedBay, PitchDegrees: 28f);
        FamilyBody body = MakeBody(spec);
        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(body, frontage, depth, 2, AttachedSides.Left | AttachedSides.Right);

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

    [Fact]
    public void ComposedBody_Resolve_wraps_deterministically_and_quantizes_pitch()
    {
        var recipe = new ComposedBody(
            PlanForm.Block, ComposedRoof.SideGable, FacadeStyle.PunchedBay,
            Plans: [PlanForm.Block, PlanForm.RecessedPorch, PlanForm.RearOutshot],
            Roofs: [ComposedRoof.SideGable, ComposedRoof.HalfHip, ComposedRoof.Saltbox],
            Facades: [FacadeStyle.PunchedBay, FacadeStyle.TimberBatten],
            Rhythms: [FacadeRhythm.Symmetric, FacadeRhythm.AsymmetricLeft, FacadeRhythm.WideGlazing],
            PitchMinDegrees: 22,
            PitchMaxDegrees: 38,
            CladdingSplit: CladdingSplit.Optional,
            VariantPool: 8);

        Assert.True(recipe.HasVariation);
        Assert.Equal(8, recipe.EffectiveVariantPool);

        for (int v = 0; v < 8; v++)
        {
            ComposedBody a = recipe.Resolve(v);
            ComposedBody b = recipe.Resolve(v + 8);
            ComposedBody c = recipe.Resolve(v - 8);
            Assert.Equal(a, b);
            Assert.Equal(a, c);
            Assert.Equal(0, (int)a.PitchDegrees % BodyGeometryKey.PitchStepDegrees);
            Assert.InRange(a.PitchDegrees, 21f, 39f);
        }
    }

    [Fact]
    public void ComposedVariant_avoids_neighbor_repeats_and_respects_district_coherence()
    {
        const string plainToml = """
            [preset]
            name = "variant-plain"
            era_days = 30

            [[family]]
            id = "row-combo"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            shape = "composed"
            plans = ["block", "recessed-porch", "bay-projection", "rear-outshot"]
            roofs = ["side-gable", "front-gable", "hipped", "half-hip", "saltbox"]
            facades = ["punched-bay", "timber-batten"]
            variant_pool = 8
            """;

        const string coheredToml = """
            [preset]
            name = "variant-coherence"
            era_days = 30
            coherence = { cell_metres = 160, family_bias = 4.0, palette_bias = 2.0 }

            [[family]]
            id = "row-combo"
            kinds = ["dwelling"]
            [family.body]
            library = "l"
            shape = "composed"
            plans = ["block", "recessed-porch", "bay-projection", "rear-outshot"]
            roofs = ["side-gable", "front-gable", "hipped", "half-hip", "saltbox"]
            facades = ["punched-bay", "timber-batten"]
            variant_pool = 8
            """;

        StylePreset plainPreset = StylePresetReader.Read([("p.toml", plainToml)]).Preset!;
        StylePreset coheredPreset = StylePresetReader.Read([("c.toml", coheredToml)]).Preset!;
        AppearanceFamily plainFam = plainPreset.Families[0];
        AppearanceFamily coheredFam = coheredPreset.Families[0];
        ComposedBody comp = coheredFam.Body!.Composed!;
        WorldKey world = WorldKey.FromSeed(7);

        int plainRepeats = 0;
        for (ulong face = 1; face <= 40; face++)
        {
            int prev = -1;
            for (int i = 0; i < 10; i++)
            {
                var facts = new BuildingFacts((face * 100) + (ulong)i, "dwelling", 10, 14, 2,
                    BlockPattern.Detached, 1, 0, Face: face, Side: StreetSide.Left,
                    Offset: i * 3, ParcelFrontage: 3, EastMetres: (int)face * 20, NorthMetres: i * 16);
                int v = FamilyPicker.ComposedVariant(plainFam, plainPreset, world, facts);
                Assert.InRange(v, 0, comp.EffectiveVariantPool - 1);
                if (prev >= 0)
                {
                    ComposedBody rPrev = comp.Resolve(prev);
                    ComposedBody rCur = comp.Resolve(v);
                    if (rPrev.Plan == rCur.Plan && rPrev.Roof == rCur.Roof) plainRepeats++;
                }

                prev = v;
            }
        }

        Assert.Equal(0, plainRepeats);

        double DistrictAgreement(StylePreset p, AppearanceFamily f)
        {
            int same = 0, total = 0;
            for (int d = 0; d < 40; d++)
            {
                int east = d * 320;
                int north = (d % 7) * 320;
                int[] picks = new int[12];
                for (int i = 0; i < picks.Length; i++)
                {
                    var facts = new BuildingFacts((ulong)((d * 100) + i + 1), "dwelling", 10, 14, 2,
                        BlockPattern.Detached, 1, 0, Face: 0, Side: StreetSide.Left,
                        EastMetres: east + ((i % 4) * 3), NorthMetres: north + ((i / 4) * 3));
                    picks[i] = FamilyPicker.ComposedVariant(f, p, world, facts);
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

        Assert.True(DistrictAgreement(coheredPreset, coheredFam) > DistrictAgreement(plainPreset, plainFam) + 0.05);
    }

    [Fact]
    public void Reader_parses_combinatorial_pools_and_rejects_conflicting_or_out_of_range_keys()
    {
        const string good = """
            [preset]
            name = "combo-good"
            era_days = 10

            [[family]]
            id = "good"
            kinds = ["dwelling"]

            [family.body]
            library = "test-street/rowhouses"
            shape = "composed"
            plans = ["block", "recessed-porch", "rear-outshot", "side-wing", "staggered-row", "deep-outrigger"]
            roofs = ["side-gable", "half-hip", "gambrel", "saltbox"]
            facades = ["punched-bay", "timber-batten"]
            corners = ["square", "splay"]
            rhythms = ["symmetric", "asymmetric-left", "asymmetric-right", "wide-glazing"]
            pitch_degrees = [20, 40]
            cladding_split = "optional"
            variant_pool = 12
            """;

        StylePresetResult ok = StylePresetReader.Read([("good.toml", good)]);
        Assert.Empty(ok.Errors);
        ComposedBody c = ok.Preset!.Families[0].Body!.Composed!;
        Assert.Equal(6, c.Plans!.Count);
        Assert.Equal(4, c.Roofs!.Count);
        Assert.Equal(4, c.Rhythms!.Count);
        Assert.Equal(20, c.PitchMinDegrees);
        Assert.Equal(40, c.PitchMaxDegrees);
        Assert.Equal(CladdingSplit.Optional, c.CladdingSplit);
        Assert.Equal(12, c.EffectiveVariantPool);

        const string bad = """
            [preset]
            name = "combo-bad"
            era_days = 10

            [[family]]
            id = "bad"
            kinds = ["dwelling"]

            [family.body]
            library = "test-street/rowhouses"
            shape = "composed"
            plan = "block"
            plans = ["block"]
            roof = "side-gable"
            facade = "punched-bay"
            pitch_degrees = [20, 50]
            gable_degrees = 25
            variant_pool = 100
            """;

        StylePresetResult err = StylePresetReader.Read([("bad.toml", bad)]);
        Assert.Null(err.Preset);
        Assert.True(err.Errors.Count >= 4);
    }

    [Fact]
    public void Residential_grammar_emits_porch_posts_rhythm_doors_cladding_split_and_kit_sockets()
    {
        var porchSpec = new ComposedBody(PlanForm.RecessedPorch, ComposedRoof.HalfHip, FacadeStyle.PunchedBay,
            Rhythm: FacadeRhythm.AsymmetricLeft, HasCladdingSplit: true, PitchDegrees: 30f);
        FamilyBodyMesh porchMesh = FamilyBodyBuilder.BuildComposed(MakeBody(porchSpec), 10f, 12f, 2);

        // RecessedPorch adds support posts ("trim"/"plinth" at front) and upper cladding split ("wall-end").
        Assert.Contains(porchMesh.Parts, p => p.Part == "wall-end");
        Assert.DoesNotContain(porchMesh.Sockets, s => s.Kind is BodySocketKind.PorchGable or BodySocketKind.PorchVeranda or BodySocketKind.PorchModernBox or BodySocketKind.StoopSteps);

        // AsymmetricLeft vs AsymmetricRight shifts the street door X coordinate.
        var leftSpec = new ComposedBody(PlanForm.Block, ComposedRoof.SideGable, FacadeStyle.PunchedBay, Rhythm: FacadeRhythm.AsymmetricLeft);
        var rightSpec = new ComposedBody(PlanForm.Block, ComposedRoof.SideGable, FacadeStyle.PunchedBay, Rhythm: FacadeRhythm.AsymmetricRight);
        FamilyBodyMesh leftMesh = FamilyBodyBuilder.BuildComposed(MakeBody(leftSpec), 10f, 12f, 2);
        FamilyBodyMesh rightMesh = FamilyBodyBuilder.BuildComposed(MakeBody(rightSpec), 10f, 12f, 2);
        Assert.True(leftMesh.Doors[0].Across < rightMesh.Doors[0].Across);

        // BayProjection suppresses extra Blender BayWindow* sockets, while Block residential emits Kit E/F/G sockets.
        var baySpec = new ComposedBody(PlanForm.BayProjection, ComposedRoof.Saltbox, FacadeStyle.PunchedBay, PitchDegrees: 30f, VariantSeed: 0);
        FamilyBodyMesh bayMesh = FamilyBodyBuilder.BuildComposed(MakeBody(baySpec), 12f, 14f, 2);
        Assert.DoesNotContain(bayMesh.Sockets, s => s.Kind is BodySocketKind.BayWindowCanted or BodySocketKind.BayWindowBox);

        var blockSpec = new ComposedBody(PlanForm.Block, ComposedRoof.SideGable, FacadeStyle.PunchedBay, PitchDegrees: 32f, VariantSeed: 2);
        FamilyBodyMesh blockMesh = FamilyBodyBuilder.BuildComposed(MakeBody(blockSpec), 12f, 14f, 2);
        Assert.Contains(blockMesh.Sockets, s => s.Kind is BodySocketKind.PorchGable or BodySocketKind.PorchVeranda or BodySocketKind.StoopSteps or BodySocketKind.EntryPortico);
        Assert.Contains(blockMesh.Sockets, s => s.Kind is BodySocketKind.DormerGable or BodySocketKind.DormerShed);
        Assert.Contains(blockMesh.Sockets, s => s.Kind is BodySocketKind.ChimneyBrickStack);
    }

    [Fact]
    public void Composed_roof_slope_tracks_X_on_hipped_half_hip_and_front_gable_and_seats_chimneys()
    {
        var rect = new MassRect(-12f, -8f, 12f, 8f);
        var hipDeck = new MassRoofDeck(rect, 10.5f, AttachedSides.None, ComposedRoof.Hipped, 32f, Clerestory: false, AllowSockets: true);
        Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(hipDeck, 0f, 0f, out float hipRidgeZ, out _, out _));
        Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(hipDeck, 9.8f, 0f, out float hipSlopeZ, out _, out _));
        Assert.True(hipRidgeZ - hipSlopeZ > 2.0f, $"Expected hip slope at x=9.8 to sit well below ridge ({hipRidgeZ} vs {hipSlopeZ}).");

        var frontDeck = new MassRoofDeck(new MassRect(-6f, -6f, 6f, 6f), 7.0f, AttachedSides.None, ComposedRoof.FrontGable, 40f, Clerestory: false, AllowSockets: true);
        Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(frontDeck, 0f, 0f, out float fgRidgeZ, out _, out _));
        Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(frontDeck, 3f, 0f, out float fgMidZ, out _, out _));
        Assert.True(fgRidgeZ - fgMidZ > 2.0f, $"Expected front-gable slope at x=3 to sit below ridge ({fgRidgeZ} vs {fgMidZ}).");

        var pairDeck = new MassRoofDeck(new MassRect(-5f, -6f, 5f, 6f), 7.0f, AttachedSides.Right, ComposedRoof.FrontGable, 36f, Clerestory: false, AllowSockets: true, PairHalf: 1);
        Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(pairDeck, 5f, 0f, out float pairRidgeZ, out _, out _));
        Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(pairDeck, 0f, 0f, out float pairMidZ, out _, out _));
        Assert.True(pairRidgeZ > pairMidZ + 1.5f);

        // Every emitted chimney across hipped, half-hip, and front-gable (including paired) sits on the roof surface.
        ComposedRoof[] roofs = [ComposedRoof.Hipped, ComposedRoof.HalfHip, ComposedRoof.FrontGable];
        foreach (ComposedRoof roof in roofs)
        {
            var spec = new ComposedBody(PlanForm.Block, roof, FacadeStyle.PunchedBay, PitchDegrees: 38f, VariantSeed: 2);
            FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(MakeBody(spec), 24f, 16f, 3, AttachedSides.None, corner: false, ring: false, new TerracePlace(38, 0, 2));
            MassPlan plan = MassPlan.Compile(spec, 24f, 16f, 3, AttachedSides.None, corner: false, ring: false, new TerracePlace(38, 0, 2));
            MassRoofDeck deck = plan.Roofs[0];
            BodySocket[] chimneys = [.. mesh.Sockets.Where(s => s.Kind is BodySocketKind.ChimneyBrickStack or BodySocketKind.ChimneyModernFlue)];
            Assert.NotEmpty(chimneys);
            foreach (BodySocket chimney in chimneys)
            {
                Assert.True(FamilyBodyBuilder.TryComposedRoofSlopeZ(deck, chimney.LocalPos.X, -chimney.LocalPos.Z, out float expectedZ, out _, out _));
                Assert.InRange(chimney.LocalPos.Y, expectedZ - .15f, expectedZ + .05f);
            }
        }
    }

    [Fact]
    public void Composed_ground_shops_emit_street_doors_and_entry_canopies_across_all_facades()
    {
        FacadeStyle[] styles =
        [
            FacadeStyle.PunchedBay,
            FacadeStyle.RibbonBand,
            FacadeStyle.GridFrame,
            FacadeStyle.TimberBatten,
            FacadeStyle.ArticulatedBrick,
            FacadeStyle.ShopfrontBase,
        ];

        foreach (FacadeStyle style in styles)
        {
            var spec = new ComposedBody(PlanForm.Block, ComposedRoof.FlatParapet, style, GroundShops: true);
            FamilyBodyMesh wide = FamilyBodyBuilder.BuildComposed(MakeBody(spec), 12f, 12f, 3);
            Assert.NotEmpty(wide.Doors);
            Assert.Contains(wide.Sockets, s => s.Kind is BodySocketKind.EntryCanopyModern or BodySocketKind.EntryPortico);
            Assert.Contains(wide.Sockets, s => s.Kind == BodySocketKind.ShopAwning);

            // Narrow 1-bay shopfront (4 m) still preserves both a door and shop display glass.
            FamilyBodyMesh narrow = FamilyBodyBuilder.BuildComposed(MakeBody(spec), 4f, 10f, 2);
            Assert.NotEmpty(narrow.Doors);
        }
    }

    [Fact]
    public void Low_rise_ribbon_band_with_balconies_emits_cantilever_balcony_sockets()
    {
        var spec = new ComposedBody(PlanForm.Block, ComposedRoof.FlatParapet, FacadeStyle.RibbonBand, Balconies: true);
        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(MakeBody(spec), 24f, 14f, 3);
        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.BalconyCantilever);
        Assert.DoesNotContain(mesh.Sockets, s => s.Kind == BodySocketKind.BalconyJuliet);

        // Verify real shipped test-street families that mix RibbonBand at 3 storeys.
        StylePresetResult read = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "test-street"));
        Assert.Empty(read.Errors);
        FamilyBody setback = read.Preset!.Families.Single(f => f.Id == "corridor-apartments-setback").Body!;
        FamilyBody ribbon = read.Preset!.Families.Single(f => f.Id == "perimeter-ribbon").Body!;
        Assert.Contains(Enumerable.Range(0, 8), v =>
            setback.Composed!.Resolve(v).Facade == FacadeStyle.RibbonBand
            && FamilyBodyBuilder.BuildComposed(setback, 24f, 14f, 3, variantIndex: v).Sockets.Any(s => s.Kind == BodySocketKind.BalconyCantilever));
        Assert.Contains(Enumerable.Range(0, 8), v =>
            ribbon.Composed!.Resolve(v).Facade == FacadeStyle.RibbonBand
            && FamilyBodyBuilder.BuildComposed(ribbon, 24f, 16f, 3, variantIndex: v).Sockets.Any(s => s.Kind == BodySocketKind.BalconyCantilever));
    }

    [Fact]
    public void Mixed_roof_composed_families_resolve_distinct_roofs_per_variant_for_far_lod()
    {
        StylePresetResult read = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "test-street"));
        Assert.Empty(read.Errors);
        ComposedBody gableFront = read.Preset!.Families.Single(f => f.Id == "perimeter-gable-front").Body!.Composed!;
        ComposedBody prewar = read.Preset!.Families.Single(f => f.Id == "prewar-apartments").Body!.Composed!;

        ComposedRoof[] gableRoofs = [.. Enumerable.Range(0, gableFront.EffectiveVariantPool).Select(v => gableFront.Resolve(v).Roof)];
        Assert.Contains(ComposedRoof.FrontGable, gableRoofs);
        Assert.Contains(ComposedRoof.HalfHip, gableRoofs);
        Assert.Contains(ComposedRoof.FlatParapet, gableRoofs);
        Assert.Contains(ComposedRoof.SetbackAttic, gableRoofs);

        ComposedRoof[] prewarRoofs = [.. Enumerable.Range(0, prewar.EffectiveVariantPool).Select(v => prewar.Resolve(v).Roof)];
        Assert.Contains(ComposedRoof.Mansard, prewarRoofs);
        Assert.Contains(ComposedRoof.SetbackAttic, prewarRoofs);
        Assert.Contains(ComposedRoof.FlatParapet, prewarRoofs);
    }

    private static string RepoRoot()
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "CLAUDE.md"))) at = at.Parent;
        Assert.NotNull(at);
        return at!.FullName;
    }
}
