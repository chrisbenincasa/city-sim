using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Borough.Appearance;

/// <summary>One generated building body placed into an exported glTF scene.</summary>
/// <param name="Name">Node and mesh name inside the glTF hierarchy.</param>
/// <param name="Body">The generated body mesh and its named material parts.</param>
/// <param name="Translation">World-space offset in metres (Y-up, right-handed).</param>
/// <param name="Paint">Optional family paint scheme applied to matching part materials.</param>
public sealed record GlbPlacement(
    string Name,
    FamilyBodyMesh Body,
    Vector3 Translation,
    IReadOnlyDictionary<string, Paint>? Paint = null);

/// <summary>Static geometry summary returned after writing a binary glTF 2.0 (<c>.glb</c>) file.</summary>
public readonly record struct GlbSummary(
    int Nodes,
    int Primitives,
    int Materials,
    int Vertices,
    int Triangles,
    Vector3 Min,
    Vector3 Max,
    int ByteLength);

/// <summary>
/// Writes one or more <see cref="FamilyBodyMesh"/> bodies directly to a binary glTF 2.0 (<c>.glb</c>)
/// file for Blender studio rendering and external inspection, without requiring Godot or duplicating
/// procedural geometry in Python.
/// </summary>
/// <remarks>
/// <see cref="ShellMesh"/> winds front faces clockwise for Godot; this exporter rewinds every triangle
/// to counter-clockwise (<c>i0, i2, i1</c>) to satisfy the glTF 2.0 right-handed Y-up front-face convention.
/// Vertex paint colours stored as sRGB with alpha &gt; 0.5 are converted to linear RGBA for <c>COLOR_0</c>.
/// </remarks>
public static class GlbExporter
{
    private const uint GlbMagic = 0x46546C67u; // "glTF"
    private const uint GlbVersion = 2u;
    private const uint ChunkJson = 0x4E4F534Au; // "JSON"
    private const uint ChunkBin = 0x004E4942u;  // "BIN\0"

    private const int TargetArrayBuffer = 34962;
    private const int TargetElementArrayBuffer = 34963;
    private const int ComponentUnsignedInt = 5125;
    private const int ComponentFloat = 5126;

    public static GlbSummary Write(Stream output, IReadOnlyList<GlbPlacement> placements)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(placements);

        using var bin = new MemoryStream();
        var bufferViews = new List<BufferView>();
        var accessors = new List<Accessor>();
        var materialIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var materials = new List<MaterialDef>();
        var meshes = new List<MeshDef>();
        var nodes = new List<NodeDef>();

        int totalPrimitives = 0;
        int totalVertices = 0;
        int totalTriangles = 0;
        Vector3 worldMin = new(float.PositiveInfinity);
        Vector3 worldMax = new(float.NegativeInfinity);
        Span<byte> f2 = stackalloc byte[8];
        Span<byte> f3 = stackalloc byte[12];
        Span<byte> f4 = stackalloc byte[16];
        Span<byte> u3 = stackalloc byte[12];

