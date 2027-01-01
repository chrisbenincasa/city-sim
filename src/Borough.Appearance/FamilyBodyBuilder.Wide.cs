using System.Numerics;

namespace Borough.Appearance;

/// <summary>
/// The contemporary and mid-century wide house forms: a row of houses on a 12-84 m Lot, varied by roof
/// and plan. Each deep form stands its street form on a double-pile front over the first part of the Lot,
/// with flat-roofed outriggers running back to the end.
/// </summary>
/// <remarks>
/// <c>scripts/art/wide-house-forms.py</c> drew the options; this file is the reference. Every pitched roof
/// carries ridge and hip caps, verges and eaves gutters. The deep plan draws about 80% of the floor its
/// footprint and storeys hold, within the drawing's allowance (<c>docs/07-the-drawing.md</c>).
/// </remarks>
public static partial class FamilyBodyBuilder
{
    private static readonly string[] Metals = ["34383b", "4a4f53", "6e7377"];
    private static readonly string[] WidePanels = ["3a3e41", "5b6064", "8a8d86", "c8c3b8"];
    private static readonly string[] Whites = ["d8d6d0", "d6d2c8", "cfcac0"];
    private static readonly string[] ContemporaryDoors = ["c9a227", "2f4a5c", "b4472f", "2b2e31", "6b8f71", "d9d4c8"];
    private static readonly string[] MidCenturyDoors = ["c45a3b", "d8c27a", "2f4a5c", "6f8f7a", "eeeeea", "2b2e31"];
    private static readonly string[] MidCenturyPanels = ["a9c3cf", "d8c27a", "c45a3b", "d8d6d0", "6f8f7a"];
    private static readonly string[] MidCenturyTrims = ["eeeeea", "eeeeea", "2b2e31", "5a4632"];
    private static readonly string WidePlinth = Dressed("plinth", null, "6f6d68");
    private static readonly string Deck = Dressed("membrane", "bitumen", null);
    private static readonly (float Width, float Height) CapSize = (.18f, .05f), VergeSize = (.035f, .09f), GutterSize = (.07f, .065f);

    internal static bool IsWideForm(HouseVariant variant) => variant is HouseVariant.StaggeredGables
        or HouseVariant.FlatSetback or HouseVariant.Sawtooth or HouseVariant.Pavilions or HouseVariant.Span
        or HouseVariant.Butterfly or HouseVariant.Monopitch or HouseVariant.LowHip or HouseVariant.DeepFlat
        or HouseVariant.DeepGables or HouseVariant.DeepSawtooth or HouseVariant.DeepSpan;

    private static bool IsContemporary(HouseVariant variant) => variant is HouseVariant.StaggeredGables
        or HouseVariant.FlatSetback or HouseVariant.Sawtooth or HouseVariant.Pavilions or HouseVariant.DeepFlat
        or HouseVariant.DeepGables or HouseVariant.DeepSawtooth;

    /// <summary>The roof pitch in whole degrees a house of this form takes from the draw <paramref name="pitchSeed"/>; 0 for a flat roof.</summary>
    public static int HousePitchDegrees(HouseVariant variant, int pitchSeed, float frontage, float depth, int storeys) =>
        IsMansion(variant) ? 0 : (int)MathF.Round(IsWideForm(variant) ? WidePitch(variant, pitchSeed)
            : HouseLook.Draw(variant, pitchSeed, frontage, depth, storeys).Pitch);

    private static float WidePitch(HouseVariant variant, int seed)
    {
        (float low, float high) = variant switch
        {
            HouseVariant.StaggeredGables or HouseVariant.Pavilions or HouseVariant.DeepGables => (38f, 45f),
            HouseVariant.Sawtooth or HouseVariant.DeepSawtooth => (14f, 22f),
            HouseVariant.Span or HouseVariant.DeepSpan => (12f, 16f),
            HouseVariant.Butterfly => (8f, 14f),
            HouseVariant.Monopitch => (8f, 12f),
            HouseVariant.LowHip => (18f, 24f),
            _ => (0f, 0f),
        };
        return high == 0f ? 0f : new HouseDraw(((ulong)seed << 8) | 9).Range(low, high);
    }

    private static FamilyBodyMesh BuildWide(FamilyBody body, HouseVariant form, float frontage, float depth, int storeys, int seed, int pitch)
    {
        var mesh = new FamilyBodyMesh();
        var w = new Writer(mesh, body);
        WideLook s = WideLook.Draw(form, seed, frontage, depth, storeys) with { Pitch = WidePitch(form, pitch) };
        switch (form)
        {
            case HouseVariant.DeepFlat:
                DeepWide(w, s, HouseVariant.FlatSetback);
                break;
            case HouseVariant.DeepGables:
                DeepWide(w, s, HouseVariant.StaggeredGables);
                break;
            case HouseVariant.DeepSawtooth:
                DeepWide(w, s, HouseVariant.Sawtooth);
                break;
            case HouseVariant.DeepSpan:
                DeepWide(w, s, HouseVariant.Span);
                break;
            default:
                StreetWide(w, s, form);
                break;
        }

        EmitWideSockets(mesh, form, frontage, depth, storeys, seed);
        return mesh;
    }

    private static void StreetWide(Writer w, WideLook s, HouseVariant form)
    {
        switch (form)
        {
            case HouseVariant.StaggeredGables:
                StaggeredGables(w, s);
                break;
            case HouseVariant.FlatSetback:
                FlatSetback(w, s);
                break;
            case HouseVariant.Sawtooth:
                Sawtooth(w, s);
                break;
            case HouseVariant.Pavilions:
                Pavilions(w, s);
                break;
            case HouseVariant.Span:
                Span(w, s);
                break;
            case HouseVariant.Butterfly:
                Butterfly(w, s);
                break;
            case HouseVariant.Monopitch:
                Monopitch(w, s);
                break;
            default:
                LowHip(w, s);
                break;
        }
    }

