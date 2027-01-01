using System.Numerics;

namespace Borough.Appearance;

/// <summary>Coarse building role tag packed into <c>INSTANCE_CUSTOM.a</c> for shader lighting schedules.</summary>
public enum BodyKindTag : byte
{
    Dwelling = 0,
    Shop = 1,
    Office = 2,
    Workshop = 3,
    Civic = 4,
    Other = 5,
}

/// <summary>
/// Canonical material-slot indices shared between <c>Borough.Appearance</c>, the Godot shell's
/// <c>PaletteTexture</c> and building shaders (<c>library-body.gdshader</c>, <c>body-kit.gdshader</c>,
/// <c>body-textured-kit.gdshader</c> and <c>far-shader.gdshader</c>).
/// </summary>
public static class BodyPalette
{
    /// <summary>Power-of-two column count of the uploaded 2D palette texture.</summary>
    public const int SlotCount = 32;

    /// <summary>Ordered part names whose index is their column in the palette texture.</summary>
    public static readonly string[] Slots =
    [
        "wall", "wall-end", "trim", "roof", "membrane", "glass", "door", "frame", "metal", "plinth",
        "spandrel", "reveal", "paving", "planter", "tree", "attic", "panel", "band", "accent", "canopy",
        "lobby", "court", "sedum", "plant", "solar", "roof-new", "storefront", "sign", "awning",
    ];

    private static readonly Dictionary<string, int> SlotByName = BuildLookup();

    private static Dictionary<string, int> BuildLookup()
    {
        var map = new Dictionary<string, int>(Slots.Length, StringComparer.Ordinal);
        for (int i = 0; i < Slots.Length; i++) map[Slots[i]] = i;
        return map;
    }

    /// <summary>The palette texture column for <paramref name="part"/>, or <c>-1</c> if unknown.</summary>
    public static int SlotOf(string? part) =>
        part is not null && SlotByName.TryGetValue(part, out int slot) ? slot : -1;
}

/// <summary>
/// A Style Preset's paint schemes packed into a single RGBA8 lookup table (<see cref="BodyPalette.SlotCount"/>
/// columns by <see cref="Height"/> rows). Painted slots hold sRGB bytes with alpha 255; unpainted slots
/// hold alpha 0 so shaders keep the underlying photograph or swatch colour.
/// </summary>
public sealed class BodyPaletteTable
{
    private readonly Dictionary<(string FamilyId, int PaintIndex), int> _rows;

    private BodyPaletteTable(int width, int height, int rowCount, byte[] rgba,
        Dictionary<(string FamilyId, int PaintIndex), int> rows)
    {
        Width = width;
        Height = height;
        RowCount = rowCount;
        Rgba = rgba;
        _rows = rows;
    }

    public int Width { get; }

    public int Height { get; }

    public int RowCount { get; }

    /// <summary>Flat RGBA8 texel buffer in row-major order, ready to upload with <c>Image.Format.Rgba8</c>.</summary>
    public byte[] Rgba { get; }

    /// <summary>The palette row for (<paramref name="familyId"/>, <paramref name="paintIndex"/>), or <c>-1</c> if none.</summary>
    public int RowOf(string familyId, int paintIndex) =>
        paintIndex >= 0 && _rows.TryGetValue((familyId, paintIndex), out int row) ? row : -1;

    /// <summary>Reads one cell back as (R, G, B, A) bytes, primarily for inspection and tests.</summary>
    public (byte R, byte G, byte B, byte A) Texel(int slot, int row)
    {
        int at = ((row * Width) + slot) * 4;
        return (Rgba[at], Rgba[at + 1], Rgba[at + 2], Rgba[at + 3]);
    }

    public static BodyPaletteTable Build(StylePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var rows = new Dictionary<(string FamilyId, int PaintIndex), int>();
        var schemes = new List<PaintScheme>();
        foreach (AppearanceFamily family in preset.Families)
        {
            if (family.Paints is not { Length: > 0 } paints) continue;
            for (int i = 0; i < paints.Length; i++)
            {
                rows[(family.Id, i)] = schemes.Count;
                schemes.Add(paints[i]);
            }
        }

        int width = BodyPalette.SlotCount;
        int rowCount = schemes.Count;
        int height = Math.Max(1, rowCount);
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 255;
            rgba[i + 1] = 255;
            rgba[i + 2] = 255;
            rgba[i + 3] = 0;
        }

        for (int r = 0; r < rowCount; r++)
        {
            foreach ((string part, Paint paint) in schemes[r].Parts)
            {
                int slot = BodyPalette.SlotOf(part);
                if (slot < 0) continue;
                int at = ((r * width) + slot) * 4;
                rgba[at] = paint.R;
                rgba[at + 1] = paint.G;
                rgba[at + 2] = paint.B;
                rgba[at + 3] = 255;
            }
        }