        foreach (GlbPlacement placement in placements)
        {
            var primitives = new List<PrimitiveDef>();
            foreach ((string part, ShellMesh source) in placement.Body.Parts)
            {
                if (source.VertexCount == 0 || source.IndexCount < 3) continue;

                int vertexCount = source.VertexCount;
                int indexCount = source.IndexCount;
                totalVertices += vertexCount;
                totalTriangles += indexCount / 3;
                totalPrimitives++;

                // Positions (VEC3 FLOAT) with required min/max bounds.
                Vector3 localMin = new(float.PositiveInfinity);
                Vector3 localMax = new(float.NegativeInfinity);
                int posOffset = Align4(bin);
                for (int i = 0; i < vertexCount; i++)
                {
                    Vector3 p = source.Positions[i];
                    localMin = Vector3.Min(localMin, p);
                    localMax = Vector3.Max(localMax, p);
                    worldMin = Vector3.Min(worldMin, p + placement.Translation);
                    worldMax = Vector3.Max(worldMax, p + placement.Translation);
                    BinaryPrimitives.WriteSingleLittleEndian(f3[0..4], p.X);
                    BinaryPrimitives.WriteSingleLittleEndian(f3[4..8], p.Y);
                    BinaryPrimitives.WriteSingleLittleEndian(f3[8..12], p.Z);
                    bin.Write(f3);
                }

                int posView = AddBufferView(bufferViews, posOffset, vertexCount * 12, TargetArrayBuffer);
                int posAcc = AddAccessor(accessors, posView, ComponentFloat, vertexCount, "VEC3",
                    [localMin.X, localMin.Y, localMin.Z], [localMax.X, localMax.Y, localMax.Z]);

                // Normals (VEC3 FLOAT).
                int normOffset = Align4(bin);
                for (int i = 0; i < vertexCount; i++)
                {
                    Vector3 n = source.Normals[i];
                    float len = n.Length();
                    if (len > 1e-6f) n /= len;
                    else n = Vector3.UnitY;
                    BinaryPrimitives.WriteSingleLittleEndian(f3[0..4], n.X);
                    BinaryPrimitives.WriteSingleLittleEndian(f3[4..8], n.Y);
                    BinaryPrimitives.WriteSingleLittleEndian(f3[8..12], n.Z);
                    bin.Write(f3);
                }

                int normView = AddBufferView(bufferViews, normOffset, vertexCount * 12, TargetArrayBuffer);
                int normAcc = AddAccessor(accessors, normView, ComponentFloat, vertexCount, "VEC3", null, null);

                // TEXCOORD_0 (VEC2 FLOAT).
                int uvOffset = Align4(bin);
                bool hasUv2 = false;
                for (int i = 0; i < vertexCount; i++)
                {
                    Vector2 uv = source.Uvs[i];
                    if (source.Uv2s[i] != Vector2.Zero) hasUv2 = true;
                    BinaryPrimitives.WriteSingleLittleEndian(f2[0..4], uv.X);
                    BinaryPrimitives.WriteSingleLittleEndian(f2[4..8], uv.Y);
                    bin.Write(f2);
                }

                int uvView = AddBufferView(bufferViews, uvOffset, vertexCount * 8, TargetArrayBuffer);
                int uvAcc = AddAccessor(accessors, uvView, ComponentFloat, vertexCount, "VEC2", null, null);

                // Optional TEXCOORD_1 (VEC2 FLOAT).
                int? uv2Acc = null;
                if (hasUv2)
                {
                    int uv2Offset = Align4(bin);
                    for (int i = 0; i < vertexCount; i++)
                    {
                        Vector2 uv2 = source.Uv2s[i];
                        BinaryPrimitives.WriteSingleLittleEndian(f2[0..4], uv2.X);
                        BinaryPrimitives.WriteSingleLittleEndian(f2[4..8], uv2.Y);
                        bin.Write(f2);
                    }

                    int uv2View = AddBufferView(bufferViews, uv2Offset, vertexCount * 8, TargetArrayBuffer);
                    uv2Acc = AddAccessor(accessors, uv2View, ComponentFloat, vertexCount, "VEC2", null, null);
                }

                // Optional COLOR_0 (VEC4 FLOAT, linear RGBA) when the mesh encodes per-vertex paint.
                bool hasPaintedColor = false;
                for (int i = 0; i < vertexCount; i++)
                {
                    Vector4 c = source.Colors[i];
                    if (c.W > 0.5f && (c.X < 0.999f || c.Y < 0.999f || c.Z < 0.999f))
                    {
                        hasPaintedColor = true;
                        break;
                    }
                }

                int? colorAcc = null;
                if (hasPaintedColor)
                {
                    int colorOffset = Align4(bin);
                    for (int i = 0; i < vertexCount; i++)
                    {
                        Vector4 c = source.Colors[i];
                        bool painted = c.W > 0.5f;
                        float r = painted ? SrgbToLinear(c.X) : 1f;
                        float g = painted ? SrgbToLinear(c.Y) : 1f;
                        float b = painted ? SrgbToLinear(c.Z) : 1f;
                        BinaryPrimitives.WriteSingleLittleEndian(f4[0..4], r);
                        BinaryPrimitives.WriteSingleLittleEndian(f4[4..8], g);
                        BinaryPrimitives.WriteSingleLittleEndian(f4[8..12], b);
                        BinaryPrimitives.WriteSingleLittleEndian(f4[12..16], 1f);
                        bin.Write(f4);
                    }

                    int colorView = AddBufferView(bufferViews, colorOffset, vertexCount * 16, TargetArrayBuffer);
                    colorAcc = AddAccessor(accessors, colorView, ComponentFloat, vertexCount, "VEC4", null, null);
                }

                // Indices (SCALAR UNSIGNED_INT), rewound CW -> CCW for glTF 2.0.
                int idxOffset = Align4(bin);
                for (int i = 0; i + 2 < indexCount; i += 3)
                {
                    uint i0 = (uint)source.Indices[i];
                    uint i1 = (uint)source.Indices[i + 1];
                    uint i2 = (uint)source.Indices[i + 2];
                    BinaryPrimitives.WriteUInt32LittleEndian(u3[0..4], i0);
                    BinaryPrimitives.WriteUInt32LittleEndian(u3[4..8], i2);
                    BinaryPrimitives.WriteUInt32LittleEndian(u3[8..12], i1);
                    bin.Write(u3);
                }

                int idxView = AddBufferView(bufferViews, idxOffset, (indexCount / 3) * 12, TargetElementArrayBuffer);
                int idxAcc = AddAccessor(accessors, idxView, ComponentUnsignedInt, (indexCount / 3) * 3, "SCALAR", null, null);

                int mat = MaterialFor(part, hasPaintedColor ? null : placement.Paint, materialIndex, materials);
                primitives.Add(new PrimitiveDef(posAcc, normAcc, uvAcc, uv2Acc, colorAcc, idxAcc, mat));
            }

            if (primitives.Count == 0) continue;

            int meshIdx = meshes.Count;
            meshes.Add(new MeshDef(placement.Name, primitives));
            nodes.Add(new NodeDef(placement.Name, meshIdx, placement.Translation));
        }