    private enum UpperWindows
    {
        Wide,
        Pair,
        Full,
    }

    /// <summary>The parts a roof's ridge and hip caps, its verges and its gutters are drawn in.</summary>
    private sealed record RoofEdges(string Cap, string Verge, string Gutter);

    /// <summary>One wide house draw. <see cref="Y0"/> and <see cref="Y1"/> bound the street form, which a deep plan stops short of the Lot's back.</summary>
    private sealed record WideLook
    {
        public required int Seed { get; init; }
        public required float W { get; init; }
        public required float D { get; init; }
        public required float Y0 { get; init; }
        public required float Y1 { get; init; }
        public required int Storeys { get; init; }
        public required bool Contemporary { get; init; }
        public required string Roof { get; init; }
        public required RoofEdges Edges { get; init; }
        public required string Trim { get; init; }
        public required string Frame { get; init; }
        public required string Ground { get; init; }
        public required string Upper { get; init; }
        public required string End { get; init; }
        public required string Accent { get; init; }
        public required string Fin { get; init; }
        public required string[] Doors { get; init; }
        public required float Eaves { get; init; }
        public required bool Panels { get; init; }
        public required UpperWindows Windows { get; init; }
        public float Pitch { get; init; }

        public float H => Storeys * Storey;

        public static WideLook Draw(HouseVariant form, int seed, float frontage, float depth, int storeys) =>
            Draw(IsContemporary(form), seed, frontage, depth, storeys);

        public static WideLook Draw(bool contemporary, int seed, float frontage, float depth, int storeys)
        {
            var r = new HouseDraw(((ulong)seed << 8) | 1);
            string brick = Dressed("wall", r.Pick(NaturalBricks), null);
            string roof, trim, frame, ground, upper, accent;
            RoofEdges edges;
            string[] doors;
            if (contemporary)
            {
                string metal = r.Pick(Metals);
                roof = Dressed("roof", "standing-seam", metal);
                string edge = Dressed("trim", null, metal);
                edges = new RoofEdges(edge, edge, edge);
                string timber = Dressed("wall", r.Chance(.5f) ? "wood-siding-011" : "hinoki-planks", null);
                string render = Dressed("wall", "painted-plaster-wall", r.Pick(Whites));
                string cladding = new HouseDraw(((ulong)seed << 8) | 3).Chance(.5f) ? "standing-seam" : "concrete-tile-facade";
                string panel = Dressed("wall", cladding, r.Pick(WidePanels));
                (ground, upper) = r.Pick(6) switch
                {
                    0 => (brick, brick),
                    1 => (render, render),
                    2 => (timber, timber),
                    3 => (brick, timber),
                    4 => (render, panel),
                    _ => (brick, panel),
                };
                frame = Dressed("frame", null, r.Pick(["2b2e31", "2b2e31", "eeeeea", "6b5a45"]));
                trim = Dressed("trim", null, "3a3d40");
                doors = Sample(ref r, ContemporaryDoors, 3);
                accent = upper != timber ? timber : panel;
            }
            else
            {
                roof = Dressed("roof", r.Chance(.5f) ? "roofing-tiles-007" : "roofing-tiles-008", null);
                ground = upper = r.Chance(.75f) ? brick : Dressed("wall", "painted-plaster-wall", "d8d6d0");
                accent = r.Pick(3) switch
                {
                    0 => Dressed("wall", "clay-roof-tiles-02", null),
                    1 => Dressed("wall", "wood-siding-005", null),
                    _ => Dressed("wall", "white-planks-clean", r.Pick(MidCenturyPanels)),
                };
                frame = Dressed("frame", null, r.Pick(["eeeeea", "eeeeea", "2b2e31"]));
                trim = Dressed("trim", null, new HouseDraw(((ulong)seed << 8) | 4).Pick(MidCenturyTrims));
                edges = new RoofEdges(roof, trim, trim);
                doors = Sample(ref r, MidCenturyDoors, 3);
            }

            return new WideLook
            {
                Seed = seed,
                W = frontage,
                D = depth,
                Y0 = -depth / 2f,
                Y1 = depth / 2f,
                Storeys = storeys,
                Contemporary = contemporary,
                Roof = roof,
                Edges = edges,
                Trim = trim,
                Frame = frame,
                Ground = ground,
                Upper = upper,
                End = upper,
                Accent = accent,
                Fin = brick,
                Doors = doors,
                Eaves = contemporary ? .05f : .45f,
                Panels = !contemporary,
                Windows = (UpperWindows)r.Pick(3),
            };
        }

        private static string[] Sample(ref HouseDraw r, string[] paints, int count)
        {
            string[] pool = [.. paints];
            for (int i = 0; i < count; i++)
            {
                int j = i + r.Pick(pool.Length - i);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }

            return [.. pool.Select(p => Dressed("door", null, p)).Take(count)];
        }
    }

    private static HouseDraw Proportions(WideLook s) => new(((ulong)s.Seed << 8) | 5);

    private static (int Count, float Width) WideHouses(float frontage, float width)
    {
        int n = frontage >= 12f ? Math.Max(2, (int)MathF.Round(frontage / width)) : 1;
        return (n, frontage / n);
    }

    private static void Cuboid(Writer w, Vector3 a, Vector3 b, string part) => w.Box(Vector3.Min(a, b), Vector3.Max(a, b), part);

