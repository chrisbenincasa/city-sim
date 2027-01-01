using Borough.Appearance;

namespace Borough.Tests.Appearance;

/// <summary>Verifies near-band <see cref="BodySocket"/> emission across building families and detail levels.</summary>
public sealed class BodySocketTests
{
    private static StylePreset LoadPreset(string name)
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "CLAUDE.md"))) at = at.Parent;
        Assert.NotNull(at);
        StylePresetResult read = StylePresetReader.Read(Path.Combine(at!.FullName, "appearance", name));
        Assert.Empty(read.Errors);
        return read.Preset!;
    }

    private static StylePreset TestStreet() => LoadPreset("test-street");

    [Fact]
    public void Midrise_near_bodies_emit_rooftop_sockets_and_far_bodies_emit_none()
    {
        StylePreset preset = LoadPreset("warm-stone");
        FamilyBody prewar = preset.Families.First(f => f.Id == "prewar-apartments-shops").Body!;

        FamilyBodyMesh near = FamilyBodyBuilder.BuildMidrise(prewar, 48f, 40f, 6, ring: true, detail: FamilyBodyDetail.Near);
        FamilyBodyMesh far = FamilyBodyBuilder.BuildMidrise(prewar, 48f, 40f, 6, ring: true, detail: FamilyBodyDetail.Far);

        Assert.NotEmpty(near.Sockets);
        Assert.Contains(near.Sockets, s => s.Kind == BodySocketKind.RoofWaterTank);
        Assert.Contains(near.Sockets, s => s.Kind == BodySocketKind.ShopAwning);
        Assert.Contains(near.Sockets, s => s.Kind == BodySocketKind.BladeSign);
        Assert.Empty(far.Sockets);
    }

    [Fact]
    public void Civic_flat_roof_families_emit_near_sockets_and_leave_landmark_roofs_clear()
    {
        StylePreset preset = TestStreet();
        FamilyBody ribbon = preset.Families.First(f => f.Id == "school-ribbon").Body!;
        FamilyBody interchange = preset.Families.First(f => f.Id == "gate-interchange").Body!;
        FamilyBody roofPlay = preset.Families.First(f => f.Id == "school-roof-play").Body!;
        FamilyBody board = preset.Families.First(f => f.Id == "school-board").Body!;

        FamilyBodyMesh ribbonNear = FamilyBodyBuilder.BuildMidrise(ribbon, 40f, 20f, 3, ring: false, detail: FamilyBodyDetail.Near);
        FamilyBodyMesh ribbonFar = FamilyBodyBuilder.BuildMidrise(ribbon, 40f, 20f, 3, ring: false, detail: FamilyBodyDetail.Far);
        Assert.NotEmpty(ribbonNear.Sockets);
        Assert.Empty(ribbonFar.Sockets);
        // Hall occupies the east 32% (x >= 7.2 m); all sockets must stay clear of it.
        Assert.All(ribbonNear.Sockets, s => Assert.True(s.LocalPos.X < 6.0f, $"ribbon socket overlaps hall at x={s.LocalPos.X}"));

        FamilyBodyMesh gateNear = FamilyBodyBuilder.BuildMidrise(interchange, 36f, 24f, 2, ring: false, detail: FamilyBodyDetail.Near);
        FamilyBodyMesh gateFar = FamilyBodyBuilder.BuildMidrise(interchange, 36f, 24f, 2, ring: false, detail: FamilyBodyDetail.Far);
        Assert.NotEmpty(gateNear.Sockets);
        Assert.Empty(gateFar.Sockets);
        // Clock pylon sits along the west street edge; all sockets must stay clear of it.
        Assert.All(gateNear.Sockets, s => Assert.True(s.LocalPos.X > -15.5f, $"gate socket overlaps pylon at x={s.LocalPos.X}"));

        Assert.Empty(FamilyBodyBuilder.BuildMidrise(roofPlay, 40f, 24f, 3, ring: false, detail: FamilyBodyDetail.Near).Sockets);
        Assert.Empty(FamilyBodyBuilder.BuildMidrise(board, 40f, 24f, 3, ring: false, detail: FamilyBodyDetail.Near).Sockets);
    }

    [Fact]
    public void Tower_near_bodies_emit_crown_plant_screens_and_podium_pergolas_and_far_bodies_emit_none()
    {
        StylePreset preset = TestStreet();
        FamilyBody tower = preset.Families.First(f => f.Id == "tower-point").Body!;

        FamilyBodyMesh near = FamilyBodyBuilder.BuildTower(tower, 40f, 40f, storeys: 18, podiumStoreys: 3, shaftFrontage: 20f, shaftDepth: 20f, detail: FamilyBodyDetail.Near);
        FamilyBodyMesh far = FamilyBodyBuilder.BuildTower(tower, 40f, 40f, storeys: 18, podiumStoreys: 3, shaftFrontage: 20f, shaftDepth: 20f, detail: FamilyBodyDetail.Far);

        Assert.Contains(near.Sockets, s => s.Kind == BodySocketKind.RoofPlantScreen);
        Assert.Contains(near.Sockets, s => s.Kind == BodySocketKind.RoofPergola);
        Assert.Empty(far.Sockets);
    }

    [Fact]
    public void Terrace_rowhouses_emit_door_porticos_and_window_boxes()
    {
        StylePreset preset = TestStreet();
        FamilyBody row = preset.Families.First(f => f.Id == "rowhouses").Body!;
        FamilyBodyMesh mesh = FamilyBodyBuilder.Build(row, 8f, 12f, 3, AttachedSides.Left | AttachedSides.Right, new TerracePlace(30, 0, 4));

        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.EntryPortico);
        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.WindowBox);
    }

    [Fact]
    public void Shop_houses_emit_commercial_awnings_and_blade_signs_with_unit_indices()
    {
        StylePreset preset = TestStreet();
        FamilyBody shop = preset.Families.First(f => f.Body?.Composed is { GroundShops: true }).Body!;
        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(shop, 12f, 12f, 3, AttachedSides.None, false, false, new TerracePlace(28, 0, 3));

        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.ShopAwning && s.UnitIndex >= 0);
        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.BladeSign && s.UnitIndex >= 0);
    }

    [Fact]
    public void Traditional_narrow_and_wide_houses_emit_entry_porticos_and_window_boxes()
    {
        StylePreset preset = TestStreet();
        FamilyBody halfHip = preset.Families.First(f => f.Id == "house-detached-half-hip").Body!;
        FamilyBody terrace = preset.Families.First(f => f.Id == "house-terrace").Body!;

        bool IsEntry(BodySocket s) => s.Kind is BodySocketKind.EntryPortico or BodySocketKind.EntryCanopyModern
            or BodySocketKind.PorchGable or BodySocketKind.PorchVeranda or BodySocketKind.PorchModernBox or BodySocketKind.StoopSteps;

        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(halfHip, 8f, 12f, 2, variantIndex: v).Sockets.Any(IsEntry));
        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(terrace, 32f, 14f, 2, variantIndex: v).Sockets.Any(IsEntry));
        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(halfHip, 8f, 12f, 2, variantIndex: v).Sockets.Any(s => s.Kind == BodySocketKind.WindowBox));
    }

    [Fact]
    public void Contemporary_wide_houses_emit_modern_canopies_and_flat_roof_sockets()
    {
        StylePreset preset = TestStreet();
        FamilyBody flatSetback = preset.Families.First(f => f.Id == "house-flat-setback").Body!;
        FamilyBody deepFlat = preset.Families.First(f => f.Id == "house-deep-flat").Body!;

        bool IsEntry(BodySocket s) => s.Kind is BodySocketKind.EntryCanopyModern or BodySocketKind.PorchModernBox or BodySocketKind.StoopSteps;
        bool IsFlatRoof(BodySocket s) => s.Kind is BodySocketKind.RoofSolarBank or BodySocketKind.RoofSkylight
            or BodySocketKind.RoofHvac or BodySocketKind.RoofPergola or BodySocketKind.RoofPlantScreen;

        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(flatSetback, 32f, 14f, 2, variantIndex: v).Sockets.Any(IsEntry));
        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(flatSetback, 32f, 14f, 2, variantIndex: v).Sockets.Any(IsFlatRoof));
        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(deepFlat, 40f, 32f, 3, variantIndex: v).Sockets.Any(IsEntry));
        Assert.Contains(Enumerable.Range(0, 8), v =>
            FamilyBodyBuilder.BuildComposed(deepFlat, 40f, 32f, 3, variantIndex: v).Sockets.Any(IsFlatRoof));
    }

    [Fact]
    public void Every_socket_kind_is_backed_by_a_manifest_module_and_glb()
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "CLAUDE.md"))) at = at.Parent;
        Assert.NotNull(at);

        string[] phase3Modules =
        [
            "porch-gable", "porch-veranda", "porch-modern-box", "stoop-steps",
            "dormer-gable", "dormer-shed", "chimney-brick-stack", "chimney-modern-flue",
            "bay-window-canted", "bay-window-box", "balcony-juliet", "balcony-cantilever",
        ];
        string manifest = File.ReadAllText(Path.Combine(at!.FullName, "art", "building-details", "modules.json"));
        foreach (string mod in phase3Modules)
        {
            Assert.Contains($"\"module\": \"{mod}\"", manifest, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(at.FullName, "src", "Borough.Godot", "assets", "building-details", $"{mod}.glb")), $"Missing {mod}.glb");
            Assert.True(File.Exists(Path.Combine(at.FullName, "art", "building-details", $"{mod}.blend")), $"Missing {mod}.blend");
        }
    }
}