        return new BodyPaletteTable(width, height, rowCount, rgba, rows);
    }
}

/// <summary>
/// Geometry-only key normalization so <c>Main.FamilyBodies</c> shares one <c>ArrayMesh</c> across
/// paint schemes, redundant terrace lengths/indices and near-identical roof pitches.
/// </summary>
public static class BodyGeometryKey
{
    /// <summary>Default pitch bucket width in whole degrees for pitched family roofs.</summary>
    public const int PitchStepDegrees = 3;

    /// <summary>Quantizes a positive roof pitch to the nearest multiple of <paramref name="step"/> degrees.</summary>
    public static int QuantizePitch(int pitchDegrees, int step = PitchStepDegrees)
    {
        if (pitchDegrees <= 0 || step <= 1) return Math.Max(0, pitchDegrees);
        return Math.Max(step, (int)MathF.Round(pitchDegrees / (float)step) * step);
    }

    /// <summary>
    /// Drops fields of <see cref="TerracePlace"/> that do not affect generated geometry for
    /// <paramref name="body"/>. Terrace forms depend on <c>Index % 2</c> and, for
    /// <see cref="TerraceForm.PairedGable"/>, whether an even house has a right-hand partner
    /// (<c>Index + 1 &lt; Houses</c>).
    /// </summary>
    public static TerracePlace NormalizeTerrace(FamilyBody body, TerracePlace place, int pitchStep = PitchStepDegrees)
    {
        ArgumentNullException.ThrowIfNull(body);
        int pitch = QuantizePitch(place.PitchDegrees, pitchStep);
        if (body.Terrace is { } terrace)
        {
            int parity = Math.Abs(place.Index) % 2;
            int houses = terrace.Form == TerraceForm.PairedGable && parity == 0 && place.Index + 1 < place.Houses ? 2 : 1;
            return new TerracePlace(pitch, parity, houses);
        }

        if (body.Apartment is not null || body.Shop is not null || body.Workshop is not null)
        {
            return new TerracePlace(pitch, 0, 0);
        }

        return default;
    }
}

/// <summary>
/// Packs per-Building live visual state into the four floats of MultiMesh <c>INSTANCE_CUSTOM</c>
/// during normal (non-overlay) rendering:
/// <list type="bullet">
/// <item><c>R</c>: <see cref="BodyPaletteTable"/> row index (<c>&gt;= 0</c>), or <c>-1</c> for baked vertex colours.</item>
/// <item><c>G</c>: occupancy share in <c>[0, 1]</c>.</item>
/// <item><c>B</c>: wear / dereliction share in <c>[0, 1]</c> (<c>1</c> when abandoned).</item>
/// <item><c>A</c>: <see cref="BodyKindTag"/> in upper steps of 16 plus deterministic building hash in <c>[0, 1)</c>.</item>
/// </list>
/// </summary>
public static class BodyInstanceData
{
    public const float KindStride = 16f;
    private const ulong HashMod = 1024UL;

    public static BodyKindTag KindTagOf(string? kind, FamilyBody? body)
    {
        if (body?.Shop is not null || body?.Shopfront == true || body?.Midrise is { Shops: true })
        {
            return BodyKindTag.Shop;
        }

        if (body?.Workshop is not null || body?.Composed is { Industrial: true })
        {
            return BodyKindTag.Workshop;
        }

        return kind switch
        {
            "dwelling" or "existing homes" => BodyKindTag.Dwelling,
            "shopfront" => BodyKindTag.Shop,
            "office" or "officeblock" => BodyKindTag.Office,
            "school" or "primary" or "secondary" or "college" or "university" or "clinic" or "hospital" or "port" => BodyKindTag.Civic,
            _ => BodyKindTag.Other,
        };
    }

    public static Vector4 Pack(int paletteRow, float occupancy, bool abandoned, float wear, ulong buildingId, BodyKindTag kind)
    {
        float r = paletteRow >= 0 ? paletteRow : -1f;
        float g = Math.Clamp(occupancy, 0f, 1f);
        float b = abandoned ? 1f : Math.Clamp(wear, 0f, 0.99f);
        ulong mixed = (buildingId * 0x9E3779B97F4A7C15UL) >> 54; // 10 bits in [0, 1023]
        float hash = (mixed % HashMod) / (float)HashMod;
        float a = ((int)kind * KindStride) + hash;
        return new Vector4(r, g, b, a);
    }

    public static (BodyKindTag Kind, float Hash) UnpackKindAndHash(float packedA)
    {
        int kindIndex = (int)MathF.Floor(packedA / KindStride);
        float hash = packedA - (kindIndex * KindStride);
        return ((BodyKindTag)Math.Clamp(kindIndex, 0, (int)BodyKindTag.Other), Math.Clamp(hash, 0f, 1f));
    }
}