    /// <summary>A wall in the look's ground and upper dressing, with framed windows and a base course.</summary>
    /// <param name="flushStart">Stop the base course at the wall's start rather than wrapping the corner there.</param>
    /// <param name="flushEnd">Stop the base course at the wall's end.</param>
    private static void WideFace(Writer w, WideLook s, Face face, float width, float height, List<Opening> openings, string door,
        bool flushStart = false, bool flushEnd = false)
    {
        if (s.Upper != s.Ground && height > Storey)
        {
            w.Facade(face, width, Storey, openings.FindAll(o => o.V < Storey), s.Ground, s.Trim, door, s.Frame);
            var upper = new Face(face.Point(0f, Storey), face.Along, face.Outward);
            w.Facade(upper, width, height - Storey, [.. openings.Where(o => o.V >= Storey).Select(o => o with { V = o.V - Storey })],
                s.Upper, s.Trim, door, s.Frame);
            // Crisp horizontal flashing band where ground and upper cladding meet.
            w.Slab(face, flushStart ? 0f : -.02f, flushEnd ? width : width + .02f, Storey - .045f, Storey + .045f, -.04f, 0f, s.Trim);
        }
        else
        {
            w.Facade(face, width, height, openings, s.Ground, s.Trim, door, s.Frame);
        }

        foreach (Opening o in openings)
        {
            if (o.Kind != OpeningKind.Window) continue;
            float a = o.U, b = o.U + o.W, v = o.V, h = o.V + o.H;
            w.Slab(face, a, b, v, v + .07f, Reveal - .06f, Reveal, s.Frame);
            w.Slab(face, a, b, h - .07f, h, Reveal - .06f, Reveal, s.Frame);
            w.Slab(face, a, a + .07f, v, h, Reveal - .06f, Reveal, s.Frame);
            w.Slab(face, b - .07f, b, v, h, Reveal - .06f, Reveal, s.Frame);
            // Subtle upper drip header above framed openings.
            if (h + .06f <= height)
            {
                w.Slab(face, a - .03f, b + .03f, h, h + .05f, -.04f, .02f, s.Trim);
            }
        }

        w.Slab(face, flushStart ? 0f : -.02f, flushEnd ? width : width + .02f, 0f, .15f, -.03f, 0f, WidePlinth);
    }

    private static List<Opening> ContemporaryFront(float w, int storeys, UpperWindows windows, bool mirror, bool door)
    {
        float F(float u, float width) => mirror ? w - u - width : u;
        var openings = new List<Opening>();
        float x = .5f;
        if (door)
        {
            openings.Add(new Opening(F(x, 1.1f), .15f, 1.1f, 2.4f, OpeningKind.Door));
            openings.Add(new Opening(F(x + 1.2f, .45f), .15f, .45f, 2.4f, OpeningKind.Window));
            x += 1.9f;
        }

        float ground = w - x - .5f;
        if (ground >= 1f) openings.Add(new Opening(F(x, ground), .45f, ground, 2.1f, OpeningKind.Window));
        for (int k = 1; k < storeys; k++)
        {
            float v = k * Storey;
            if (windows == UpperWindows.Full && w >= 5f)
            {
                float b = MathF.Min(w - 2f, 3.2f);
                openings.Add(new Opening(F((w - b) / 2f, b), v + .15f, b, 2.9f, OpeningKind.Window));
            }
            else if (windows == UpperWindows.Pair && w >= 5.5f)
            {
                openings.Add(new Opening(F((w * .2f) - .45f, .9f), v + .2f, .9f, 2.8f, OpeningKind.Window));
                openings.Add(new Opening(F((w * .62f) - 1.1f, 2.2f), v + .7f, 2.2f, 1.6f, OpeningKind.Window));
            }
            else
            {
                float b = MathF.Min(w - 1.6f, 4.2f);
                openings.Add(new Opening(F((w - b) / 2f, b), v + .6f, b, 1.8f, OpeningKind.Window));
            }
        }

        return openings;
    }

    private static List<Opening> MidCenturyFront(float w, int storeys, bool mirror, bool door)
    {
        float F(float u, float width) => mirror ? w - u - width : u;
        var openings = new List<Opening>();
        float x = .5f;
        if (door)
        {
            openings.Add(new Opening(F(x, 1f), .15f, 1f, 2.3f, OpeningKind.Door));
            x += 1.3f;
        }

        float ground = w - x - .5f;
        if (ground >= 1f) openings.Add(new Opening(F(x, ground), .75f, ground, 1.55f, OpeningKind.Window));
        for (int k = 1; k < storeys; k++) openings.Add(new Opening(F(.5f, w - 1f), (k * Storey) + .95f, w - 1f, 1.35f, OpeningKind.Window));
        return openings;
    }

    private static List<Opening> WideBack(float w, int storeys, bool contemporary)
    {
        float b = MathF.Min(w - 1.4f, 4f), upper = MathF.Min(w - 2f, 3f);
        List<Opening> openings = contemporary
            ? [new((w - b) / 2f, .15f, b, 2.4f, OpeningKind.Window)]
            : [new(.5f, .15f, 1f, 2.3f, OpeningKind.Door), new(1.8f, .75f, w - 2.3f, 1.55f, OpeningKind.Window)];
        for (int k = 1; k < storeys; k++) openings.Add(new Opening((w - upper) / 2f, (k * Storey) + .7f, upper, 1.6f, OpeningKind.Window));
        return openings;
    }

