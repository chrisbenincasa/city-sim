using System.Numerics;
using Borough.Appearance;

namespace Borough.Tests.Appearance;

public sealed class BodyPaletteTests
{
    private static StylePreset LoadTestStreet()
    {
        StylePresetResult read = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "test-street"));
        Assert.Empty(read.Errors);
        return read.Preset!;
    }

    [Fact]
    public void Every_family_body_part_has_a_unique_slot_within_the_palette_width()
    {
        var seen = new HashSet<int>();
        foreach (string part in FamilyBodyBuilder.PartNames)
        {
            int slot = BodyPalette.SlotOf(part);
            Assert.InRange(slot, 0, BodyPalette.SlotCount - 1);
            Assert.True(seen.Add(slot), $"Duplicate palette slot for part '{part}'.");
        }

        Assert.Equal(-1, BodyPalette.SlotOf("nonexistent-part"));
    }

    [Fact]
    public void Palette_table_encodes_every_scheme_in_test_street_with_alpha_distinguishing_painted_slots()
    {
        StylePreset preset = LoadTestStreet();
        BodyPaletteTable table = BodyPaletteTable.Build(preset);

        Assert.Equal(BodyPalette.SlotCount, table.Width);
        Assert.True(table.RowCount > 100);
        Assert.Equal(table.Width * table.Height * 4, table.Rgba.Length);

        AppearanceFamily rowhouses = preset.Families.Single(f => f.Id == "rowhouses");
        Assert.NotNull(rowhouses.Paints);
        int row0 = table.RowOf("rowhouses", 0);
        int row1 = table.RowOf("rowhouses", 1);
        Assert.True(row0 >= 0 && row1 == row0 + 1);

        Paint expectedWall = rowhouses.Paints![0].Parts["wall"];
        (byte r, byte g, byte b, byte a) = table.Texel(BodyPalette.SlotOf("wall"), row0);
        Assert.Equal((expectedWall.R, expectedWall.G, expectedWall.B, (byte)255), (r, g, b, a));

        // Roof is unpainted in rowhouses schemes, so alpha must be 0.
        (_, _, _, byte roofA) = table.Texel(BodyPalette.SlotOf("roof"), row0);
        Assert.Equal((byte)0, roofA);

        Assert.Equal(-1, table.RowOf("rowhouses", -1));
        Assert.Equal(-1, table.RowOf("box", 0));
    }

    [Fact]
    public void Geometry_key_normalizes_terrace_index_to_parity_and_drops_houses_count()
    {
        StylePreset preset = LoadTestStreet();
        StylePreset warmStone = StylePresetReader.Read(Path.Combine(AppContext.BaseDirectory, "Appearance", "warm-stone")).Preset!;
        FamilyBody terrace = preset.Families.Single(f => f.Id == "rowhouses").Body!;
        FamilyBody apartment = warmStone.Families.Single(f => f.Id == "corridor-apartments-hipped").Body!;

        TerracePlace a = BodyGeometryKey.NormalizeTerrace(terrace, new TerracePlace(31, 0, 3));
        TerracePlace b = BodyGeometryKey.NormalizeTerrace(terrace, new TerracePlace(30, 2, 6));
        TerracePlace odd = BodyGeometryKey.NormalizeTerrace(terrace, new TerracePlace(30, 3, 6));
        Assert.Equal(a, b);
        Assert.NotEqual(a, odd);
        Assert.Equal(1, a.Houses);
        Assert.Equal(1, odd.Index);

        FamilyBody paired = preset.Families.Single(f => f.Id == "rowhouses-paired-gable").Body!;
        TerracePlace pairedLeft = BodyGeometryKey.NormalizeTerrace(paired, new TerracePlace(25, 0, 3));
        TerracePlace pairedLoneEnd = BodyGeometryKey.NormalizeTerrace(paired, new TerracePlace(25, 2, 3));
        TerracePlace pairedRight = BodyGeometryKey.NormalizeTerrace(paired, new TerracePlace(25, 1, 3));
        Assert.Equal(1, FamilyBodyBuilder.PairHalf(pairedLeft, AttachedSides.Right));
        Assert.Equal(0, FamilyBodyBuilder.PairHalf(pairedLoneEnd, AttachedSides.Right));
        Assert.Equal(-1, FamilyBodyBuilder.PairHalf(pairedRight, AttachedSides.Left));

        TerracePlace apt0 = BodyGeometryKey.NormalizeTerrace(apartment, new TerracePlace(29, 0, 1));
        TerracePlace apt1 = BodyGeometryKey.NormalizeTerrace(apartment, new TerracePlace(31, 2, 3));
        Assert.Equal(apt0, apt1);
        Assert.Equal(0, apt0.Index);
    }

    [Fact]
    public void Instance_data_packs_palette_row_occupancy_abandonment_and_kind_round_trip()
    {
        Vector4 packed = BodyInstanceData.Pack(paletteRow: 42, occupancy: 0.75f, abandoned: false, wear: 0.2f,
            buildingId: 123456UL, kind: BodyKindTag.Shop);
        Assert.Equal(42f, packed.X);
        Assert.Equal(0.75f, packed.Y, 4);
        Assert.Equal(0.2f, packed.Z, 4);
        (BodyKindTag kind, float hash) = BodyInstanceData.UnpackKindAndHash(packed.W);
        Assert.Equal(BodyKindTag.Shop, kind);
        Assert.InRange(hash, 0f, 1f);

        Vector4 derelict = BodyInstanceData.Pack(paletteRow: -1, occupancy: 0f, abandoned: true, wear: 0.1f,
            buildingId: 7UL, kind: BodyKindTag.Dwelling);
        Assert.Equal(-1f, derelict.X);
        Assert.Equal(1f, derelict.Z);
    }
}
