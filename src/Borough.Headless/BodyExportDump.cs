using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Borough.Appearance;

namespace Borough.Headless;

/// <summary>
/// Exports one generated Appearance Family body — or a street lineup of randomized seeds — directly
/// from <see cref="FamilyBodyBuilder"/> to a binary glTF 2.0 (<c>.glb</c>) file for Blender look-dev
/// without needing Godot or rewriting geometry in Python.
/// </summary>
internal static class BodyExportDump
{
    private const float DetachedGapMetres = 4f;
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    internal static int Run(Options options, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);

        StylePresetResult read = StylePresetReader.Read(options.AppearancePath!);
        if (read.Preset is not { } preset)
        {
            foreach (AppearanceDiagnostic error in read.Errors) Console.Error.WriteLine(error);
            return 2;
        }

        AppearanceFamily? family = Array.Find(preset.Families,
            f => string.Equals(f.Id, options.ExportBodyId, StringComparison.Ordinal));
        if (family is null)
        {
            Console.Error.WriteLine($"Style Preset '{preset.Name}' has no family '{options.ExportBodyId}'.");
            return 2;
        }

        if (family.Body is not { } body)
        {
            Console.Error.WriteLine($"Family '{family.Id}' has no [family.body] geometry to export.");
            return 2;
        }

        float frontage = options.ExportFrontageMetres ?? Midpoint(family.FrontageMetres, body.Tower is not null ? 116f : 16f);
        float depth = options.ExportDepthMetres ?? Midpoint(family.DepthMetres, body.Tower is not null ? 116f : 16f);
        int storeys = options.ExportStoreys ?? (int)Midpoint(family.Storeys, body.Tower is not null ? 45f : 3f);
        int count = options.ExportLineup;
        bool attachedRow = body.Terrace is not null || (family.Patterns is { } pats && Array.Exists(pats, p => Array.IndexOf(preset.Attached, p) >= 0) && body.House is null && body.Tower is null);
        float stride = frontage + (attachedRow ? 0f : DetachedGapMetres);
        float startX = -0.5f * (count - 1) * stride;

        var placements = new List<GlbPlacement>(count);
        for (int i = 0; i < count; i++)
        {
            int seed = (int)(((options.Seed + (ulong)i) % (ulong)FamilyBodyBuilder.HouseSeeds));
            AttachedSides attached = AttachedSides.None;
            if (attachedRow && count > 1)
            {
                if (i > 0) attached |= AttachedSides.Left;
                if (i + 1 < count) attached |= AttachedSides.Right;
            }

            FamilyBodyMesh mesh = BuildForExport(body, frontage, depth, storeys, attached, seed, i, count);
            IReadOnlyDictionary<string, Paint>? paint = family.Paints is { Length: > 0 } paints
                ? paints[(int)((options.Seed + (ulong)i) % (ulong)paints.Length)].Parts
                : null;
            string name = count == 1
                ? family.Id
                : string.Create(CultureInfo.InvariantCulture, $"{family.Id}_{i:00}");
            placements.Add(new GlbPlacement(name, mesh, new Vector3(startX + (i * stride), 0f, 0f), paint));
        }

        string outPath = options.OutPath!;
        if (Path.GetDirectoryName(Path.GetFullPath(outPath)) is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
        }

        GlbSummary summary;
        using (FileStream file = File.Create(outPath))
        {
            summary = GlbExporter.Write(file, placements);
        }

        string report = JsonSerializer.Serialize(new
        {
            preset = preset.Name,
            family = family.Id,
            frontage_metres = frontage,
            depth_metres = depth,
            storeys,
            lineup = count,
            seed = options.Seed,
            nodes = summary.Nodes,
            primitives = summary.Primitives,
            materials = summary.Materials,
            vertices = summary.Vertices,
            triangles = summary.Triangles,
            bytes = summary.ByteLength,
            bounds_min = new[] { summary.Min.X, summary.Min.Y, summary.Min.Z },
            bounds_max = new[] { summary.Max.X, summary.Max.Y, summary.Max.Z },
            output = outPath,
        }, IndentedJson);

        output.WriteLine(report);
        return 0;
    }

    internal static FamilyBodyMesh BuildForExport(FamilyBody body, float frontage, float depth, int storeys,
        AttachedSides attached, int seed, int index, int count)
    {
        if (body.Composed is not null)
        {
            bool ring = frontage >= 48f && depth >= 48f;
            int pitchC = DefaultPitch(body, seed);
            var placeC = new TerracePlace(pitchC, index, count);
            return FamilyBodyBuilder.BuildComposed(body, frontage, depth, storeys, attached, corner: index == 0, ring, placeC, variantIndex: seed + index);
        }

        if (body.Tower is not null)
        {
            int podium = Math.Min(3, Math.Max(1, storeys / 10));
            return FamilyBodyBuilder.BuildTower(body, frontage, depth, storeys, podium, frontage * 0.5f, depth * 0.5f);
        }

        if (body.Midrise is not null)
        {
            bool ring = frontage >= 48f && depth >= 48f;
            return FamilyBodyBuilder.BuildMidrise(body, frontage, depth, storeys, ring, attached);
        }

        if (body.House is not null)
        {
            MansionGrounds grounds = (seed % 2 == 0) ? MansionGrounds.OneHousehold : MansionGrounds.Apartments;
            return FamilyBodyBuilder.BuildHouse(body, frontage, depth, storeys, seed, seed, grounds);
        }

        int pitch = DefaultPitch(body, seed);
        var place = new TerracePlace(pitch, index, count);
        if (body.Shop is not null)
        {
            return FamilyBodyBuilder.BuildShop(body, frontage, depth, storeys, attached, corner: index == 0, seed, seed, place);
        }

        if (body.Workshop is { Form: not WorkshopForm.PanelShed })
        {
            return FamilyBodyBuilder.BuildWorkshop(body, frontage, depth, storeys, attached, seed, seed, place);
        }

        return FamilyBodyBuilder.Build(body, frontage, depth, storeys, attached, place);
    }

    private static int DefaultPitch(FamilyBody body, int seed)
    {
        Bounds? range = body.Terrace?.PitchDegrees ?? body.Apartment?.PitchDegrees
            ?? body.Shop?.PitchDegrees ?? body.Workshop?.PitchDegrees;
        if (range is not { } pitch) return 0;
        long span = Math.Max(1, pitch.High - pitch.Low + 1);
        return (int)(pitch.Low + (Math.Abs(seed) % span));
    }

    private static float Midpoint(Bounds? bounds, float fallback) =>
        bounds is { } b ? MathF.Round((b.Low + b.High) * 0.5f) : fallback;
}