    /// <summary>A row of <paramref name="n"/> houses from <paramref name="x0"/>, fronts facing -Y at <paramref name="y0"/>.</summary>
    /// <remarks>A row end without its side wall stops its base courses flush with the end.</remarks>
    private static void WideRow(Writer w, WideLook s, int n, float width, float x0, float y0, float y1, int storeys,
        bool front = true, bool back = true, bool left = true, bool right = true, bool door = true, float z0 = 0f, int first = 0)
    {
        float H = storeys * Storey;
        for (int i = 0; i < n; i++)
        {
            float x = x0 + (i * width);
            int k = first + i;
            string paint = s.Doors[k % s.Doors.Length];
            if (front)
            {
                var face = new Face(new Vector3(x, y0, z0), Vector3.UnitX, -Vector3.UnitY);
                List<Opening> openings = s.Contemporary
                    ? ContemporaryFront(width, storeys, s.Windows, k % 2 == 1, door)
                    : MidCenturyFront(width, storeys, k % 2 == 1, door);
                WideFace(w, s, face, width, H, openings, paint, flushStart: i == 0 && !left, flushEnd: i == n - 1 && !right);
                foreach (Opening o in openings)
                {
                    if (o.Kind == OpeningKind.Door)
                    {
                        // Entry threshold step; mid-century keeps its wide slab canopy while contemporary uses Blender EntryCanopyModern sockets.
                        w.Slab(face, o.U - .10f, o.U + o.W + .10f, 0f, .15f, -.36f, 0f, WidePlinth);
                        if (!s.Contemporary) w.Slab(face, o.U - .4f, o.U + o.W + .4f, 2.5f, 2.62f, -1f, 0f, s.Trim);
                    }
                    else if (s.Contemporary && o.V > Storey && o.H > 2.5f)
                    {
                        // Glazed Juliet balcony guardrail with top/bottom rails and vertical posts.
                        w.Slab(face, o.U + .04f, o.U + o.W - .04f, o.V + .12f, o.V + .95f, -.07f, -.05f, "glass");
                        w.Slab(face, o.U, o.U + o.W, o.V + .95f, o.V + 1.01f, -.09f, -.02f, s.Frame);
                        w.Slab(face, o.U, o.U + o.W, o.V + .08f, o.V + .13f, -.09f, -.02f, s.Frame);
                        w.Slab(face, o.U, o.U + .05f, o.V + .08f, o.V + 1.01f, -.09f, 0f, s.Frame);
                        w.Slab(face, o.U + o.W - .05f, o.U + o.W, o.V + .08f, o.V + 1.01f, -.09f, 0f, s.Frame);
                        if (o.W >= 2.2f)
                        {
                            float mid = o.U + (o.W * .5f);
                            w.Slab(face, mid - .025f, mid + .025f, o.V + .08f, o.V + 1.01f, -.09f, -.02f, s.Frame);
                        }
                    }
                }

                // Vertical rainwater downpipe at module boundaries on multi-storey street elevations.
                if (storeys >= 2 && z0 < .1f && i > 0)
                {
                    w.Slab(face, -.035f, .035f, .15f, H - .05f, -.07f, 0f, s.Edges.Gutter);
                }

                if (s.Panels)
                {
                    for (int f = 1; f < storeys; f++) w.Slab(face, .45f, width - .45f, (f * Storey) - .95f, (f * Storey) + .95f, -.03f, 0f, s.Accent);
                }
            }

            if (back)
            {
                var face = new Face(new Vector3(x + width, y1, z0), -Vector3.UnitX, Vector3.UnitY);
                WideFace(w, s, face, width, H, WideBack(width, storeys, s.Contemporary), paint,
                    flushStart: i == n - 1 && !right, flushEnd: i == 0 && !left);
            }
        }

        float d = y1 - y0;
        var windows = new List<Opening>();
        if (d >= 4f && s.Contemporary)
        {
            for (int f = 0; f < storeys; f++) windows.Add(new Opening((d * .5f) - .45f, (f * Storey) + .5f, .9f, 2f, OpeningKind.Window));
        }

        if (left) WideFace(w, s, new Face(new Vector3(x0, y1, z0), -Vector3.UnitY, -Vector3.UnitX), d, H, windows, s.Doors[0]);
        if (right) WideFace(w, s, new Face(new Vector3(x0 + (n * width), y0, z0), Vector3.UnitY, Vector3.UnitX), d, H, windows, s.Doors[0]);
    }

    /// <param name="flush">Sides on a party line, whose coping stops at the line rather than oversailing it.</param>
    private static void Parapet(Writer w, WideLook s, float x0, float x1, float y0, float y1, float z, string? material = null,
        float height = .45f, AttachedSides flush = AttachedSides.None)
    {
        const float Wall = .25f, Over = .03f;
        string wall = material ?? s.Upper;
        float left = flush.HasFlag(AttachedSides.Left) ? 0f : Over, right = flush.HasFlag(AttachedSides.Right) ? 0f : Over;
        w.Box(new Vector3(x0, y0, z - .05f), new Vector3(x1, y1, z + .02f), Deck);
        w.Box(new Vector3(x0, y0, z), new Vector3(x1, y0 + Wall, z + height), wall);
        w.Box(new Vector3(x0, y1 - Wall, z), new Vector3(x1, y1, z + height), wall);
        w.Box(new Vector3(x0, y0, z), new Vector3(x0 + Wall, y1, z + height), wall);
        w.Box(new Vector3(x1 - Wall, y0, z), new Vector3(x1, y1, z + height), wall);
        float top = z + height, coping = top + .06f;
        w.Box(new Vector3(x0 - left, y0 - Over, top), new Vector3(x1 + right, y0 + Wall + Over, coping), s.Trim);
        w.Box(new Vector3(x0 - left, y1 - Wall - Over, top), new Vector3(x1 + right, y1 + Over, coping), s.Trim);
        w.Box(new Vector3(x0 - left, y0 - Over, top), new Vector3(x0 + Wall + Over, y1 + Over, coping), s.Trim);
        w.Box(new Vector3(x1 - Wall - Over, y0 - Over, top), new Vector3(x1 + right, y1 + Over, coping), s.Trim);
    }

