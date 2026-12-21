using System.Numerics;
using Borough.Appearance;
using Borough.Core.Determinism;
using Borough.Core.Space;

namespace Borough.Tests.Appearance;

/// <summary>
/// Verification tests for Lane 6 targeted architectural polish: solid GabledOriel bargeboards,
/// sculpted contemporary towers with mid-height louver bands and landscaped podium trees,
/// contemporary-first rowhouse/mid-rise admission in test-street, and terrace run integration.
/// </summary>
public sealed class Lane6PolishTests
{
    private static StylePreset TestStreet()
    {
        StylePresetResult read = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "test-street"));
        Assert.Empty(read.Errors);
        return read.Preset!;
    }

    [Fact]
    public void GabledOriel_front_gable_verges_are_solid_3d_beams_with_outward_normals()
    {
        StylePresetResult read = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "warm-stone"));
        Assert.Empty(read.Errors);
        FamilyBody body = read.Preset!.Families.Single(f => f.Id == "shop-house-gabled-oriel").Body!;
        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildShop(body, 18f, 14f, 3, AttachedSides.None, corner: false, seed: 5, run: 2);

        // Verify all triangles face outward and trim parts exist above eaves height (solid bargeboards).
        float eavesY = 3 * ShellBuilder.StoreyMetres;
        bool hasSolidVergeAboveEaves = false;
        foreach ((string part, ShellMesh shell) in mesh.Parts)
        {
            ReadOnlySpan<Vector3> p = shell.Positions;
            ReadOnlySpan<int> idx = shell.Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                Vector3 winding = Vector3.Cross(p[idx[t + 2]] - p[idx[t]], p[idx[t + 1]] - p[idx[t]]);
                Assert.True(Vector3.Dot(winding, shell.Normals[idx[t]]) > 0f);
            }

            if (part.StartsWith("trim", StringComparison.Ordinal))
            {
                var upperZs = p.ToArray().Where(v => v.Y > eavesY + 0.3f).Select(v => v.Z).ToArray();
                if (upperZs.Length > 0 && (upperZs.Max() - upperZs.Min()) >= 0.08f)
                {
                    hasSolidVergeAboveEaves = true;
                }
            }
        }

        Assert.True(hasSolidVergeAboveEaves, "Expected solid 3D bargeboard beams with non-zero depth above eaves.");
    }

    [Fact]
    public void Sculpted_contemporary_tower_emits_mid_height_band_lantern_and_podium_trees()
    {
        StylePreset preset = TestStreet();
        FamilyBody body = preset.Families.Single(f => f.Id == "tower-contemporary-bronze").Body!;
        FamilyBodyMesh mesh = FamilyBodyBuilder.BuildComposed(body, 48f, 48f, 20, AttachedSides.None, corner: true, ring: false);

        float topY = 20 * ShellBuilder.StoreyMetres;
        Assert.Contains(mesh.Parts, p => p.Part == "metal" && p.Mesh.Positions.ToArray().Any(v => v.Y > topY + 1.5f));
        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.PodiumTree);
        Assert.Contains(mesh.Sockets, s => s.Kind == BodySocketKind.RoofPergola);

        // Existing point towers also receive landscaped podium trees alongside pergolas.
        FamilyBody pointTower = preset.Families.Single(f => f.Id == "tower-point").Body!;
        FamilyBodyMesh pointMesh = FamilyBodyBuilder.BuildTower(pointTower, 116f, 116f, 24, 3, 58f, 58f);
        Assert.Contains(pointMesh.Sockets, s => s.Kind == BodySocketKind.PodiumTree);
    }

    [Fact]
    public void Contemporary_and_midcentury_families_lead_rowhouse_and_midrise_bands_in_test_street()
    {
        StylePreset preset = TestStreet();
        WorldKey world = WorldKey.FromSeed(42);

        HashSet<string> traditionalRowhouses =
        [
            "rowhouses", "rowhouses-parapet", "rowhouses-mansard",
            "rowhouses-front-gable", "rowhouses-paired-gable", "rowhouses-bay-front",
        ];

        int rowModern = 0, rowTrad = 0;
        for (int i = 0; i < 600; i++)
        {
            var facts = new BuildingFacts((ulong)(1000 + i), "dwelling", 6, 12, 3, BlockPattern.Perimeter, 1, 0,
                Face: (ulong)(100 + (i / 6)), Side: StreetSide.Left, Units: 1, Anchored: false, Parking: ParkingForm.None,
                Corner: false, Offset: (i % 6) * 2, ParcelFrontage: 2, EastMetres: (i % 30) * 16, NorthMetres: (i / 30) * 32);
            FamilyPick pick = FamilyPicker.Pick(preset, world, facts);
            Assert.Equal(FamilyChoice.Eligible, pick.Choice);
            string id = pick.Family!.Id;
            if (traditionalRowhouses.Contains(id)) rowTrad++;
            else rowModern++;
        }

        Assert.True(rowModern > rowTrad,
            $"Expected contemporary+mid-century rowhouses ({rowModern}) to outnumber traditional ({rowTrad}).");

        int midModern = 0, midTrad = 0;
        for (int i = 0; i < 400; i++)
        {
            var facts = new BuildingFacts((ulong)(5000 + i), "dwelling", 48, 48, 9, BlockPattern.Perimeter, 1, 0,
                Face: (ulong)(900 + i), Side: StreetSide.Left, EastMetres: (i % 20) * 60, NorthMetres: (i / 20) * 60);
            FamilyPick pick = FamilyPicker.Pick(preset, world, facts);
            Assert.Equal(FamilyChoice.Eligible, pick.Choice);
            string id = pick.Family!.Id;
            if (id.StartsWith("prewar-", StringComparison.Ordinal)) midTrad++;
            else midModern++;
        }

        Assert.True(midModern > midTrad * 2,
            $"Expected contemporary+mid-century 9-storey blocks ({midModern}) to strongly lead prewar ({midTrad}).");
    }
}
