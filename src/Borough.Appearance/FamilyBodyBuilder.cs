using System.Numerics;

namespace Borough.Appearance;

public enum FamilyBodyDetail : byte
{
    Near,
    Far,
}

/// <summary>
/// A ground-floor door in a street-facing wall. <paramref name="Across"/> runs right along the frontage
/// as seen from the street, and <paramref name="Forward"/> runs toward the street to the wall's face.
/// Both are metres from the footprint centre. <paramref name="Width"/> is the opening's width and
/// <paramref name="Sill"/> its height above the ground, in metres.
/// </summary>
public readonly record struct FamilyDoor(float Across, float Forward, float Width, float Sill);

/// <summary>A generated body: one mesh per material part, in the order parts were first used, and its street doors.</summary>
public sealed class FamilyBodyMesh
{
    private readonly List<(string Part, ShellMesh Mesh)> _parts = [];
    private readonly List<FamilyDoor> _doors = [];
    private readonly List<BodySocket> _sockets = [];

    public IReadOnlyList<(string Part, ShellMesh Mesh)> Parts => _parts;

    /// <summary>The street doors, west to east along the frontage.</summary>
    public IReadOnlyList<FamilyDoor> Doors => _doors;

    /// <summary>Near-band architectural detail attachment sockets in Godot Y-up local space.</summary>
    public IReadOnlyList<BodySocket> Sockets => _sockets;

    internal void AddDoor(FamilyDoor door)
    {
        int at = _doors.FindIndex(d => d.Across > door.Across);
        _doors.Insert(at < 0 ? _doors.Count : at, door);
    }

    internal void AddSocket(BodySocket socket) => _sockets.Add(socket);

    internal ShellMesh Part(string name)
    {
        foreach ((string part, ShellMesh mesh) in _parts)
        {
            if (part == name) return mesh;
        }

        var fresh = new ShellMesh();
        _parts.Add((name, fresh));
        return fresh;
    }
}

/// <summary>
/// Builds a family's body at a Building's own size. The street face looks down +Z, the origin is
/// the footprint centre at ground level, and every storey is <see cref="ShellBuilder.StoreyMetres"/>.
/// </summary>
/// <remarks>
/// It follows <c>scripts/art/test-street.py</c>, which authors in Blender's Z-up frame with the
/// street face down -Y. Geometry is written in that frame and turned into Godot's Y-up frame as
/// each polygon is emitted, so the two sources stay line-for-line comparable. UVs are projected
/// the way the script's <c>project_uvs</c> does, at each part's true tile size.
/// </remarks>
public static partial class FamilyBodyBuilder
{
    private const float Storey = ShellBuilder.StoreyMetres;
    private const float Reveal = .18f;
    private const float PlinthHeight = .3f;

    // Higher sills are upper-floor balcony and terrace doors.
    private const float StreetDoorSill = 1.5f;

    /// <summary>The material parts a body is built from.</summary>
    public static readonly string[] PartNames =
    [
        "wall", "wall-end", "trim", "roof", "membrane", "glass", "door", "frame", "metal", "plinth",
        "spandrel", "reveal", "paving", "planter", "tree", "attic", "panel", "band", "accent", "canopy",
        "lobby", "court", "sedum", "plant", "solar",
    ];