    /// <summary>A tall window up the face of a front gable standing at <paramref name="y"/>.</summary>
    private static void GableGlass(Writer w, WideLook s, float cx, float y, float half)
    {
        float top = s.H + ((half - .75f) * MathF.Tan(s.Pitch * MathF.PI / 180f)) - .35f, low = s.H + .3f;
        if (top <= s.H + 1f) return;
        w.Box(new Vector3(cx - .75f, y - .03f, low), new Vector3(cx + .75f, y, top), "glass");
        w.Box(new Vector3(cx - .75f, y - .06f, low), new Vector3(cx + .75f, y - .03f, low + .07f), s.Frame);
        w.Box(new Vector3(cx - .75f, y - .06f, top - .07f), new Vector3(cx + .75f, y - .03f, top), s.Frame);
        w.Box(new Vector3(cx - .75f, y - .06f, low), new Vector3(cx - .68f, y - .03f, top), s.Frame);
        w.Box(new Vector3(cx + .68f, y - .06f, low), new Vector3(cx + .75f, y - .03f, top), s.Frame);
    }

    /// <summary>A cap sitting on a ridge or hip line from <paramref name="a"/> to <paramref name="b"/>.</summary>
    private static void RidgeCap(Writer w, string part, Vector3 a, Vector3 b)
    {
        Vector3 d = Vector3.Normalize(b - a);
        Vector3 u = Vector3.Normalize(Vector3.Cross(d, Vector3.UnitZ));
        Vector3 v = Vector3.Normalize(Vector3.Cross(u, d));
        if (v.Z < 0f) v = -v;
        Vector3 lift = v * (CapSize.Height / 2f);
        w.Beam(a + lift, b + lift, u * CapSize.Width, lift, part);
    }

    /// <summary>A gutter under the eave from <paramref name="a"/> to <paramref name="b"/>, hung on its outward side and running past each verge.</summary>
    private static void EaveGutter(Writer w, string part, Vector3 a, Vector3 b, Vector3 outward)
    {
        Vector3 past = Vector3.Normalize(b - a) * (VergeSize.Width * 2f);
        Vector3 drop = (outward * GutterSize.Width) - new Vector3(0f, 0f, GutterSize.Height * .9f);
        w.Beam(a + drop - past, b + drop + past, outward * GutterSize.Width, new Vector3(0f, 0f, GutterSize.Height), part);
    }

    /// <summary>
    /// Trim round one roof slope from its eave corners to its top corners: a cap along the top, a verge
    /// down each sloping side and a gutter under the eave.
    /// </summary>
    private static void SlopeEdges(Writer w, RoofEdges e, Vector3 lowA, Vector3 lowB, Vector3 highA, Vector3 highB,
        bool ridge = true, bool gutter = true)
    {
        Vector3 along = Vector3.Normalize(lowB - lowA), upSlope = Vector3.Normalize(highA - lowA);
        Vector3 normal = Vector3.Normalize(Vector3.Cross(along, upSlope));
        if (normal.Z < 0f) normal = -normal;
        if (ridge) RidgeCap(w, e.Cap, highA, highB);
        foreach ((Vector3 low, Vector3 high, float side) in (ReadOnlySpan<(Vector3, Vector3, float)>)[(lowA, highA, -1f), (lowB, highB, 1f)])
        {
            Vector3 offset = (along * (side * VergeSize.Width)) - (normal * (VergeSize.Height * .4f));
            w.Beam(low + offset, high + offset, along * VergeSize.Width, normal * VergeSize.Height, e.Verge);
        }

        if (gutter) EaveGutter(w, e.Gutter, lowA, lowB, Vector3.Normalize(new Vector3(-upSlope.X, -upSlope.Y, 0f)));
    }

    /// <summary>Trim round a gable that <see cref="HipGable(Writer, string, string, bool, float, float, float, float, float, float, float, bool, bool, float)"/> drew with the same arguments and no hip.</summary>
    private static void GableEdges(Writer w, RoofEdges e, bool alongY, float cx, float cy, float A, float L, float H, float pitch, float eaves)
    {
        Vector3 P(float a, float l, float z) => alongY ? new Vector3(cx + a, cy + l, z) : new Vector3(cx + l, cy + a, z);
        float t = MathF.Tan(pitch * MathF.PI / 180f);
        float top = H + (A * t), low = H - (eaves * t), ae = A + eaves, le = L + eaves;
        foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
        {
            SlopeEdges(w, e, P(side * ae, -le, low), P(side * ae, le, low), P(0f, -le, top), P(0f, le, top), ridge: side > 0f);
        }
    }

    /// <summary>Caps and gutters round a full hip that <see cref="HipGable(Writer, string, string, bool, float, float, float, float, float, float, float, bool, bool, float)"/> drew with the same arguments.</summary>
    private static void HipEdges(Writer w, RoofEdges e, bool alongY, float cx, float cy, float A, float L, float H, float pitch, float eaves)
    {
        Vector3 P(float a, float l, float z) => alongY ? new Vector3(cx + a, cy + l, z) : new Vector3(cx + l, cy + a, z);
        Vector3 Dir(float a, float l) => alongY ? new Vector3(a, l, 0f) : new Vector3(l, a, 0f);
        float t = MathF.Tan(pitch * MathF.PI / 180f);
        float top = H + (A * t), low = H - (eaves * t), ae = A + eaves, le = L + eaves, ry = MathF.Max(0f, le - ae);
        if (ry > 0f) RidgeCap(w, e.Cap, P(0f, -ry, top), P(0f, ry, top));
        foreach (float f in (ReadOnlySpan<float>)[-1f, 1f])
        {
            RidgeCap(w, e.Cap, P(0f, f * ry, top), P(-ae, f * le, low));
            RidgeCap(w, e.Cap, P(0f, f * ry, top), P(ae, f * le, low));
            EaveGutter(w, e.Gutter, P(f * ae, -le, low), P(f * ae, le, low), Dir(f, 0f));
            EaveGutter(w, e.Gutter, P(-ae, f * le, low), P(ae, f * le, low), Dir(0f, f));
        }
    }

