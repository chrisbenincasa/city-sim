using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Borough.Appearance;
using Borough.Headless;

namespace Borough.Tests.Appearance;

public sealed class BodyExportTests
{
    private static string TestStreetDir => Path.Combine(AppContext.BaseDirectory, "Appearance", "test-street");

    private static (JsonDocument Json, byte[] Bin) ParseGlb(byte[] bytes)
    {
        Assert.True(bytes.Length >= 28, "GLB is shorter than header + JSON chunk.");
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8, 4));
        Assert.Equal(0x46546C67u, magic);
        Assert.Equal(2u, version);
        Assert.Equal((uint)bytes.Length, length);

        int jsonLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12, 4));
        uint jsonType = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16, 4));
        Assert.Equal(0x4E4F534Au, jsonType);
        Assert.Equal(0, jsonLen % 4);
        JsonDocument json = JsonDocument.Parse(Encoding.UTF8.GetString(bytes, 20, jsonLen));

        int binHeader = 20 + jsonLen;
        byte[] bin = [];
        if (binHeader < bytes.Length)
        {
            int binLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(binHeader, 4));
            uint binType = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(binHeader + 4, 4));
            Assert.Equal(0x004E4942u, binType);
            Assert.Equal(0, binLen % 4);
            Assert.Equal(bytes.Length, binHeader + 8 + binLen);
            bin = bytes[(binHeader + 8)..];
        }

        return (json, bin);
    }

    [Theory]
    [InlineData("rowhouses", 8f, 12f, 3)]
    [InlineData("house-staggered-gables", 24f, 16f, 2)]
    [InlineData("house-mansion-colonial", 40f, 24f, 2)]
    [InlineData("perimeter-brick-loggia", 32f, 16f, 5)]
    [InlineData("tower-stepped-point", 116f, 116f, 45)]
    [InlineData("shop-house-gabled-oriel", 12f, 12f, 3)]
    public void Exported_glb_is_valid_gltf2_with_outward_ccw_winding(string familyId, float frontage, float depth, int storeys)
    {
        StylePresetResult read = StylePresetReader.Read(TestStreetDir);
        Assert.Empty(read.Errors);
        AppearanceFamily family = read.Preset!.Families.Single(f => f.Id == familyId);
        FamilyBodyMesh body = BodyExportDump.BuildForExport(family.Body!, frontage, depth, storeys, AttachedSides.None, seed: 3, index: 0, count: 1);

        using var ms = new MemoryStream();
        GlbSummary summary = GlbExporter.Write(ms, [new GlbPlacement(familyId, body, Vector3.Zero, family.Paints?.FirstOrDefault()?.Parts)]);
        byte[] bytes = ms.ToArray();

        Assert.Equal(1, summary.Nodes);
        Assert.True(summary.Primitives > 0);
        Assert.True(summary.Triangles > 0);
        Assert.Equal(bytes.Length, summary.ByteLength);
        Assert.True(float.IsFinite(summary.Min.X) && float.IsFinite(summary.Max.Y));

        (JsonDocument doc, byte[] bin) = ParseGlb(bytes);
        using (doc)
        {
            JsonElement root = doc.RootElement;
            Assert.Equal("2.0", root.GetProperty("asset").GetProperty("version").GetString());
            JsonElement bufferViews = root.GetProperty("bufferViews");
            JsonElement accessors = root.GetProperty("accessors");
            JsonElement prims = root.GetProperty("meshes")[0].GetProperty("primitives");
            Assert.Equal(summary.Primitives, prims.GetArrayLength());

            int checkedTriangles = 0;
            int outward = 0;
            foreach (JsonElement prim in prims.EnumerateArray())
            {
                JsonElement attrs = prim.GetProperty("attributes");
                JsonElement posAcc = accessors[attrs.GetProperty("POSITION").GetInt32()];
                JsonElement normAcc = accessors[attrs.GetProperty("NORMAL").GetInt32()];
                JsonElement idxAcc = accessors[prim.GetProperty("indices").GetInt32()];

                int posOff = bufferViews[posAcc.GetProperty("bufferView").GetInt32()].GetProperty("byteOffset").GetInt32();
                int normOff = bufferViews[normAcc.GetProperty("bufferView").GetInt32()].GetProperty("byteOffset").GetInt32();
                int idxOff = bufferViews[idxAcc.GetProperty("bufferView").GetInt32()].GetProperty("byteOffset").GetInt32();
                int idxCount = idxAcc.GetProperty("count").GetInt32();

                Vector3 ReadVec3(int baseOff, int v) => new(
                    BinaryPrimitives.ReadSingleLittleEndian(bin.AsSpan(baseOff + (v * 12), 4)),
                    BinaryPrimitives.ReadSingleLittleEndian(bin.AsSpan(baseOff + (v * 12) + 4, 4)),
                    BinaryPrimitives.ReadSingleLittleEndian(bin.AsSpan(baseOff + (v * 12) + 8, 4)));

                for (int t = 0; t + 2 < idxCount; t += 3)
                {
                    int i0 = (int)BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(idxOff + (t * 4), 4));
                    int i1 = (int)BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(idxOff + ((t + 1) * 4), 4));
                    int i2 = (int)BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(idxOff + ((t + 2) * 4), 4));
                    Vector3 p0 = ReadVec3(posOff, i0), p1 = ReadVec3(posOff, i1), p2 = ReadVec3(posOff, i2);
                    Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
                    if (cross.LengthSquared() < 1e-10f) continue;
                    checkedTriangles++;
                    if (Vector3.Dot(cross, ReadVec3(normOff, i0)) > 0f) outward++;
                }
            }

            Assert.True(checkedTriangles > 0);
            Assert.Equal(checkedTriangles, outward);
        }
    }

    [Fact]
    public void Headless_export_body_lineup_writes_glb_and_json_report()
    {
        string temp = Path.Combine(Path.GetTempPath(), $"borough-export-{Guid.NewGuid():N}.glb");
        try
        {
            bool parsed = Options.TryParse(
                ["--export-body", "rowhouses", "--appearance", TestStreetDir, "--out", temp, "--lineup", "4", "--seed", "7"],
                out Options options, out string? complaint);
            Assert.True(parsed, complaint);
            Assert.Equal(Mode.ExportBody, options.Mode);
            Assert.Equal(4, options.ExportLineup);

            using var stdout = new StringWriter();
            int exit = BodyExportDump.Run(options, stdout);
            Assert.Equal(0, exit);
            Assert.True(File.Exists(temp));

            using JsonDocument report = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("rowhouses", report.RootElement.GetProperty("family").GetString());
            Assert.Equal(4, report.RootElement.GetProperty("nodes").GetInt32());
            Assert.True(report.RootElement.GetProperty("triangles").GetInt32() > 0);

            (JsonDocument gltf, _) = ParseGlb(File.ReadAllBytes(temp));
            using (gltf)
            {
                Assert.Equal(4, gltf.RootElement.GetProperty("nodes").GetArrayLength());
            }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    [Theory]
    [InlineData("--export-body", "rowhouses", "--out", "/tmp/a.glb")]
    [InlineData("--export-body", "rowhouses", "--appearance", "appearance/test-street")]
    [InlineData("--frontage", "12")]
    [InlineData("--export-body", "rowhouses", "--appearance", "appearance/test-street", "--out", "/tmp/a.glb", "--lineup", "0")]
    public void Export_body_refuses_missing_required_flags_or_invalid_tuning(params string[] args)
    {
        bool parsed = Options.TryParse(args, out _, out string? complaint);
        Assert.False(parsed);
        Assert.False(string.IsNullOrEmpty(complaint));
    }
}