    private static readonly int[][] BoxFaces = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]];

    /// <param name="attached">Side walls shared with a neighbour. They are blank, and a gable stops at them or hips down to a crosswise one.</param>
    /// <param name="place">Where a terrace body's house stands in its terrace, and the pitch the terrace shares.</param>
    public static FamilyBodyMesh Build(FamilyBody body, float frontage, float depth, int storeys,
        AttachedSides attached = AttachedSides.None, TerracePlace place = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Tower is not null) throw new ArgumentException("A tower body must be built with BuildTower().", nameof(body));
        if (body.Midrise is not null) throw new ArgumentException("A mid-rise body must be built with BuildMidrise().", nameof(body));
        if (body.House is not null) throw new ArgumentException("A house body must be built with BuildHouse().", nameof(body));
        if (body.Composed is not null) return BuildComposed(body, frontage, depth, storeys, attached, corner: false, ring: false, place, FamilyBodyDetail.Near);
        if (body.Terrace is { } terrace) return BuildTerrace(body, terrace, frontage, depth, storeys, attached, place);
        if (body.Apartment is { } apartment && Drawn(apartment, storeys) != ApartmentForm.Parapet)
        {
            return BuildApartment(body, apartment, frontage, depth, storeys, attached, place);
        }

        var mesh = new FamilyBodyMesh();
        var writer = new Writer(mesh, body);
        float height = storeys * Storey;
        float x = frontage / 2f;
        float y = depth / 2f;

        var front = new Face(new Vector3(-x, -y, 0), Vector3.UnitX, -Vector3.UnitY);
        var back = new Face(new Vector3(x, y, 0), -Vector3.UnitX, Vector3.UnitY);
        var left = new Face(new Vector3(-x, y, 0), -Vector3.UnitY, -Vector3.UnitX);
        var right = new Face(new Vector3(x, -y, 0), Vector3.UnitY, Vector3.UnitX);

        var street = new Found();
        var garden = new Found();
        var ends = new Found();
        Facade(writer, body, front, frontage, height, storeys, body.Street, isStreet: true, street);
        Facade(writer, body, back, frontage, height, storeys, body.Back, isStreet: false, garden);
        var party = new WallRule(BayRow.Blank, BayRow.Blank);
        Facade(writer, body, left, depth, height, storeys, attached.HasFlag(AttachedSides.Left) ? party : body.Side, isStreet: false, ends);
        Facade(writer, body, right, depth, height, storeys, attached.HasFlag(AttachedSides.Right) ? party : body.Side, isStreet: false, ends);

        float plinthLeft = attached.HasFlag(AttachedSides.Left) ? -x : -x - .05f;
        float plinthRight = attached.HasFlag(AttachedSides.Right) ? x : x + .05f;
        writer.Box(new Vector3(plinthLeft, -y - .05f, 0), new Vector3(plinthRight, y + .05f, PlinthHeight), "plinth");
        if (body.GableDegrees > 0f) Gable(writer, body, frontage, depth, height, attached, body.GableDegrees);
        else if (body.ParapetMetres > 0f) Parapet(writer, frontage, depth, height, body.ParapetMetres);
        else writer.Box(new Vector3(-x, -y, height - .2f), new Vector3(x, y, height), "membrane");

        if (body.Pilasters)
        {
            int bays = Bays(frontage, body.BayMetres);
            for (int bay = 0; bay <= bays; bay++)
            {
                float at = -x + (bay * frontage / bays);
                float top = height + body.ParapetMetres;
                writer.Box(new Vector3(at - .2f, -y - .2f, PlinthHeight), new Vector3(at + .2f, -y, top), "wall-end");
                writer.Box(new Vector3(at - .2f, y, PlinthHeight), new Vector3(at + .2f, y + .2f, top), "wall-end");
            }
        }

        foreach (float centre in street.Entries)
        {
            writer.Box(new Vector3(centre - 2f, -y - 1.4f, 3.1f), new Vector3(centre + 2f, -y - .2f, 3.25f), "trim");
        }

        foreach ((float low, float high) in body.ReceivingCanopy ? garden.Rollers : [])
        {
            writer.Box(new Vector3(low - .3f, y + .2f, 4.5f), new Vector3(high + .3f, y + 2.2f, 4.65f), "metal");
        }

        for (int unit = 0; unit < body.Plant; unit++)
        {
            float at = -x + (frontage * (unit + 1) / (body.Plant + 1));
            writer.Box(new Vector3(at - 2.5f, -2f, height), new Vector3(at + 2.5f, 2f, height + .35f), "metal");
            writer.Box(new Vector3(at - 2f, -1.5f, height + .35f), new Vector3(at + 2f, 1.5f, height + 1.5f), "metal");
        }

        RoofKit(writer, body, x, -y, y, height, street);
        if (body.PartyLine)
        {
            foreach (Face face in (ReadOnlySpan<Face>)[front, back])
            {
                writer.Slab(face, x - .15f, x + .15f, PlinthHeight, height, -.12f, 0f, "wall-end");
            }
        }

        if (body.Panels)
        {
            int bays = Bays(frontage, body.BayMetres);
            foreach (Face face in (ReadOnlySpan<Face>)[front, back])
            {
                for (int line = 0; line <= bays; line++)
                {
                    float u = line * frontage / bays;
                    writer.Slab(face, Math.Max(u - .06f, 0f), Math.Min(u + .06f, frontage), PlinthHeight, height, -.06f, 0f, "wall-end");
                }

                for (int floor = 1; floor < storeys; floor++)
                {
                    writer.Slab(face, 0f, frontage, (floor * Storey) - .1f, (floor * Storey) + .1f, -.06f, 0f, "wall-end");
                }
            }
        }

        if (body.Rooflights)
        {
            int bays = Bays(frontage, body.BayMetres);
            float across = depth * 7f / 32f;
            for (int bay = 0; bay < bays; bay++)
            {
                float at = -x + ((bay + .5f) * frontage / bays);
                foreach (float row in (ReadOnlySpan<float>)[-across, across])
                {
                    writer.Box(new Vector3(at - 1.3f, row - 1.6f, height), new Vector3(at + 1.3f, row + 1.6f, height + .3f), "metal");
                    writer.Box(new Vector3(at - 1.2f, row - 1.5f, height + .3f), new Vector3(at + 1.2f, row + 1.5f, height + .4f), "glass");
                }

                writer.Box(new Vector3(at - .25f, -.25f, height), new Vector3(at + .25f, .25f, height + .8f), "metal");
            }
        }

        EmitBlockSockets(mesh, body, frontage, depth, storeys);
        return mesh;
    }

    /// <summary>What a wall's bays leave for the body to add: entrance canopies, receiving canopies and roof hatches.</summary>
    private sealed class Found
    {
        public List<float> Entries { get; } = [];

        public List<(float Low, float High)> Rollers { get; } = [];

        /// <summary>The X of each stair stack's centre.</summary>
        public List<float> Stairs { get; } = [];
    }

    /// <summary>The whole bays a wall holds, each as near the family's bay width as the wall allows.</summary>
    public static int Bays(float length, float bayMetres) => Math.Max(1, (int)MathF.Round(length / bayMetres));

    /// <summary>
    /// The roof hatches, vents and party-line upstand of a flat roof whose street parapet stands at
    /// <paramref name="front"/>. A hatch stands over each street stair, or one behind the middle where
    /// the street wall has none.
    /// </summary>
    private static void RoofKit(Writer writer, FamilyBody body, float x, float front, float y, float height, Found street)
    {
        float frontage = 2f * x;
        if (body.RoofHatch && street.Stairs.Count == 0) writer.Box(new Vector3(-1f, 1f, height), new Vector3(1f, 2.2f, height + .5f), "metal");
        if (body.RoofHatch)
        {
            foreach (float stair in street.Stairs)
            {
                writer.Box(new Vector3(stair - 1f, front + 2.5f, height), new Vector3(stair + 1f, front + 3.7f, height + .5f), "metal");
            }
        }

        for (int vent = 0; vent < body.Vents; vent++)
        {
            float at = -x + (frontage * (vent + 1) / (body.Vents + 1));
            writer.Box(new Vector3(at - .4f, 3f, height), new Vector3(at + .4f, 3.8f, height + .9f), "metal");
        }

        if (body.PartyLine)
        {
            writer.Box(new Vector3(-.15f, front + .25f, height), new Vector3(.15f, y - .25f, height + body.ParapetMetres), "wall-end");
        }
    }

    /// <param name="mirror">The wall's bays are laid from its right-hand end.</param>
    /// <param name="from">Where along the wall a stretch of it starts. A stretch lays the whole wall's bays and draws those inside it.</param>
    /// <param name="to">Where the stretch ends, or a negative number for the wall's end.</param>
    private static void Facade(Writer writer, FamilyBody body, Face face, float width, float height, int storeys,
        WallRule rule, bool isStreet, Found found, bool mirror = false, float from = 0f, float to = -1f)
    {
        float end = to < 0f ? width : to;

        // An opening within 0.2 m of a corner the stretch turns is left out.
        float low = from > 0f ? from + .2f : 0f, high = end < width ? end - .2f : width;
        bool Here(float u0, float u1) => u0 > low && u1 < high;
        int bays = Bays(width, body.BayMetres);
        float bay = width / bays;
        BayKind[] ground = rule.Ground.Over(bays);
        BayKind[] above = rule.Upper.Over(bays);
        if (mirror)
        {
            Array.Reverse(ground);
            Array.Reverse(above);
        }

        var openings = new List<Opening>();
        for (int storey = 0; storey < storeys; storey++)
        {
            BayKind[] row = storey == 0 ? ground : above;
            for (int b = 0; b < bays; b++)
            {
                if (storey == 0 && row[b] == BayKind.Hall)
                {
                    int last = b;
                    while (last + 1 < bays && row[last + 1] == BayKind.Hall) last++;
                    float centre = (b + last + 1) * bay / 2f;
                    openings.Add(new Opening(centre - 1.2f, .3f, 2.4f, 2.5f, OpeningKind.Door));
                    if (isStreet && Here(centre - 1.2f, centre + 1.2f)) writer.Slab(face, centre - 1.8f, centre + 1.8f, 2.9f, 3.05f, -1.2f, 0f, "trim");
                    b = last;
                    continue;
                }

                int count = openings.Count;
                Openings(openings, body.Openings, row[b], b * bay, bay, storey * Storey, storey == 0, height);
                if (openings.Count > count && !Here(openings[^1].U, openings[^1].U + openings[^1].W)) continue;
                if (storey == 1 && row[b] == BayKind.Stair) found.Stairs.Add(face.AlongX((b + .5f) * bay));
                if (storey > 0 && row[b] == BayKind.Balcony) Balcony(writer, face, openings[^1], storey * Storey);
                if (storey != 0) continue;
                if (row[b] == BayKind.Entry) found.Entries.Add(face.AlongX(b * bay + .8f + 1.2f));
                if (row[b] == BayKind.Roller) found.Rollers.Add(face.SpanX(openings[^1].U, openings[^1].U + openings[^1].W));
                if (row[b] == BayKind.Door && isStreet && body.Steps)
                {
                    float at = openings[^1].U + (openings[^1].W / 2f);
                    writer.Slab(face, at - .75f, at + .75f, 0f, PlinthHeight, -1f, 0f, "plinth");
                }

                if (row[b] == BayKind.Door && storeys > 1 && above[b] == BayKind.Stair)
                {
                    Opening door = openings[^1];
                    float top = door.V + door.H, side = isStreet ? .4f : .3f;
                    writer.Slab(face, door.U - side, door.U + door.W + side, top + .1f, top + .25f, isStreet ? -1.1f : -.5f, 0f, "trim");
                }
            }
        }

        if (body.Shopfront) Shopfront(writer, face, ground, bay, isStreet);
        openings.RemoveAll(o => !(Here(o.U, o.U + o.W) && o.V > 0f && o.V + o.H < height));
        writer.Facade(face, width, height, openings, from: from, to: end);
    }

    /// <summary>A slab, a rail and two sides before a door, 1.4 m deep and 0.3 m wider than it each side.</summary>
    private static void Balcony(Writer writer, Face face, Opening door, float floor)
    {
        float u0 = door.U - .3f, u1 = door.U + door.W + .3f;
        writer.Slab(face, u0, u1, floor - .05f, floor + .15f, -1.4f, 0f, "trim");
        writer.Slab(face, u0, u1, floor + .15f, floor + 1.1f, -1.4f, -1.35f, "metal");
        writer.Slab(face, u0, u0 + .05f, floor + .15f, floor + 1.1f, -1.35f, 0f, "metal");
        writer.Slab(face, u1 - .05f, u1, floor + .15f, floor + 1.1f, -1.35f, 0f, "metal");
    }

    /// <summary>A fascia over the wall's ground-storey shops, and on the street an awning over each run of them.</summary>
    private static void Shopfront(Writer writer, Face face, BayKind[] ground, float bay, bool isStreet)
    {
        int first = Array.IndexOf(ground, BayKind.Shop), last = Array.LastIndexOf(ground, BayKind.Shop);
        if (first < 0) return;
        writer.Slab(face, first * bay, (last + 1) * bay, 3.75f, 4.3f, -.25f, 0f, "trim");
        if (!isStreet) return;
        for (int b = first; b <= last; b++)
        {
            if (ground[b] != BayKind.Shop) continue;
            int end = b;
            while (end + 1 < ground.Length && ground[end + 1] == BayKind.Shop) end++;
            writer.Slab(face, (b * bay) + .2f, ((end + 1) * bay) - .2f, 3.62f, 3.74f, -1.3f, 0f, "metal");
            b = end;
        }
    }

    private static void Openings(List<Opening> openings, IReadOnlyDictionary<BayKind, OpeningSize> sizes, BayKind kind,
        float start, float bay, float floor, bool ground, float roof)
    {
        float centre = start + bay / 2f;
        switch (kind)
        {
            case BayKind.Window or BayKind.Hall:
                Centred(BayKind.Window, new OpeningSize(1.4f, 1.7f, .95f), OpeningKind.Window);
                break;
            case BayKind.Shop when sizes.ContainsKey(BayKind.Shop):
                Centred(BayKind.Shop, new OpeningSize(bay - 1.6f, 1.9f, 1f), OpeningKind.Shop);
                break;
            case BayKind.Shop:
                openings.Add(new Opening(start + .8f, floor + 1f, bay - 1.6f, 1.9f, OpeningKind.Shop));
                break;
            case BayKind.Entry when ground:
                openings.Add(new Opening(start + .8f, floor + .3f, 2.4f, 2.6f, OpeningKind.Door));
                float shop = bay - 4.4f;
                if (shop >= 1f) openings.Add(new Opening(start + 3.6f, floor + 1f, shop, 1.9f, OpeningKind.Shop));
                break;
            case BayKind.Entry:
                openings.Add(new Opening(start + .8f, floor + 1f, bay - 1.6f, 1.9f, OpeningKind.Shop));
                break;
            case BayKind.Door:
                Centred(BayKind.Door, new OpeningSize(1f, 2.3f, .3f), OpeningKind.Door);
                break;
            case BayKind.Roller when ground && sizes.ContainsKey(BayKind.Roller):
                Centred(BayKind.Roller, new OpeningSize(bay - 1.6f, 4f, .3f), OpeningKind.Roller);
                break;
            case BayKind.Roller when ground:
                openings.Add(new Opening(start + .8f, floor + .3f, bay - 1.6f, 4f, OpeningKind.Roller));
                break;
            case BayKind.Balcony:
                Centred(BayKind.Balcony, new OpeningSize(2.4f, 2.3f, ground ? .3f : .15f), OpeningKind.Door);
                break;
            case BayKind.Stair:
                Centred(BayKind.Stair, ground ? new OpeningSize(4f, 2.5f, .3f) : new OpeningSize(4f, 1.9f, 1f), OpeningKind.Stair);
                break;
        }

        // An opening keeps 0.4 m of wall either side within its bay, and stops 0.3 m under the roof deck.
        void Centred(BayKind sized, OpeningSize own, OpeningKind drawn)
        {
            OpeningSize size = sizes.TryGetValue(sized, out OpeningSize given) ? given with { Sill = given.Sill ?? own.Sill } : own;
            float w = Math.Min(size.Width, bay - .8f);
            float foot = floor + size.Sill!.Value;
            openings.Add(new Opening(centre - w / 2f, foot, w, Math.Min(size.Height, roof - .3f - foot), drawn));
        }
    }

    /// <summary>
    /// A pitched roof whose rafters span the depth, so the ridge runs along the street. It overhangs a
    /// free end and stops at a shared one, where a party-wall upstand covers the joint. The upstand is
    /// half the wall's thickness, so two neighbours make one whole.
    /// </summary>
    /// <param name="centre">How far behind the footprint's centre the roofed block's centre stands.</param>
    private static void Gable(Writer writer, FamilyBody body, float width, float depth, float height, AttachedSides attached,
        float degrees, float centre = 0f)
    {
        const float Eaves = .4f, Thick = .2f, Upstand = .15f;
        float slope = MathF.Tan(degrees * MathF.PI / 180f);
        float x = width / 2f, y = depth / 2f, eave = y + Eaves, c = centre;
        bool left = attached.HasFlag(AttachedSides.Left), right = attached.HasFlag(AttachedSides.Right);
        bool hipLeft = attached.HasFlag(AttachedSides.LeftCrosswise), hipRight = attached.HasFlag(AttachedSides.RightCrosswise);
        float x0 = hipLeft ? -x - Eaves : left ? -x : -x - (Eaves / 2f);
        float x1 = hipRight ? x + Eaves : right ? x : x + (Eaves / 2f);
        float r0 = hipLeft ? x0 + eave : x0, r1 = hipRight ? x1 - eave : x1;
        if (r0 > r1) r0 = r1 = (r0 + r1) / 2f;

        float low = height - (Eaves * slope), top = height + (y * slope);
        Vector3 a = new(x0, c - eave, low), b = new(x1, c - eave, low), e = new(x1, c + eave, low), d = new(x0, c + eave, low);
        Vector3 p = new(r0, c, top), q = new(r1, c, top), up = new(0f, 0f, Thick);
        Sheet([a, b, q, p]);
        Sheet([e, d, p, q]);
        if (hipLeft) Sheet([d, a, p]);
        else
        {
            writer.Polygon("roof", [a, a + up, p + up, p]);
            writer.Polygon("roof", [p, p + up, d + up, d]);
            writer.Polygon("wall", [new(-x, c, top), new(-x, c + y, height), new(-x, c - y, height)]);
        }

        if (hipRight) Sheet([b, e, q]);
        else
        {
            writer.Polygon("roof", [q, q + up, b + up, b]);
            writer.Polygon("roof", [e, e + up, q + up, q]);
            writer.Polygon("wall", [new(x, c - y, height), new(x, c + y, height), new(x, c, top)]);
        }

        writer.Polygon("roof", [a, b, b + up, a + up]);
        writer.Polygon("roof", [e, d, d + up, e + up]);
        if (hipLeft) writer.Polygon("roof", [d, a, a + up, d + up]);
        if (hipRight) writer.Polygon("roof", [b, e, e + up, b + up]);

        float edge = y + Upstand;
        Vector2[] profile =
        [
            new(c - edge, height - .3f), new(c + edge, height - .3f), new(c + edge, Surface(edge) + .25f),
            new(c, Surface(0f) + .25f), new(c - edge, Surface(edge) + .25f),
        ];
        if (left && !hipLeft) writer.Prism(profile, -x, -x + Upstand, "wall");
        if (right && !hipRight) writer.Prism(profile, x - Upstand, x, "wall");
        if (body.Chimney && !(hipLeft && hipRight))
        {
            float stack = hipRight ? -x + 1f : x - 1.6f;
            writer.Box(new Vector3(stack, c + .8f, Surface(1.4f) - .6f), new Vector3(stack + .6f, c + 1.4f, Surface(0f) + .9f), "wall-end");
        }

        float Surface(float distance) => top + Thick - (MathF.Abs(distance) * slope);

        void Sheet(ReadOnlySpan<Vector3> under)
        {
            Span<Vector3> over = stackalloc Vector3[under.Length];
            Span<Vector3> below = stackalloc Vector3[under.Length];
            int n = 0;
            foreach (Vector3 corner in under)
            {
                if (n > 0 && corner == over[n - 1] - up) continue;
                over[n++] = corner + up;
            }

            for (int i = 0; i < n; i++) below[i] = over[n - 1 - i] - up;
            writer.Polygon("roof", over[..n]);
            writer.Polygon("roof", below[..n]);
        }
    }

    private static void Parapet(Writer writer, float width, float depth, float height, float parapet)
    {
        float x = width / 2f, y = depth / 2f, top = height + parapet;
        writer.Box(new Vector3(-x + .25f, -y + .25f, height - .2f), new Vector3(x - .25f, y - .25f, height), "membrane");
        writer.Box(new Vector3(-x, -y, height), new Vector3(x, -y + .25f, top), "wall");
        writer.Box(new Vector3(-x, y - .25f, height), new Vector3(x, y, top), "wall");
        writer.Box(new Vector3(-x, -y + .25f, height), new Vector3(-x + .25f, y - .25f, top), "wall");
        writer.Box(new Vector3(x - .25f, -y + .25f, height), new Vector3(x, y - .25f, top), "wall");
        writer.Box(new Vector3(-x - .05f, -y - .05f, top), new Vector3(x + .05f, -y + .3f, top + .08f), "trim");
        writer.Box(new Vector3(-x - .05f, y - .3f, top), new Vector3(x + .05f, y + .05f, top + .08f), "trim");
        writer.Box(new Vector3(-x - .05f, -y + .3f, top), new Vector3(-x + .3f, y - .3f, top + .08f), "trim");
        writer.Box(new Vector3(x - .3f, -y + .3f, top), new Vector3(x + .05f, y - .3f, top + .08f), "trim");
    }

    private enum OpeningKind : byte
    {
        Window,
        Shop,
        Door,
        Roller,
        Stair,
    }

    private readonly record struct Opening(float U, float V, float W, float H, OpeningKind Kind);

    /// <summary>
    /// A wall plane. U runs along the wall to the right of someone outside facing it, V runs up, and
    /// depth runs inward.
    /// </summary>
    private readonly record struct Face(Vector3 Origin, Vector3 Along, Vector3 Outward)
    {
        public Vector3 Point(float u, float v, float depth = 0f) =>
            Origin + (Along * u) - (Outward * depth) + new Vector3(0, 0, v);

        public float AlongX(float u) => Point(u, 0).X;

        public (float Low, float High) SpanX(float u0, float u1)
        {
            float a = AlongX(u0), b = AlongX(u1);
            return (Math.Min(a, b), Math.Max(a, b));
        }
    }

    private sealed class Writer(FamilyBodyMesh mesh, FamilyBody body)
    {
        private static readonly Vector4 Unpainted = new(1f, 1f, 1f, 0f);
        private readonly Dictionary<string, Vector4> _paints = new(StringComparer.Ordinal);

        /// <summary>Dressed names that stand in for bare part names, so shared helpers draw in a body's own look.</summary>
        public Dictionary<string, string>? Look { get; init; }

        public void Facade(Face face, float width, float height, List<Opening> openings,
            string wall = "wall", string trim = "trim", string door = "door", string frame = "frame", float from = 0f, float to = -1f)
        {
            var us = new SortedSet<float> { from, to < 0f ? width : to };
            var vs = new SortedSet<float> { 0f, height };
            foreach (Opening o in openings)
            {
                us.Add(o.U);
                us.Add(o.U + o.W);
                vs.Add(o.V);
                vs.Add(o.V + o.H);
            }

            float[] u = [.. us];
            float[] v = [.. vs];
            for (int i = 0; i + 1 < u.Length; i++)
            {
                for (int j = 0; j + 1 < v.Length; j++)
                {
                    float mu = (u[i] + u[i + 1]) / 2f, mv = (v[j] + v[j + 1]) / 2f;
                    if (openings.Exists(o => o.U < mu && mu < o.U + o.W && o.V < mv && mv < o.V + o.H)) continue;
                    Quad(wall, face.Point(u[i], v[j]), face.Point(u[i + 1], v[j]), face.Point(u[i + 1], v[j + 1]), face.Point(u[i], v[j + 1]));
                }
            }

            foreach (Opening o in openings)
            {
                Recess(face, o, trim, door, frame);
            }
        }

        /// <summary>Records a door whose sill is near the ground in a wall facing the street.</summary>
        public void StreetDoor(Face face, float u0, float u1, float sill, float depth = 0f)
        {
            if (face.Outward.Y > -.99f || sill > StreetDoorSill) return;
            Vector3 middle = face.Point((u0 + u1) / 2f, 0f, depth);
            mesh.AddDoor(new FamilyDoor(middle.X, -middle.Y, MathF.Abs(u1 - u0), sill));
        }

        private void Recess(Face face, Opening o, string trim, string door, string frame)
        {
            if (o.Kind == OpeningKind.Door) StreetDoor(face, o.U, o.U + o.W, o.V);
            bool solid = o.Kind is OpeningKind.Door or OpeningKind.Roller;
            float depth = Reveal + (solid ? .05f : 0f);
            (float, float)[] corners = [(o.U, o.V), (o.U + o.W, o.V), (o.U + o.W, o.V + o.H), (o.U, o.V + o.H)];
            for (int i = 0; i < 4; i++)
            {
                (float p, float q) = corners[i];
                (float r, float s) = corners[(i + 1) % 4];
                Quad(trim, face.Point(p, q), face.Point(r, s), face.Point(r, s, depth), face.Point(p, q, depth));
            }

            Quad(solid ? door : "glass", face.Point(o.U, o.V, depth), face.Point(o.U + o.W, o.V, depth),
                face.Point(o.U + o.W, o.V + o.H, depth), face.Point(o.U, o.V + o.H, depth));

            if (o.Kind == OpeningKind.Window)
            {
                Slab(face, o.U - .06f, o.U + o.W + .06f, o.V - .07f, o.V, -.06f, .02f, trim);
            }

            if (o.Kind is OpeningKind.Shop or OpeningKind.Stair or OpeningKind.Window && o.W > 1.6f)
            {
                int count = (int)MathF.Round(o.W / 1.5f) - 1;
                for (int i = 1; i <= count; i++)
                {
                    float at = o.U + (o.W * i / (count + 1));
                    Slab(face, at - .035f, at + .035f, o.V, o.V + o.H, depth - .08f, depth, frame);
                }
            }

            if (o.Kind == OpeningKind.Roller)
            {
                for (int i = 1; i < (int)(o.H / .5f); i++)
                {
                    Slab(face, o.U, o.U + o.W, o.V + (i * .5f) - .015f, o.V + (i * .5f) + .015f, depth - .03f, depth, "metal");
                }
            }
        }

        public void Slab(Face face, float u0, float u1, float v0, float v1, float d0, float d1, string part)
        {
            Span<Vector3> corners =
            [
                face.Point(u0, v0, d0), face.Point(u1, v0, d0), face.Point(u1, v0, d1), face.Point(u0, v0, d1),
                face.Point(u0, v1, d0), face.Point(u1, v1, d0), face.Point(u1, v1, d1), face.Point(u0, v1, d1),
            ];
            Solid(corners, part);
        }

        public void Box(Vector3 low, Vector3 high, string part)
        {
            Span<Vector3> corners =
            [
                new(low.X, low.Y, low.Z), new(high.X, low.Y, low.Z), new(high.X, high.Y, low.Z), new(low.X, high.Y, low.Z),
                new(low.X, low.Y, high.Z), new(high.X, low.Y, high.Z), new(high.X, high.Y, high.Z), new(low.X, high.Y, high.Z),
            ];
            Solid(corners, part);
        }

        /// <summary>A box from <paramref name="a"/> to <paramref name="b"/> whose cross-section spans ±<paramref name="u"/> and ±<paramref name="v"/>.</summary>
        public void Beam(Vector3 a, Vector3 b, Vector3 u, Vector3 v, string part)
        {
            if (Vector3.Dot(Vector3.Cross(u, v), b - a) < 0f) v = -v;
            Span<Vector3> corners =
            [
                a - u - v, a + u - v, a + u + v, a - u + v,
                b - u - v, b + u - v, b + u + v, b - u + v,
            ];
            Solid(corners, part);
        }

        /// <summary>Eight corners in the order the script's <c>BOX_FACES</c> reads them.</summary>
        private void Solid(ReadOnlySpan<Vector3> corners, string part)
        {
            foreach (int[] f in BoxFaces)
            {
                Quad(part, corners[f[0]], corners[f[1]], corners[f[2]], corners[f[3]]);
            }
        }

        /// <summary>
        /// A solid from <paramref name="x0"/> to <paramref name="x1"/> whose cross-section is a convex
        /// (y, z) profile, anticlockwise seen from +X, as the script's <c>prism</c> builds it.
        /// </summary>
        public void Prism(ReadOnlySpan<Vector2> profile, float x0, float x1, string part)
        {
            int n = profile.Length;
            Span<Vector3> near = stackalloc Vector3[n];
            Span<Vector3> far = stackalloc Vector3[n];
            for (int i = 0; i < n; i++)
            {
                near[i] = new Vector3(x0, profile[i].X, profile[i].Y);
                far[i] = new Vector3(x1, profile[i].X, profile[i].Y);
            }

            Span<Vector3> cap = stackalloc Vector3[n];
            for (int i = 0; i < n; i++) cap[i] = near[n - 1 - i];
            Polygon(part, cap);
            Polygon(part, far);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Quad(part, near[i], near[j], far[j], far[i]);
            }
        }

        public void GridPlane(Face face, float u0, float u1, float z0, float z1, float depth,
            float gridU0, float gridU1, int cell)
        {
            ReadOnlySpan<Vector3> points =
            [
                face.Point(u0, z0, depth), face.Point(u1, z0, depth),
                face.Point(u1, z1, depth), face.Point(u0, z1, depth),
            ];
            ReadOnlySpan<Vector2> uvs =
            [
                new(gridU0, z0 / Storey), new(gridU1, z0 / Storey),
                new(gridU1, z1 / Storey), new(gridU0, z1 / Storey),
            ];
            Polygon("far-facade", points, uvs, cell);
        }

        public void Quad(string part, Vector3 a, Vector3 b, Vector3 c, Vector3 d) => Polygon(part, [a, b, c, d]);

        private void Polygon(string part, ReadOnlySpan<Vector3> points, ReadOnlySpan<Vector2> gridUvs, int cell)
        {
            Vector3 cross = Vector3.Cross(points[1] - points[0], points[^1] - points[0]);
            if (cross.LengthSquared() < 1e-10f) return;
            Vector3 n = Vector3.Normalize(cross);
            Span<Vector3> corners = stackalloc Vector3[points.Length];
            Span<Vector2> uvs = stackalloc Vector2[points.Length];
            Span<Vector2> uv2s = stackalloc Vector2[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                int source = points.Length - 1 - i;
                corners[i] = Godot(points[source]);
                uvs[i] = gridUvs[source];
                uv2s[i] = new Vector2(cell, 0f);
            }

            mesh.Part(part).Polygon(corners, uvs, uv2s, Godot(n));
        }

        /// <summary>A convex polygon in the script's frame, anticlockwise seen from outside.</summary>
        public void Polygon(string part, ReadOnlySpan<Vector3> points)
        {
            if (Look is not null && Look.TryGetValue(part, out string? dressed)) part = dressed;
            Vector3 cross = Vector3.Cross(points[1] - points[0], points[^1] - points[0]);
            if (cross.LengthSquared() < 1e-10f) return;
            Vector3 n = Vector3.Normalize(cross);

            (string surface, string tiled, Vector4 paint) = Dressing(part);
            (float tileAlong, float tileUp) = body.TileMetres.TryGetValue(tiled, out (float, float) tile) ? tile : (1f, 1f);
            Vector3 along = MathF.Abs(n.Z) < .95f ? Vector3.Normalize(new Vector3(-n.Y, n.X, 0)) : Vector3.UnitX;
            Vector3 up = Vector3.Cross(n, along);

            Span<Vector3> corners = stackalloc Vector3[points.Length];
            Span<Vector2> uvs = stackalloc Vector2[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 p = points[points.Length - 1 - i];
                corners[i] = Godot(p);
                uvs[i] = new Vector2(Vector3.Dot(p, along) / tileAlong, 1f - (Vector3.Dot(p, up) / tileUp));
            }

            mesh.Part(surface).Polygon(corners, uvs, Godot(n), paint);
        }

        /// <summary>
        /// The surface a dressed part name draws into, the name its tile size is filed under, and its
        /// paint as sRGB with 1 in alpha, or white with 0 in alpha where it is unpainted.
        /// </summary>
        private (string Surface, string Tiled, Vector4 Paint) Dressing(string part)
        {
            int hash = part.IndexOf('#', StringComparison.Ordinal);
            string surface = hash < 0 ? part : part[..hash];
            int at = surface.IndexOf('@', StringComparison.Ordinal);
            string tiled = at < 0 ? surface : surface[(at + 1)..];
            if (hash < 0) return (surface, tiled, Unpainted);
            if (!_paints.TryGetValue(part, out Vector4 paint))
            {
                uint rgb = Convert.ToUInt32(part[(hash + 1)..], 16);
                paint = new Vector4(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, 1f);
                _paints[part] = paint;
            }

            return (surface, tiled, paint);
        }

        private static Vector3 Godot(Vector3 v) => new(v.X, v.Z, -v.Y);
    }
}