        if (totalVertices == 0)
        {
            worldMin = Vector3.Zero;
            worldMax = Vector3.Zero;
        }

        Align4(bin);
        byte[] binBytes = bin.ToArray();
        byte[] jsonBytes = BuildJson(bufferViews, accessors, materials, meshes, nodes, binBytes.Length);

        int jsonPad = (4 - (jsonBytes.Length % 4)) % 4;
        int jsonChunkLength = jsonBytes.Length + jsonPad;
        int totalLength = 12 + 8 + jsonChunkLength + (binBytes.Length > 0 ? 8 + binBytes.Length : 0);

        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header[0..4], GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..8], GlbVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..12], (uint)totalLength);
        output.Write(header);

        Span<byte> chunkHeader = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(chunkHeader[0..4], (uint)jsonChunkLength);
        BinaryPrimitives.WriteUInt32LittleEndian(chunkHeader[4..8], ChunkJson);
        output.Write(chunkHeader);
        output.Write(jsonBytes);
        for (int i = 0; i < jsonPad; i++) output.WriteByte(0x20);

        if (binBytes.Length > 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(chunkHeader[0..4], (uint)binBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(chunkHeader[4..8], ChunkBin);
            output.Write(chunkHeader);
            output.Write(binBytes);
        }

        return new GlbSummary(nodes.Count, totalPrimitives, materials.Count, totalVertices, totalTriangles,
            worldMin, worldMax, totalLength);
    }

    private static int Align4(MemoryStream stream)
    {
        int pad = (int)((4 - (stream.Length % 4)) % 4);
        for (int i = 0; i < pad; i++) stream.WriteByte(0);
        return (int)stream.Length;
    }

    private static int AddBufferView(List<BufferView> views, int offset, int length, int target)
    {
        int index = views.Count;
        views.Add(new BufferView(offset, length, target));
        return index;
    }

    private static int AddAccessor(List<Accessor> accessors, int view, int componentType, int count,
        string type, float[]? min, float[]? max)
    {
        int index = accessors.Count;
        accessors.Add(new Accessor(view, componentType, count, type, min, max));
        return index;
    }

    private static int MaterialFor(string part, IReadOnlyDictionary<string, Paint>? paint,
        Dictionary<string, int> index, List<MaterialDef> materials)
    {
        string basePart = part.Contains('@', StringComparison.Ordinal) ? part[..part.IndexOf('@', StringComparison.Ordinal)] : part;
        Paint? schemePaint = paint is not null && paint.TryGetValue(basePart, out Paint found) ? found : null;
        string key = schemePaint is { } p ? $"{part}#{p.R:x2}{p.G:x2}{p.B:x2}" : part;
        if (index.TryGetValue(key, out int existing)) return existing;

        (Vector4 color, float metallic, float roughness) = DefaultMaterial(basePart, schemePaint);
        int id = materials.Count;
        index[key] = id;
        materials.Add(new MaterialDef(key, color, metallic, roughness));
        return id;
    }

    private static (Vector4 Color, float Metallic, float Roughness) DefaultMaterial(string basePart, Paint? schemePaint)
    {
        if (schemePaint is { } p)
        {
            return (new Vector4(SrgbToLinear(p.R / 255f), SrgbToLinear(p.G / 255f), SrgbToLinear(p.B / 255f), 1f), 0f, 0.85f);
        }

        return basePart switch
        {
            "glass" or "lobby" or "solar" => (new Vector4(0.06f, 0.09f, 0.13f, 1f), 0.1f, 0.18f),
            "metal" or "frame" => (new Vector4(0.22f, 0.24f, 0.26f, 1f), 0.65f, 0.35f),
            "roof" or "roof-new" => (new Vector4(0.32f, 0.20f, 0.15f, 1f), 0f, 0.82f),
            "membrane" => (new Vector4(0.14f, 0.15f, 0.16f, 1f), 0f, 0.90f),
            "trim" or "band" => (new Vector4(0.82f, 0.80f, 0.76f, 1f), 0f, 0.78f),
            "door" => (new Vector4(0.18f, 0.24f, 0.28f, 1f), 0f, 0.60f),
            "plinth" or "paving" => (new Vector4(0.45f, 0.44f, 0.41f, 1f), 0f, 0.92f),
            "sedum" or "tree" or "planter" => (new Vector4(0.20f, 0.35f, 0.16f, 1f), 0f, 0.90f),
            _ => (new Vector4(0.76f, 0.74f, 0.70f, 1f), 0f, 0.85f),
        };
    }

    private static float SrgbToLinear(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    private static byte[] BuildJson(
        List<BufferView> bufferViews,
        List<Accessor> accessors,
        List<MaterialDef> materials,
        List<MeshDef> meshes,
        List<NodeDef> nodes,
        int binLength)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();

            w.WriteStartObject("asset");
            w.WriteString("version", "2.0");
            w.WriteString("generator", "Borough.Appearance.GlbExporter");
            w.WriteEndObject();

            w.WriteNumber("scene", 0);
            w.WriteStartArray("scenes");
            w.WriteStartObject();
            w.WriteStartArray("nodes");
            for (int i = 0; i < nodes.Count; i++) w.WriteNumberValue(i);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteStartArray("nodes");
            foreach (NodeDef node in nodes)
            {
                w.WriteStartObject();
                w.WriteString("name", node.Name);
                w.WriteNumber("mesh", node.Mesh);
                if (node.Translation != Vector3.Zero)
                {
                    w.WriteStartArray("translation");
                    w.WriteNumberValue(node.Translation.X);
                    w.WriteNumberValue(node.Translation.Y);
                    w.WriteNumberValue(node.Translation.Z);
                    w.WriteEndArray();
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();

            w.WriteStartArray("meshes");
            foreach (MeshDef mesh in meshes)
            {
                w.WriteStartObject();
                w.WriteString("name", mesh.Name);
                w.WriteStartArray("primitives");
                foreach (PrimitiveDef p in mesh.Primitives)
                {
                    w.WriteStartObject();
                    w.WriteStartObject("attributes");
                    w.WriteNumber("POSITION", p.Position);
                    w.WriteNumber("NORMAL", p.Normal);
                    w.WriteNumber("TEXCOORD_0", p.Uv0);
                    if (p.Uv1 is { } uv1) w.WriteNumber("TEXCOORD_1", uv1);
                    if (p.Color0 is { } c0) w.WriteNumber("COLOR_0", c0);
                    w.WriteEndObject();
                    w.WriteNumber("indices", p.Indices);
                    w.WriteNumber("material", p.Material);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();

            w.WriteStartArray("materials");
            foreach (MaterialDef m in materials)
            {
                w.WriteStartObject();
                w.WriteString("name", m.Name);
                w.WriteStartObject("pbrMetallicRoughness");
                w.WriteStartArray("baseColorFactor");
                w.WriteNumberValue(m.Color.X);
                w.WriteNumberValue(m.Color.Y);
                w.WriteNumberValue(m.Color.Z);
                w.WriteNumberValue(m.Color.W);
                w.WriteEndArray();
                w.WriteNumber("metallicFactor", m.Metallic);
                w.WriteNumber("roughnessFactor", m.Roughness);
                w.WriteEndObject();
                w.WriteBoolean("doubleSided", false);
                w.WriteEndObject();
            }

            w.WriteEndArray();

            if (binLength > 0)
            {
                w.WriteStartArray("buffers");
                w.WriteStartObject();
                w.WriteNumber("byteLength", binLength);
                w.WriteEndObject();
                w.WriteEndArray();
            }

            w.WriteStartArray("bufferViews");
            foreach (BufferView bv in bufferViews)
            {
                w.WriteStartObject();
                w.WriteNumber("buffer", 0);
                w.WriteNumber("byteOffset", bv.Offset);
                w.WriteNumber("byteLength", bv.Length);
                w.WriteNumber("target", bv.Target);
                w.WriteEndObject();
            }

            w.WriteEndArray();

            w.WriteStartArray("accessors");
            foreach (Accessor acc in accessors)
            {
                w.WriteStartObject();
                w.WriteNumber("bufferView", acc.BufferView);
                w.WriteNumber("componentType", acc.ComponentType);
                w.WriteNumber("count", acc.Count);
                w.WriteString("type", acc.Type);
                if (acc.Min is not null && acc.Max is not null)
                {
                    w.WriteStartArray("min");
                    foreach (float v in acc.Min) w.WriteNumberValue(v);
                    w.WriteEndArray();
                    w.WriteStartArray("max");
                    foreach (float v in acc.Max) w.WriteNumberValue(v);
                    w.WriteEndArray();
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return stream.ToArray();
    }

    private readonly record struct BufferView(int Offset, int Length, int Target);
    private readonly record struct Accessor(int BufferView, int ComponentType, int Count, string Type, float[]? Min, float[]? Max);
    private readonly record struct MaterialDef(string Name, Vector4 Color, float Metallic, float Roughness);
    private readonly record struct PrimitiveDef(int Position, int Normal, int Uv0, int? Uv1, int? Color0, int Indices, int Material);
    private readonly record struct MeshDef(string Name, List<PrimitiveDef> Primitives);
    private readonly record struct NodeDef(string Name, int Mesh, Vector3 Translation);
}
