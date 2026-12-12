using Borough.Appearance;

namespace Borough.Tests.Appearance;

/// <summary>Verifies near-band <see cref="BodySocket"/> emission across building families and detail levels.</summary>
public sealed class BodySocketTests
{
    private static StylePreset TestStreet()
    {
        DirectoryInfo? at = new(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "CLAUDE.md"))) at = at.Parent;
        Assert.NotNull(at);
        StylePresetResult read = StylePresetReader.Read(Path.Combine(at!.FullName, "appearance", "test-street"));
        Assert.Empty(read.Errors);
        return read.Preset!;
    }

    [Fact]
    public void Midrise_near_bodies_emit_rooftop_sockets_and_far_bodies_emit_none()
    {
        StylePreset preset = TestStreet();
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
        FamilyBody shop = preset.Families.First(f => f.Body?.Shop is not null).Body!;
        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildShop(shop, 12f, 12f, 3, AttachedSides.None, false, 1, 28, new TerracePlace(28, 0, 3));

        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.ShopAwning && s.UnitIndex >= 0);
        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.BladeSign && s.UnitIndex >= 0);
    }
}