    /// <summary>One steep front gable to each house, no eaves, every other house set back from the street.</summary>
    private static void StaggeredGables(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(5.5f, 7f));
        float step = r.Range(1.2f, 2f);
        int first = r.Pick(2);
        for (int i = 0; i < n; i++)
        {
            float x0 = (-s.W / 2f) + (i * width);
            bool back = n > 1 && i % 2 != first;
            float y0 = s.Y0 + (back ? step : 0f);
            WideRow(w, s, 1, width, x0, y0, s.Y1, s.Storeys, left: !back || i == 0, right: !back || i == n - 1, first: i);
            HipGable(w, s.Roof, s.End, alongY: true, x0 + (width / 2f), (y0 + s.Y1) / 2f, width / 2f, (s.Y1 - y0) / 2f, s.H, s.Pitch, 0f,
                front: true, back: true, s.Eaves);
            GableEdges(w, s.Edges, alongY: true, x0 + (width / 2f), (y0 + s.Y1) / 2f, width / 2f, (s.Y1 - y0) / 2f, s.H, s.Pitch, s.Eaves);
            GableGlass(w, s, x0 + (width / 2f), y0, width / 2f);
        }
    }

    /// <summary>
    /// Flat roofed. At three storeys the top storey stands back behind a roof terrace; below that, framed
    /// boxes stand out round every other upper window.
    /// </summary>
    private static void FlatSetback(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(6f, 8f));
        float X = s.W / 2f;
        int low = s.Storeys >= 3 ? s.Storeys - 1 : s.Storeys;
        float lowH = low * Storey;
        WideRow(w, s, n, width, -X, s.Y0, s.Y1, low);
        Parapet(w, s, -X, X, s.Y0, s.Y1, lowH);
        if (low < s.Storeys)
        {
            float back = r.Range(1.8f, 2.6f);
            WideLook top = s with { Ground = s.Accent, Upper = s.Accent, Windows = UpperWindows.Full };
            WideRow(w, top, n, width, -X, s.Y0 + back, s.Y1, 1, door: false, z0: lowH);
            w.Box(new Vector3(-X - .3f, s.Y0 + back - .4f, lowH + Storey), new Vector3(X + .3f, s.Y1 + .3f, lowH + Storey + .25f), s.Trim);
            w.Box(new Vector3(-X + .3f, s.Y0 + .1f, lowH + .5f), new Vector3(X - .3f, s.Y0 + .14f, lowH + 1.05f), "glass");
            // Top handrail and vertical mullions along the setback terrace glass balustrade.
            w.Box(new Vector3(-X + .25f, s.Y0 + .08f, lowH + 1.05f), new Vector3(X - .25f, s.Y0 + .16f, lowH + 1.11f), s.Frame);
            int posts = Math.Max(2, (int)MathF.Ceiling(s.W / 3.2f));
            for (int p = 0; p <= posts; p++)
            {
                float px = -X + .28f + ((s.W - .56f) * p / posts);
                w.Box(new Vector3(px - .025f, s.Y0 + .08f, lowH + .45f), new Vector3(px + .025f, s.Y0 + .16f, lowH + 1.05f), s.Frame);
            }

            for (int i = 1; i < n; i++)
            {
                float x = -X + (i * width);
                w.Box(new Vector3(x - .04f, s.Y0 + .25f, lowH), new Vector3(x + .04f, s.Y0 + back, lowH + 1.8f), s.Accent);
            }

            return;
        }

        for (int i = 0; i < n; i += 2)
        {
            var face = new Face(new Vector3(-X + (i * width), s.Y0, 0f), Vector3.UnitX, -Vector3.UnitY);
            foreach (Opening o in ContemporaryFront(width, s.Storeys, s.Windows, i % 2 == 1, door: true))
            {
                if (o.V <= Storey) continue;
                float a = o.U, b = o.U + o.W, v = o.V, h = o.V + o.H;
                w.Slab(face, a - .2f, b + .2f, v - .2f, v, -.5f, 0f, s.Accent);
                w.Slab(face, a - .2f, b + .2f, h, h + .2f, -.5f, 0f, s.Accent);
                w.Slab(face, a - .2f, a, v, h, -.5f, 0f, s.Accent);
                w.Slab(face, b, b + .2f, v, h, -.5f, 0f, s.Accent);
                break;
            }
        }
    }

    /// <summary>A mono-pitch to each house, all rising the same way, a clerestory in each step.</summary>
    private static void Sawtooth(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(6f, 7.5f));
        float d = r.Chance(.5f) ? 1f : -1f;
        float rise = width * MathF.Tan(s.Pitch * MathF.PI / 180f), e = s.Eaves, H = s.H, y0 = s.Y0, y1 = s.Y1;
        WideRow(w, s, n, width, -s.W / 2f, y0, y1, s.Storeys);
        for (int i = 0; i < n; i++)
        {
            float a = (-s.W / 2f) + (i * width), b = a + width;
            (float lo, float hi) = d > 0f ? (a, b) : (b, a);
            Sheet(w, s.Roof, [new(lo, y0 - e, H), new(hi, y0 - e, H + rise), new(hi, y1 + e, H + rise), new(lo, y1 + e, H)], Vector3.UnitZ);
            SlopeEdges(w, s.Edges, new(lo, y0 - e, H), new(lo, y1 + e, H), new(hi, y0 - e, H + rise), new(hi, y1 + e, H + rise));
            Shape(w, s.End, [new(lo, y0, H), new(hi, y0, H), new(hi, y0, H + rise)], -Vector3.UnitY);
            Shape(w, s.End, [new(lo, y1, H), new(hi, y1, H), new(hi, y1, H + rise)], Vector3.UnitY);
            Shape(w, s.End, [new(hi, y0, H), new(hi, y1, H), new(hi, y1, H + rise), new(hi, y0, H + rise)], new Vector3(d, 0f, 0f));
            int step = d > 0f ? i + 1 : i;
            if (step > 0 && step < n && rise > 1.2f)
            {
                float x = hi + (d * .02f);
                Cuboid(w, new Vector3(x, y0 + .6f, H + .3f), new Vector3(x + (d * .03f), y1 - .6f, H + rise - .3f), "glass");
            }
        }
    }

    /// <summary>Front-gabled pavilions joined by flat-roofed links set back from the street. The doors are in the links.</summary>
    private static void Pavilions(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        float link = r.Range(2.8f, 3.4f), recess = r.Range(1.6f, 2.4f);
        int count = Math.Max(1, (int)MathF.Round((s.W + link) / (r.Range(7f, 8.5f) + link)));
        float pavilion = count > 1 ? (s.W - ((count - 1) * link)) / count : s.W - link;
        int linkStoreys = s.Storeys <= 2 ? s.Storeys : s.Storeys - 1;
        WideLook linked = s with { Ground = s.Accent, Upper = s.Accent, Windows = UpperWindows.Wide };
        float x = -s.W / 2f;
        int k = 0;
        for (int i = 0; i < count; i++)
        {
            WideRow(w, s, 1, pavilion, x, s.Y0, s.Y1, s.Storeys, door: k == 0 && count > 1, first: k);
            HipGable(w, s.Roof, s.End, alongY: true, x + (pavilion / 2f), (s.Y0 + s.Y1) / 2f, pavilion / 2f, (s.Y1 - s.Y0) / 2f, s.H,
                s.Pitch, 0f, front: true, back: true, s.Eaves);
            GableEdges(w, s.Edges, alongY: true, x + (pavilion / 2f), (s.Y0 + s.Y1) / 2f, pavilion / 2f, (s.Y1 - s.Y0) / 2f, s.H, s.Pitch, s.Eaves);
            GableGlass(w, s, x + (pavilion / 2f), s.Y0, pavilion / 2f);
            x += pavilion;
            k++;
            if (i == count - 1 && count > 1) break;
            bool last = i == count - 1;
            WideRow(w, linked, 1, link, x, s.Y0 + recess, s.Y1, linkStoreys, left: false, right: last, first: k);
            Parapet(w, linked, x, x + link, s.Y0 + recess, s.Y1, linkStoreys * Storey);
            x += link;
            k++;
        }
    }

    /// <summary>A shallow side gable over narrow houses, brick cross walls standing forward between them, panels under ribbon windows.</summary>
    private static void Span(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(5.2f, 6.4f));
        float X = s.W / 2f, e = s.Eaves, H = s.H, t = MathF.Tan(s.Pitch * MathF.PI / 180f);
        WideRow(w, s, n, width, -X, s.Y0, s.Y1, s.Storeys);
        HipGable(w, s.Roof, s.End, alongY: false, 0f, (s.Y0 + s.Y1) / 2f, (s.Y1 - s.Y0) / 2f, X, H, s.Pitch, 0f, front: true, back: true, e);
        GableEdges(w, s.Edges, alongY: false, 0f, (s.Y0 + s.Y1) / 2f, (s.Y1 - s.Y0) / 2f, X, H, s.Pitch, e);
        foreach ((float y, float f) in (ReadOnlySpan<(float, float)>)[(s.Y0, -1f), (s.Y1, 1f)])
        {
            float face = y + (f * e);
            w.Box(new Vector3(-X - e, face - .03f, H - (e * t) - .28f), new Vector3(X + e, face + .03f, H - (e * t) + .02f), s.Trim);
            for (int i = 0; i <= n; i++)
            {
                float x = -X + (i * width);
                Cuboid(w, new Vector3(x - .13f, y, 0f), new Vector3(x + .13f, y + (f * .4f), H - .15f), s.Fin);
            }
        }
    }

    /// <summary>An inverted roof to each house, falling to a valley on the house's center line.</summary>
    private static void Butterfly(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(6.5f, 8f));
        const float E = .45f;
        float t = MathF.Tan(s.Pitch * MathF.PI / 180f), rise = width / 2f * t, H = s.H, y0 = s.Y0, y1 = s.Y1;
        WideRow(w, s, n, width, -s.W / 2f, y0, y1, s.Storeys);
        for (int i = 0; i < n; i++)
        {
            float a = (-s.W / 2f) + (i * width), b = a + width, c = (a + b) / 2f;
            float ea = i == 0 ? E : 0f, eb = i == n - 1 ? E : 0f;
            float za = H + rise + (ea * t), zb = H + rise + (eb * t);
            Sheet(w, s.Roof, [new(a - ea, y0 - E, za), new(c, y0 - E, H), new(c, y1 + E, H), new(a - ea, y1 + E, za)], Vector3.UnitZ);
            Sheet(w, s.Roof, [new(c, y0 - E, H), new(b + eb, y0 - E, zb), new(b + eb, y1 + E, zb), new(c, y1 + E, H)], Vector3.UnitZ);
            SlopeEdges(w, s.Edges, new(c, y0 - E, H), new(c, y1 + E, H), new(a - ea, y0 - E, za), new(a - ea, y1 + E, za), gutter: false);
            SlopeEdges(w, s.Edges, new(c, y0 - E, H), new(c, y1 + E, H), new(b + eb, y0 - E, zb), new(b + eb, y1 + E, zb),
                ridge: i == n - 1, gutter: false);
            foreach (float y in (ReadOnlySpan<float>)[y0, y1])
            {
                var outward = new Vector3(0f, MathF.Sign(y - ((y0 + y1) / 2f)), 0f);
                Shape(w, s.End, [new(a, y, H), new(c, y, H), new(a, y, H + rise)], outward);
                Shape(w, s.End, [new(c, y, H), new(b, y, H), new(b, y, H + rise)], outward);
            }

            w.Box(new Vector3(a - ea, y0 - E - .04f, H - .2f), new Vector3(b + eb, y0 - E, H + .02f), s.Trim);
        }

        foreach (float x in (ReadOnlySpan<float>)[-s.W / 2f, s.W / 2f])
        {
            Shape(w, s.End, [new(x, y0, H), new(x, y1, H), new(x, y1, H + rise), new(x, y0, H + rise)], new Vector3(MathF.Sign(x), 0f, 0f));
        }
    }

    /// <summary>One low mono-pitch rising toward the street, a clerestory band of timber and glass under its high edge.</summary>
    private static void Monopitch(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(5.5f, 7f));
        float X = s.W / 2f, H = s.H, y0 = s.Y0, y1 = s.Y1, depth = y1 - y0;
        float t = MathF.Min(MathF.Tan(s.Pitch * MathF.PI / 180f), 3f / depth), rise = depth * t;
        WideRow(w, s, n, width, -X, y0, y1, s.Storeys);
        for (int i = 0; i < n; i++)
        {
            var face = new Face(new Vector3(-X + (i * width), y0, H), Vector3.UnitX, -Vector3.UnitY);
            List<Opening> openings = rise > 1.2f ? [new(.4f, .3f, width - .8f, rise - .6f, OpeningKind.Window)] : [];
            w.Facade(face, width, rise, openings, s.Accent, s.Trim, s.Doors[0], s.Frame);
        }

        foreach (float x in (ReadOnlySpan<float>)[-X, X])
        {
            Shape(w, s.End, [new(x, y0, H), new(x, y1, H), new(x, y0, H + rise)], new Vector3(MathF.Sign(x), 0f, 0f));
        }

        const float Fore = .7f, Aft = .35f;
        float high = H + rise + (Fore * t);
        Sheet(w, s.Roof, [new(-X - .3f, y0 - Fore, high), new(X + .3f, y0 - Fore, high), new(X + .3f, y1 + Aft, H - (Aft * t)),
            new(-X - .3f, y1 + Aft, H - (Aft * t))], Vector3.UnitZ);
        SlopeEdges(w, s.Edges, new(-X - .3f, y1 + Aft, H - (Aft * t)), new(X + .3f, y1 + Aft, H - (Aft * t)),
            new(-X - .3f, y0 - Fore, high), new(X + .3f, y0 - Fore, high), ridge: false);
        w.Box(new Vector3(-X - .3f, y0 - Fore - .04f, high - .3f), new Vector3(X + .3f, y0 - Fore, high + .02f), s.Trim);
        for (int i = 0; i <= n; i++)
        {
            float x = -X + (i * width);
            w.Box(new Vector3(x - .13f, y0 - .4f, 0f), new Vector3(x + .13f, y0, H - .1f), s.Fin);
        }
    }

    /// <summary>A low hipped roof with deep eaves over the whole row, the upper storey hung with tiles or boards and a canopy along the ground floor.</summary>
    private static void LowHip(Writer w, WideLook s)
    {
        HouseDraw r = Proportions(s);
        (int n, float width) = WideHouses(s.W, r.Range(6f, 7.5f));
        float X = s.W / 2f;
        WideRow(w, s with { Upper = s.Accent, Panels = false }, n, width, -X, s.Y0, s.Y1, s.Storeys);
        HipGable(w, s.Roof, s.End, alongY: false, 0f, (s.Y0 + s.Y1) / 2f, (s.Y1 - s.Y0) / 2f, X, s.H, s.Pitch, 1f, front: true, back: true, .75f);
        HipEdges(w, s.Edges, alongY: false, 0f, (s.Y0 + s.Y1) / 2f, (s.Y1 - s.Y0) / 2f, X, s.H, s.Pitch, .75f);
        w.Box(new Vector3(-X + .2f, s.Y0 - 1f, 2.55f), new Vector3(X - .2f, s.Y0, 2.67f), s.Trim);
    }

    /// <summary>The street form over a double-pile front, flat-roofed outriggers running back to the end of the Lot.</summary>
    private static void DeepWide(Writer w, WideLook s, HouseVariant street)
    {
        float pile = 2f * Math.Clamp(s.D * .37f, 8f, 13f);
        float back = s.Y0 + pile, end = s.D / 2f;
        StreetWide(w, s with { Y1 = back }, street);
        if (end - back <= 1.5f) return;

        int storeys = Math.Max(1, s.Storeys - 1);
        (int n, float width) = WideHouses(s.W, 6.5f);
        for (int k = 1; k < n; k += 2) Outrigger((k * width) - (width / 2f), (k * width) + (width / 2f));
        if (n % 2 == 1) Outrigger((n * width) - (width / 2f), n * width);

        void Outrigger(float a, float b)
        {
            float x0 = (-s.W / 2f) + a, x1 = (-s.W / 2f) + b;
            WideRow(w, s, 1, x1 - x0, x0, back - .01f, end, storeys, front: false);
            Parapet(w, s, x0, x1, back - .01f, end, storeys * Storey);
        }
    }
}
