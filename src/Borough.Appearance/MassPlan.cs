using System.Numerics;

namespace Borough.Appearance;

/// <summary>The footprint and massing topology of a composed building.</summary>
public enum PlanForm : byte
{
    /// <summary>Single rectangular volume filling the footprint.</summary>
    Block,

    /// <summary>U-shaped street recess framed by two flanking wings reaching the street line.</summary>
    Forecourt,

    /// <summary>Front wall set slightly back behind rhythmic projecting full-height bays.</summary>
    BayProjection,

    /// <summary>Full base volume topped by a recessed upper storey and perimeter roof terrace.</summary>
    SetbackTop,

    /// <summary>Asymmetrical L-shaped footprint with a taller street wing and lower rear/side wing.</summary>
    LShape,

    /// <summary>Stepped contemporary massing cascading down one storey across the frontage.</summary>
    SteppedTerrace,

    /// <summary>Hollow courtyard perimeter ring when the Lot is hollow, or full articulated block otherwise.</summary>
    PerimeterRing,

    /// <summary>Active street podium topped by a slender offset tower shaft.</summary>
    PodiumTower,

    /// <summary>Ground-floor inset entry loggia beneath a spanning upper volume.</summary>
    RecessedPorch,

    /// <summary>Main street block with a lower rear extension wing on one side.</summary>
    RearOutshot,

    /// <summary>Main taller house volume paired with a lower stepped-back side wing.</summary>
    SideWing,

    /// <summary>Wide Lot subdivided into individual row-house modules with alternating front setbacks.</summary>
    StaggeredRow,

    /// <summary>Double-pile street front paired with lower rear outrigger wings on deep Lots.</summary>
    DeepOutrigger,
}

/// <summary>The roof grammar applied to a roofable massing deck.</summary>
public enum ComposedRoof : byte
{
    /// <summary>Flat membrane deck behind a coped parapet and optional cornice.</summary>
    FlatParapet,

    /// <summary>Pitched gable whose ridge runs parallel to the street, stopping cleanly at party walls.</summary>
    SideGable,

    /// <summary>Pitched gable whose ridge runs perpendicular to the street (supports paired terrace halves).</summary>
    FrontGable,

    /// <summary>Four-slope hipped roof stopping cleanly at party walls.</summary>
    Hipped,

    /// <summary>Steep mansard enclosing the top storey with rhythmic protruding dormers.</summary>
    Mansard,

    /// <summary>Contemporary single-slope shed roof rising toward the street with a glazed clerestory.</summary>
    MonoPitch,

    /// <summary>Contemporary inward-sloping butterfly V-roof with a central gutter and glazed clerestories.</summary>
    Butterfly,

    /// <summary>Multi-bay industrial or contemporary north-light sawtooth roof with vertical glazing.</summary>
    Sawtooth,

    /// <summary>Recessed rooftop penthouse pavilion ringed by a glazed roof terrace balustrade.</summary>
    SetbackAttic,

    /// <summary>Jerkinhead gable whose upper peak is clipped into a sloped mini-hip on free ends.</summary>
    HalfHip,

    /// <summary>Dual-pitch gambrel (Dutch colonial) roof with steep lower and shallow upper slopes.</summary>
    Gambrel,

    /// <summary>Asymmetric saltbox roof with ridge shifted toward the street and a sweeping rear slope.</summary>
    Saltbox,
}

/// <summary>The architectural facade grammar applied to exposed wall stretches.</summary>
public enum FacadeStyle : byte
{
    /// <summary>Classic punched window/door bays with recessed reveals, sills and lintels.</summary>
    PunchedBay,

    /// <summary>Mid-century / contemporary continuous horizontal ribbon glazing with mullions and spandrel bands.</summary>
    RibbonBand,

    /// <summary>Contemporary structural pier-and-beam grid frame with deep floor-to-ceiling loggia bays.</summary>
    GridFrame,

    /// <summary>Glazed ground-floor shopfront + transom fascia beneath structured upper storeys.</summary>
    ShopfrontBase,

    /// <summary>Warm vertical timber/fin batten rhythm over deep recessed residential openings.</summary>
    TimberBatten,

    /// <summary>Rhythmic brick pilasters, horizontal string courses and recessed vertical shadow breaks.</summary>
    ArticulatedBrick,
}

/// <summary>The corner articulation applied at exposed street/side-street corners.</summary>
public enum CornerForm : byte
{
    /// <summary>Crisp architectural corner piers / quoins.</summary>
    Square,

    /// <summary>45-degree chamfered corner facade accent and bay highlight.</summary>
    Splay,

    /// <summary>Streamlined curved drum corner with horizontal wrap bands.</summary>
    Rounded,

    /// <summary>Contemporary wrap-around cantilevered corner balconies with glass guardrails.</summary>
    CantileverBalcony,

    /// <summary>Octagonal projecting corner turret rising above the eaves under a conical cap.</summary>
    Turret,
}

/// <summary>Fenestration and entry placement rhythm along a composed residential facade.</summary>
public enum FacadeRhythm : byte
{
    Symmetric,
    AsymmetricLeft,
    AsymmetricRight,
    WideGlazing,
}

/// <summary>Whether a multi-storey composed body splits ground vs. upper wall cladding.</summary>
public enum CladdingSplit : byte
{
    None,
    Optional,
    Always,
}

/// <summary>
/// Declarative recipe for a two-stage composed building (<c>MassPlan</c> → <c>RoofGrammar</c> +
/// <c>FacadeGrammar</c> + <c>CornerGrammar</c> + <c>SocketEmitter</c>).
/// Supports optional combinatorial pools and ranges resolved deterministically into a bounded
/// <see cref="VariantPool"/> so streets vary structurally while sharing compact MultiMesh pools.
/// </summary>
public sealed record ComposedBody(
    PlanForm Plan,
    ComposedRoof Roof,
    FacadeStyle Facade,
    CornerForm Corner = CornerForm.Square,
    float PitchDegrees = 28f,
    float ArticulationMetres = 24f,
    bool GroundShops = false,
    bool Balconies = true,
    bool Clerestory = false,
    IReadOnlyList<PlanForm>? Plans = null,
    IReadOnlyList<ComposedRoof>? Roofs = null,
    IReadOnlyList<FacadeStyle>? Facades = null,
    IReadOnlyList<CornerForm>? Corners = null,
    FacadeRhythm Rhythm = FacadeRhythm.Symmetric,
    IReadOnlyList<FacadeRhythm>? Rhythms = null,
    int PitchMinDegrees = 0,
    int PitchMaxDegrees = 0,
    CladdingSplit CladdingSplit = CladdingSplit.None,
    bool HasCladdingSplit = false,
    int VariantPool = 8,
    int VariantSeed = 0,
    bool Industrial = false)
{
    /// <summary>Whether this recipe declares any multi-choice pool, pitch range or optional cladding split.</summary>
    public bool HasVariation =>
        Plans is { Count: > 1 }
        || Roofs is { Count: > 1 }
        || Facades is { Count: > 1 }
        || Corners is { Count: > 1 }
        || Rhythms is { Count: > 1 }
        || (PitchMinDegrees > 0 && PitchMaxDegrees > PitchMinDegrees)
        || CladdingSplit == CladdingSplit.Optional;

    /// <summary>Bounded number of distinct structural mesh variants (1 when the recipe is fixed).</summary>
    public int EffectiveVariantPool => HasVariation ? Math.Clamp(VariantPool, 1, 64) : 1;

    /// <summary>
    /// Deterministically resolves this recipe's combinatorial pools for <paramref name="variantIndex"/>
    /// inside <c>[0, EffectiveVariantPool)</c>. Pure in <paramref name="variantIndex"/> so equal
    /// <c>BodyKey.VariantIndex</c> values always yield byte-identical geometry.
    /// </summary>
    public ComposedBody Resolve(int variantIndex)
    {
        int pool = EffectiveVariantPool;
        int idx = pool <= 1 ? 0 : ((variantIndex % pool) + pool) % pool;
        if (!HasVariation)
        {
            PlanForm p0 = Plans is { Count: 1 } ? Plans[0] : Plan;
            ComposedRoof r0 = Roofs is { Count: 1 } ? Roofs[0] : Roof;
            FacadeStyle f0 = Facades is { Count: 1 } ? Facades[0] : Facade;
            CornerForm c0 = Corners is { Count: 1 } ? Corners[0] : Corner;
            FacadeRhythm rh0 = Rhythms is { Count: 1 } ? Rhythms[0] : Rhythm;
            float pitch0 = PitchMinDegrees > 0 ? BodyGeometryKey.QuantizePitch(PitchMinDegrees) : PitchDegrees;
            bool split0 = CladdingSplit == CladdingSplit.Always || HasCladdingSplit;
            return this with
            {
                Plan = p0,
                Roof = r0,
                Facade = f0,
                Corner = c0,
                Rhythm = rh0,
                PitchDegrees = pitch0,
                HasCladdingSplit = split0,
                VariantSeed = 0,
            };
        }

        PlanForm plan = Pick(Plan, Plans, idx, 0x9E3779B97F4A7C15UL);
        ComposedRoof roof = Pick(Roof, Roofs, idx, 0xBF58476D1CE4E5B9UL);
        FacadeStyle facade = Pick(Facade, Facades, idx, 0x94D049BB133111EBUL);
        CornerForm corner = Pick(Corner, Corners, idx, 0xD6E8FEB86659FD93UL);
        FacadeRhythm rhythm = Pick(Rhythm, Rhythms, idx, 0xA0761D6478BD642FUL);

        float pitch = PitchDegrees;
        if (PitchMinDegrees > 0 && PitchMaxDegrees >= PitchMinDegrees)
        {
            int step = BodyGeometryKey.PitchStepDegrees;
            int qMin = BodyGeometryKey.QuantizePitch(PitchMinDegrees, step);
            int qMax = Math.Max(qMin, BodyGeometryKey.QuantizePitch(PitchMaxDegrees, step));
            int buckets = ((qMax - qMin) / step) + 1;
            int chosen = (int)(Mix((ulong)idx ^ 0xE7037ED1A0B428DBUL) % (ulong)buckets);
            pitch = qMin + (chosen * step);
        }

        bool split = CladdingSplit switch
        {
            CladdingSplit.Always => true,
            CladdingSplit.Optional => (Mix((ulong)idx ^ 0x8EBC6AF09C88C6E3UL) & 1UL) == 1UL,
            _ => false,
        };

        return this with
        {
            Plan = plan,
            Roof = roof,
            Facade = facade,
            Corner = corner,
            Rhythm = rhythm,
            PitchDegrees = pitch,
            HasCladdingSplit = split,
            VariantSeed = idx,
        };
    }

    private static T Pick<T>(T fallback, IReadOnlyList<T>? items, int idx, ulong salt)
    {
        if (items is not { Count: > 0 }) return fallback;
        int n = items.Count;
        if (n == 1) return items[0];
        if (n > 64) return items[(int)(Mix(((ulong)idx * 0x9E3779B97F4A7C15UL) ^ salt) % (ulong)n)];

        int block = idx / n;
        int pos = idx % n;
        Span<int> order = stackalloc int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        ulong state = Mix(((ulong)block * 0x9E3779B97F4A7C15UL) ^ salt ^ (ulong)n);
        for (int i = n - 1; i > 0; i--)
        {
            state = Mix(state);
            int j = (int)(state % (ulong)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }

        return items[order[pos]];
    }

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>Semantic role of a massing volume within a <see cref="MassPlan"/>.</summary>
public enum MassRole : byte
{
    Main,
    Podium,
    Wing,
    Attic,
    BayProjection,
    TowerShaft,
    Pavilion,
}

/// <summary>Semantic orientation/exposure of a wall stretch derived from a <see cref="MassPlan"/>.</summary>
public enum FaceRole : byte
{
    Street,
    SideStreet,
    Back,
    Yard,
    End,
    Party,
    Return,
}

/// <summary>Axis-aligned rectangle in Blender Z-up plan space (X right along street, -Y toward street).</summary>
public readonly record struct MassRect(float X0, float Y0, float X1, float Y1)
{
    public float Width => X1 - X0;

    public float Depth => Y1 - Y0;

    public float CenterX => .5f * (X0 + X1);

    public float CenterY => .5f * (Y0 + Y1);
}

/// <summary>A single architectural volume inside a <see cref="MassPlan"/>.</summary>
public readonly record struct MassVolume(
    MassRect Footprint,
    float BaseZ,
    float TopZ,
    int BaseStorey,
    int Storeys,
    MassRole Role,
    AttachedSides Attached,
    bool ReceivesRoof = true,
    bool IsStreetFacing = true);

/// <summary>An exposed exterior wall stretch emitted by Stage 1 (<see cref="MassPlan"/>) for Stage 2 (<c>FacadeGrammar</c>).</summary>
public readonly record struct MassFace(
    Vector3 Origin,
    Vector3 Along,
    Vector3 Outward,
    float From,
    float To,
    float BaseZ,
    float TopZ,
    int BaseStorey,
    int Storeys,
    FaceRole Role,
    bool Mirrored)
{
    public float Length => To - From;
}

/// <summary>A roofable top deck emitted by Stage 1 (<see cref="MassPlan"/>) for Stage 2 (<c>RoofGrammar</c>).</summary>
public readonly record struct MassRoofDeck(
    MassRect Footprint,
    float EavesZ,
    AttachedSides Attached,
    ComposedRoof Roof,
    float PitchDegrees,
    bool Clerestory,
    bool AllowSockets,
    int PairHalf = 0);

/// <summary>An exposed street/side-street corner emitted by Stage 1 (<see cref="MassPlan"/>) for Stage 2 (<c>CornerGrammar</c>).</summary>
public readonly record struct MassCorner(
    float X,
    float Y,
    float BaseZ,
    float TopZ,
    int Storeys,
    CornerForm Form,
    bool RightSide);

/// <summary>
/// Stage-1 architectural intermediate representation: a resolved graph of volumes, exposed wall
/// stretches, roof decks and corners compiled from a footprint and recipe before any mesh polygons
/// are emitted.
/// </summary>
public sealed record MassPlan(
    MassRect Bounds,
    IReadOnlyList<MassVolume> Volumes,
    IReadOnlyList<MassFace> Faces,
    IReadOnlyList<MassRoofDeck> Roofs,
    IReadOnlyList<MassCorner> Corners)
{
    private const float Storey = ShellBuilder.StoreyMetres;
    private const float Eps = 1e-3f;

    /// <summary>Computes the ground-floor inset porch span <c>[px0, px1]</c> and <paramref name="recess"/> depth for <see cref="PlanForm.RecessedPorch"/>.</summary>
    internal static bool TryRecessedPorch(ComposedBody spec, float frontage, float depth, bool mirror,
        out float px0, out float px1, out float recess, out bool isCenter)
    {
        if (spec.Plan != PlanForm.RecessedPorch || frontage < 6f || depth < 7f)
        {
            px0 = px1 = recess = 0f;
            isCenter = false;
            return false;
        }

        float x = frontage * .5f;
        recess = Math.Clamp(depth * .16f, 1.25f, 1.95f);
        float porchW = Math.Clamp(frontage * .44f, 2.5f, MathF.Min(4.2f, frontage - 2.6f));
        isCenter = spec.Rhythm == FacadeRhythm.Symmetric && frontage >= 8.5f;
        if (isCenter)
        {
            px0 = -porchW * .5f;
            px1 = porchW * .5f;
        }
        else
        {
            bool porchRight = spec.Rhythm == FacadeRhythm.AsymmetricRight
                || (spec.Rhythm != FacadeRhythm.AsymmetricLeft && mirror);
            px0 = porchRight ? x - porchW : -x;
            px1 = porchRight ? x : -x + porchW;
        }

        return true;
    }

    /// <summary>Compiles a <see cref="ComposedBody"/> recipe into a <see cref="MassPlan"/>.</summary>
    public static MassPlan Compile(ComposedBody spec, float frontage, float depth, int storeys,
        AttachedSides attached = AttachedSides.None, bool corner = false, bool ring = false, TerracePlace place = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        int totalStoreys = Math.Max(1, storeys);
        float x = frontage / 2f;
        float y = depth / 2f;
        var bounds = new MassRect(-x, -y, x, y);
        float pitch = place.PitchDegrees > 0 ? place.PitchDegrees : (spec.PitchDegrees > 0f ? spec.PitchDegrees : 28f);
        bool mirror = place.Index % 2 == 1;

        // Mansard and SetbackAttic occupy the top storey inside the roof grammar when storeys >= 2.
        bool roofHoldsTopStorey = totalStoreys >= 2 && spec.Roof is ComposedRoof.Mansard or ComposedRoof.SetbackAttic;
        int wallStoreys = roofHoldsTopStorey ? totalStoreys - 1 : totalStoreys;
        float wallTop = wallStoreys * Storey;

        var volumes = new List<MassVolume>(6);
        var roofs = new List<MassRoofDeck>(6);
        var corners = new List<MassCorner>(2);

        PlanForm effectivePlan = ring && frontage >= 36f && depth >= 36f && spec.Plan != PlanForm.PodiumTower
            ? PlanForm.PerimeterRing
            : spec.Plan;

        switch (effectivePlan)
        {
            case PlanForm.Forecourt when frontage >= 12f && depth >= 10f:
                {
                    float wingW = Math.Clamp(frontage * .26f, 3.2f, MathF.Min(9f, frontage * .33f));
                    float recess = Math.Clamp(depth * .20f, 2.2f, 3.6f);
                    // Main back body spanning full width behind the forecourt.
                    var mainRect = new MassRect(-x, -y + recess, x, y);
                    // Two flanking street wings reaching the street line.
                    var leftWing = new MassRect(-x, -y, -x + wingW, -y + recess);
                    var rightWing = new MassRect(x - wingW, -y, x, -y + recess);
                    volumes.Add(new MassVolume(mainRect, 0f, wallTop, 0, wallStoreys, MassRole.Main, attached, ReceivesRoof: true));
                    volumes.Add(new MassVolume(leftWing, 0f, wallTop, 0, wallStoreys, MassRole.Wing,
                        attached & (AttachedSides.Left | AttachedSides.LeftCrosswise), ReceivesRoof: true));
                    volumes.Add(new MassVolume(rightWing, 0f, wallTop, 0, wallStoreys, MassRole.Wing,
                        attached & (AttachedSides.Right | AttachedSides.RightCrosswise), ReceivesRoof: true));
                    // Main body carries the recipe's roof; flanking wings take flat parapets or matched roofs cleanly.
                    ComposedRoof wingRoof = spec.Roof is ComposedRoof.FlatParapet or ComposedRoof.Mansard or ComposedRoof.SetbackAttic
                        ? ComposedRoof.FlatParapet : spec.Roof;
                    roofs.Add(new MassRoofDeck(mainRect, wallTop, attached, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    roofs.Add(new MassRoofDeck(leftWing, wallTop, attached & (AttachedSides.Left | AttachedSides.LeftCrosswise),
                        wingRoof, pitch, Clerestory: false, AllowSockets: false));
                    roofs.Add(new MassRoofDeck(rightWing, wallTop, attached & (AttachedSides.Right | AttachedSides.RightCrosswise),
                        wingRoof, pitch, Clerestory: false, AllowSockets: false));
                    break;
                }

            case PlanForm.BayProjection when frontage >= 7f && depth >= 7f:
                {
                    float setback = .85f;
                    var core = new MassRect(-x, -y + setback, x, y);
                    volumes.Add(new MassVolume(core, 0f, wallTop, 0, wallStoreys, MassRole.Main, attached, ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(core, wallTop, attached, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));

                    int bayCount = frontage >= 18f ? 3 : frontage >= 11f ? 2 : 1;
                    float bayW = Math.Clamp(frontage / (bayCount * 2.2f), 2.4f, 4.2f);
                    int bayStoreys = Math.Max(1, Math.Min(wallStoreys, totalStoreys));
                    float bayTop = bayStoreys * Storey;
                    for (int b = 0; b < bayCount; b++)
                    {
                        float frac = (b + .5f) / bayCount;
                        float cx = -x + (frac * frontage);
                        float bx0 = MathF.Max(-x + .35f, cx - (bayW / 2f));
                        float bx1 = MathF.Min(x - .35f, cx + (bayW / 2f));
                        if (bx1 - bx0 < 1.8f) continue;
                        var bayRect = new MassRect(bx0, -y, bx1, -y + setback);
                        volumes.Add(new MassVolume(bayRect, 0f, bayTop, 0, bayStoreys, MassRole.BayProjection, AttachedSides.None, ReceivesRoof: true));
                        roofs.Add(new MassRoofDeck(bayRect, bayTop, AttachedSides.None, ComposedRoof.FlatParapet, 0f, false, AllowSockets: false));
                    }

                    break;
                }

            case PlanForm.SetbackTop when totalStoreys >= 3 && depth >= 9f:
                {
                    int baseStoreys = Math.Max(2, totalStoreys - 1);
                    float baseTop = baseStoreys * Storey;
                    float sb = Math.Clamp(depth * .18f, 1.8f, 2.8f);
                    float sideSb = attached == AttachedSides.None && frontage >= 14f ? 1.4f : 0f;
                    var lower = bounds;
                    var upper = new MassRect(-x + sideSb, -y + sb, x - sideSb, y - (sideSb * .5f));
                    volumes.Add(new MassVolume(lower, 0f, baseTop, 0, baseStoreys, MassRole.Main, attached, ReceivesRoof: true));
                    volumes.Add(new MassVolume(upper, baseTop, totalStoreys * Storey, baseStoreys, 1, MassRole.Attic,
                        sideSb > 0f ? AttachedSides.None : attached, ReceivesRoof: true));
                    // Lower front terrace deck gets parapet + roof sockets; upper volume gets the recipe roof.
                    roofs.Add(new MassRoofDeck(new MassRect(-x, -y, x, -y + sb), baseTop, attached, ComposedRoof.FlatParapet, 0f, false, AllowSockets: true));
                    ComposedRoof topRoof = spec.Roof == ComposedRoof.SetbackAttic ? ComposedRoof.FlatParapet : spec.Roof;
                    roofs.Add(new MassRoofDeck(upper, totalStoreys * Storey, sideSb > 0f ? AttachedSides.None : attached,
                        topRoof, pitch, spec.Clerestory, AllowSockets: true));
                    break;
                }

            case PlanForm.LShape when frontage >= 10f && depth >= 10f:
                {
                    float splitX = mirror ? x - (frontage * .44f) : -x + (frontage * .44f);
                    float streetDepth = MathF.Max(6f, depth * .54f);
                    int lowStoreys = Math.Max(1, wallStoreys - 1);
                    var streetBar = new MassRect(-x, -y, x, -y + streetDepth);
                    var rearWing = mirror
                        ? new MassRect(splitX, -y + streetDepth, x, y)
                        : new MassRect(-x, -y + streetDepth, splitX, y);
                    volumes.Add(new MassVolume(streetBar, 0f, wallTop, 0, wallStoreys, MassRole.Main, attached, ReceivesRoof: true));
                    volumes.Add(new MassVolume(rearWing, 0f, lowStoreys * Storey, 0, lowStoreys, MassRole.Wing,
                        mirror ? (attached & (AttachedSides.Right | AttachedSides.RightCrosswise))
                            : (attached & (AttachedSides.Left | AttachedSides.LeftCrosswise)), ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(streetBar, wallTop, attached, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    ComposedRoof rearRoof = spec.Roof is ComposedRoof.Sawtooth or ComposedRoof.Butterfly ? ComposedRoof.FlatParapet : spec.Roof;
                    roofs.Add(new MassRoofDeck(rearWing, lowStoreys * Storey,
                        mirror ? (attached & (AttachedSides.Right | AttachedSides.RightCrosswise))
                            : (attached & (AttachedSides.Left | AttachedSides.LeftCrosswise)),
                        rearRoof, pitch, false, AllowSockets: true));
                    break;
                }

            case PlanForm.SteppedTerrace when totalStoreys >= 3 && frontage >= 12f:
                {
                    // Two stepped volumes along the frontage: taller anchor on one side, lower terrace on the other.
                    float splitX = mirror ? -x + (frontage * .42f) : x - (frontage * .42f);
                    int tallStoreys = wallStoreys;
                    int stepStoreys = Math.Max(1, wallStoreys - 1);
                    var tallRect = mirror ? new MassRect(splitX, -y, x, y) : new MassRect(-x, -y, splitX, y);
                    var stepRect = mirror ? new MassRect(-x, -y, splitX, y) : new MassRect(splitX, -y, x, y);
                    AttachedSides tallAtt = mirror
                        ? (attached & (AttachedSides.Right | AttachedSides.RightCrosswise))
                        : (attached & (AttachedSides.Left | AttachedSides.LeftCrosswise));
                    AttachedSides stepAtt = mirror
                        ? (attached & (AttachedSides.Left | AttachedSides.LeftCrosswise))
                        : (attached & (AttachedSides.Right | AttachedSides.RightCrosswise));
                    volumes.Add(new MassVolume(tallRect, 0f, tallStoreys * Storey, 0, tallStoreys, MassRole.Main, tallAtt, ReceivesRoof: true));
                    volumes.Add(new MassVolume(stepRect, 0f, stepStoreys * Storey, 0, stepStoreys, MassRole.Wing, stepAtt, ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(tallRect, tallStoreys * Storey, tallAtt, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    ComposedRoof stepRoof = spec.Roof is ComposedRoof.Mansard or ComposedRoof.SetbackAttic ? ComposedRoof.FlatParapet : spec.Roof;
                    roofs.Add(new MassRoofDeck(stepRect, stepStoreys * Storey, stepAtt, stepRoof, pitch, spec.Clerestory, AllowSockets: true));
                    break;
                }

            case PlanForm.PerimeterRing when ring && frontage >= 36f && depth >= 36f:
                {
                    float w = FamilyBodyBuilder.RingWingMetres;
                    MassRect[] wings =
                    [
                        new(-x, -y, x, -y + w),
                    new(-x, y - w, x, y),
                    new(-x, -y + w, -x + w, y - w),
                    new(x - w, -y + w, x, y - w),
                ];
                    foreach (MassRect wing in wings)
                    {
                        AttachedSides wingAtt = AttachedSides.None;
                        if (MathF.Abs(wing.X0 - (-x)) < Eps) wingAtt |= attached & (AttachedSides.Left | AttachedSides.LeftCrosswise);
                        if (MathF.Abs(wing.X1 - x) < Eps) wingAtt |= attached & (AttachedSides.Right | AttachedSides.RightCrosswise);
                        volumes.Add(new MassVolume(wing, 0f, wallTop, 0, wallStoreys, MassRole.Main, wingAtt, ReceivesRoof: true));
                        roofs.Add(new MassRoofDeck(wing, wallTop, wingAtt, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    }

                    break;
                }

            case PlanForm.PodiumTower when totalStoreys >= 5 && frontage >= 16f && depth >= 16f:
                {
                    int podStoreys = Math.Clamp(totalStoreys / 4, 2, 3);
                    int shaftStoreys = Math.Max(2, totalStoreys - podStoreys);
                    float podTop = podStoreys * Storey;
                    float shaftW = Math.Clamp(frontage * .56f, 10f, frontage - 4f);
                    float shaftD = Math.Clamp(depth * .56f, 10f, depth - 4f);
                    float sx0 = mirror ? x - shaftW - 2f : -x + 2f;
                    float sy0 = -y + MathF.Max(2.4f, (depth - shaftD) * .5f);
                    var shaftRect = new MassRect(sx0, sy0, sx0 + shaftW, sy0 + shaftD);
                    volumes.Add(new MassVolume(bounds, 0f, podTop, 0, podStoreys, MassRole.Podium, attached, ReceivesRoof: true));
                    volumes.Add(new MassVolume(shaftRect, podTop, totalStoreys * Storey, podStoreys, shaftStoreys, MassRole.TowerShaft, AttachedSides.None, ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(bounds, podTop, attached, ComposedRoof.FlatParapet, 0f, false, AllowSockets: true));
                    roofs.Add(new MassRoofDeck(shaftRect, totalStoreys * Storey, AttachedSides.None, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    break;
                }

            case PlanForm.RecessedPorch when TryRecessedPorch(spec, frontage, depth, mirror, out float px0, out float px1, out float recess, out bool porchCenter):
                {
                    var rearGround = new MassRect(-x, -y + recess, x, y);
                    volumes.Add(new MassVolume(rearGround, 0f, Storey, 0, 1, MassRole.Main, attached, ReceivesRoof: wallStoreys == 1));
                    if (porchCenter)
                    {
                        volumes.Add(new MassVolume(new MassRect(-x, -y, px0, -y + recess), 0f, Storey, 0, 1, MassRole.Wing,
                            attached & (AttachedSides.Left | AttachedSides.LeftCrosswise), ReceivesRoof: wallStoreys == 1));
                        volumes.Add(new MassVolume(new MassRect(px1, -y, x, -y + recess), 0f, Storey, 0, 1, MassRole.Wing,
                            attached & (AttachedSides.Right | AttachedSides.RightCrosswise), ReceivesRoof: wallStoreys == 1));
                    }
                    else if (px0 > -x + Eps)
                    {
                        volumes.Add(new MassVolume(new MassRect(-x, -y, px0, -y + recess), 0f, Storey, 0, 1, MassRole.Wing,
                            attached & (AttachedSides.Left | AttachedSides.LeftCrosswise), ReceivesRoof: wallStoreys == 1));
                    }
                    else
                    {
                        volumes.Add(new MassVolume(new MassRect(px1, -y, x, -y + recess), 0f, Storey, 0, 1, MassRole.Wing,
                            attached & (AttachedSides.Right | AttachedSides.RightCrosswise), ReceivesRoof: wallStoreys == 1));
                    }

                    if (wallStoreys >= 2)
                    {
                        volumes.Add(new MassVolume(bounds, Storey, wallTop, 1, wallStoreys - 1, MassRole.Main, attached, ReceivesRoof: true));
                    }

                    roofs.Add(new MassRoofDeck(bounds, wallTop, attached, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    break;
                }

            case PlanForm.RearOutshot when frontage >= 6f && depth >= 8.5f:
                {
                    float mainD = MathF.Max(5.8f, depth * .62f);
                    float outW = Math.Clamp(frontage * .56f, 3.2f, MathF.Max(3.4f, frontage - 2.2f));
                    int outStoreys = Math.Max(1, wallStoreys - 1);
                    bool right = spec.Rhythm == FacadeRhythm.AsymmetricRight || (spec.Rhythm == FacadeRhythm.Symmetric && mirror);
                    var mainRect = new MassRect(-x, -y, x, -y + mainD);
                    var outRect = right
                        ? new MassRect(x - outW, -y + mainD, x, y)
                        : new MassRect(-x, -y + mainD, -x + outW, y);
                    AttachedSides outAtt = right
                        ? (attached & (AttachedSides.Right | AttachedSides.RightCrosswise))
                        : (attached & (AttachedSides.Left | AttachedSides.LeftCrosswise));
                    volumes.Add(new MassVolume(mainRect, 0f, wallTop, 0, wallStoreys, MassRole.Main, attached, ReceivesRoof: true));
                    volumes.Add(new MassVolume(outRect, 0f, outStoreys * Storey, 0, outStoreys, MassRole.Wing, outAtt, ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(mainRect, wallTop, attached, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    ComposedRoof outRoof = spec.Roof is ComposedRoof.FlatParapet or ComposedRoof.MonoPitch or ComposedRoof.Butterfly or ComposedRoof.Sawtooth
                        ? ComposedRoof.FlatParapet : ComposedRoof.MonoPitch;
                    roofs.Add(new MassRoofDeck(outRect, outStoreys * Storey, outAtt, outRoof, 12f, Clerestory: false, AllowSockets: false));
                    break;
                }

            case PlanForm.SideWing when attached == AttachedSides.None && frontage >= 8.5f && depth >= 7.5f:
                {
                    float mainW = frontage * .62f;
                    float wingSetback = MathF.Min(.95f, depth * .10f);
                    float wingD = MathF.Max(5.2f, depth * .80f);
                    int wingStoreys = Math.Max(1, wallStoreys - 1);
                    bool wingRight = !mirror;
                    var mainRect = wingRight
                        ? new MassRect(-x, -y, -x + mainW, y)
                        : new MassRect(x - mainW, -y, x, y);
                    var wingRect = wingRight
                        ? new MassRect(-x + mainW, -y + wingSetback, x, -y + wingSetback + wingD)
                        : new MassRect(-x, -y + wingSetback, x - mainW, -y + wingSetback + wingD);
                    AttachedSides mainAtt = wingRight ? AttachedSides.Right : AttachedSides.Left;
                    AttachedSides wingAtt = wingRight ? AttachedSides.Left : AttachedSides.Right;
                    volumes.Add(new MassVolume(mainRect, 0f, wallTop, 0, wallStoreys, MassRole.Main, mainAtt, ReceivesRoof: true));
                    volumes.Add(new MassVolume(wingRect, 0f, wingStoreys * Storey, 0, wingStoreys, MassRole.Wing, wingAtt, ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(mainRect, wallTop, mainAtt, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));
                    ComposedRoof wingRoof = spec.Roof is ComposedRoof.Mansard or ComposedRoof.SetbackAttic or ComposedRoof.Sawtooth
                        ? ComposedRoof.FlatParapet : spec.Roof;
                    roofs.Add(new MassRoofDeck(wingRect, wingStoreys * Storey, wingAtt, wingRoof, MathF.Max(12f, pitch - 4f), Clerestory: false, AllowSockets: false));
                    break;
                }

            case PlanForm.StaggeredRow when frontage >= 11.5f && depth >= 7.5f:
                {
                    int count = Math.Clamp((int)MathF.Round(frontage / 6.8f), 2, 12);
                    float modW = frontage / count;
                    float stagger = depth >= 10f ? .85f : .48f;
                    for (int i = 0; i < count; i++)
                    {
                        float mx0 = -x + (i * modW);
                        float mx1 = i == count - 1 ? x : mx0 + modW;
                        bool back = ((i + spec.VariantSeed) & 1) == 1;
                        float my0 = -y + (back ? stagger : 0f);
                        float my1 = y - (back ? 0f : MathF.Min(stagger * .6f, .45f));
                        int modStoreys = wallStoreys >= 3 && count >= 4 && ((i + spec.VariantSeed) % 3 == 1)
                            ? wallStoreys - 1 : wallStoreys;
                        float modTop = modStoreys * Storey;
                        AttachedSides modAtt = AttachedSides.None;
                        if (i > 0 || attached.HasFlag(AttachedSides.Left)) modAtt |= AttachedSides.Left;
                        if (i < count - 1 || attached.HasFlag(AttachedSides.Right)) modAtt |= AttachedSides.Right;
                        var modRect = new MassRect(mx0, my0, mx1, my1);
                        volumes.Add(new MassVolume(modRect, 0f, modTop, 0, modStoreys, MassRole.Main, modAtt, ReceivesRoof: true));
                        ComposedRoof modRoof = spec.Roof;
                        if (spec.Roofs is { Count: > 1 } rPool && spec.Roof is not (ComposedRoof.Mansard or ComposedRoof.SetbackAttic))
                        {
                            ComposedRoof alt = rPool[(i + spec.VariantSeed) % rPool.Count];
                            if (alt is not (ComposedRoof.Mansard or ComposedRoof.SetbackAttic)) modRoof = alt;
                        }

                        roofs.Add(new MassRoofDeck(modRect, modTop, modAtt, modRoof, pitch, spec.Clerestory, AllowSockets: true));
                    }

                    break;
                }

            case PlanForm.DeepOutrigger when frontage >= 10f && depth >= 18f:
                {
                    float frontD = Math.Clamp(depth * .46f, 8.5f, 12.5f);
                    int count = Math.Clamp((int)MathF.Round(frontage / 7.2f), 2, 12);
                    float modW = frontage / count;
                    int outStoreys = Math.Max(1, wallStoreys - 1);
                    float outTop = outStoreys * Storey;
                    for (int i = 0; i < count; i++)
                    {
                        float mx0 = -x + (i * modW);
                        float mx1 = i == count - 1 ? x : mx0 + modW;
                        bool back = ((i + spec.VariantSeed) & 1) == 1;
                        float my0 = -y + (back ? .55f : 0f);
                        float my1 = -y + frontD;
                        AttachedSides modAtt = AttachedSides.None;
                        if (i > 0 || attached.HasFlag(AttachedSides.Left)) modAtt |= AttachedSides.Left;
                        if (i < count - 1 || attached.HasFlag(AttachedSides.Right)) modAtt |= AttachedSides.Right;
                        var frontRect = new MassRect(mx0, my0, mx1, my1);
                        volumes.Add(new MassVolume(frontRect, 0f, wallTop, 0, wallStoreys, MassRole.Main, modAtt, ReceivesRoof: true));
                        roofs.Add(new MassRoofDeck(frontRect, wallTop, modAtt, spec.Roof, pitch, spec.Clerestory, AllowSockets: true));

                        // Paired lower rear outrigger wing extending toward the back of the deep Lot.
                        float ow = modW * .56f;
                        bool alignRight = (i & 1) == 0;
                        float ox0 = alignRight ? mx1 - ow : mx0;
                        float ox1 = alignRight ? mx1 : mx0 + ow;
                        AttachedSides outAtt = alignRight
                            ? (i < count - 1 || attached.HasFlag(AttachedSides.Right) ? AttachedSides.Right : AttachedSides.None)
                            : (i > 0 || attached.HasFlag(AttachedSides.Left) ? AttachedSides.Left : AttachedSides.None);
                        var outRect = new MassRect(ox0, my1, ox1, y - .6f);
                        volumes.Add(new MassVolume(outRect, 0f, outTop, 0, outStoreys, MassRole.Wing, outAtt, ReceivesRoof: true));
                        ComposedRoof outRoof = spec.Roof is ComposedRoof.FlatParapet or ComposedRoof.MonoPitch or ComposedRoof.Butterfly or ComposedRoof.Sawtooth
                            ? ComposedRoof.FlatParapet : ComposedRoof.MonoPitch;
                        roofs.Add(new MassRoofDeck(outRect, outTop, outAtt, outRoof, 10f, Clerestory: false, AllowSockets: true));
                    }

                    break;
                }

            default:
                {
                    int pairHalf = spec.Roof == ComposedRoof.FrontGable ? FamilyBodyBuilder.PairHalf(place, attached) : 0;
                    volumes.Add(new MassVolume(bounds, 0f, wallTop, 0, wallStoreys, MassRole.Main, attached, ReceivesRoof: true));
                    roofs.Add(new MassRoofDeck(bounds, wallTop, attached, spec.Roof, pitch, spec.Clerestory, AllowSockets: true, PairHalf: pairHalf));
                    break;
                }
        }

        List<MassFace> faces = DeriveFaces(bounds, volumes, attached, corner, ring, mirror);

        // Emit exposed street-front corners for CornerGrammar when free from party attachment.
        bool leftFree = !attached.HasFlag(AttachedSides.Left);
        bool rightFree = !attached.HasFlag(AttachedSides.Right);
        if (effectivePlan is not (PlanForm.RecessedPorch or PlanForm.StaggeredRow or PlanForm.DeepOutrigger)
            && (spec.Corner != CornerForm.Square || corner))
        {
            // Find the street-front volume height at each free corner.
            if (rightFree && (corner || spec.Corner != CornerForm.Square))
            {
                MassVolume v = VolumeAtCorner(volumes, x, -y);
                corners.Add(new MassCorner(x, -y, v.BaseZ, v.TopZ, v.Storeys, spec.Corner, RightSide: true));
            }

            if (leftFree && ((corner && !rightFree) || (spec.Corner != CornerForm.Square && (!rightFree || (!corner && spec.Corner != CornerForm.Turret)))))
            {
                MassVolume v = VolumeAtCorner(volumes, -x, -y);
                corners.Add(new MassCorner(-x, -y, v.BaseZ, v.TopZ, v.Storeys, spec.Corner, RightSide: false));
            }
        }

        return new MassPlan(bounds, volumes, faces, roofs, corners);
    }

    /// <summary>
    /// Projects any existing <see cref="FamilyBody"/> (Block, Terrace, Apartment, Midrise, Tower, House, Shop, Workshop)
    /// into a <see cref="MassPlan"/> for unified inspection, socket reasoning, and parity auditing.
    /// </summary>
    public static MassPlan DescribeExisting(FamilyBody body, float frontage, float depth, int storeys,
        AttachedSides attached = AttachedSides.None, bool ring = false,
        int podiumStoreys = 2, float shaftFrontage = 0f, float shaftDepth = 0f)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Composed is { } composed)
        {
            return Compile(composed, frontage, depth, storeys, attached, corner: false, ring: ring);
        }

        if (body.Tower is not null)
        {
            float sw = shaftFrontage > 0f ? shaftFrontage : frontage * .55f;
            float sd = shaftDepth > 0f ? shaftDepth : depth * .55f;
            int pod = Math.Clamp(podiumStoreys, 1, Math.Max(1, storeys - 1));
            var bounds = new MassRect(-frontage / 2f, -depth / 2f, frontage / 2f, depth / 2f);
            var shaft = new MassRect(-sw / 2f, -sd / 2f, sw / 2f, sd / 2f);
            MassVolume[] vols =
            [
                new(bounds, 0f, pod * Storey, 0, pod, MassRole.Podium, attached),
                new(shaft, pod * Storey, storeys * Storey, pod, Math.Max(1, storeys - pod), MassRole.TowerShaft, AttachedSides.None),
            ];
            MassRoofDeck[] decks =
            [
                new(bounds, pod * Storey, attached, ComposedRoof.FlatParapet, 0f, false, true),
                new(shaft, storeys * Storey, AttachedSides.None, ComposedRoof.FlatParapet, 0f, false, true),
            ];
            return new MassPlan(bounds, vols, DeriveFaces(bounds, vols, attached, corner: false, ring: false, mirror: false), decks, []);
        }

        if (body.Midrise is { } mid)
        {
            ComposedRoof roof = mid.Variant == MidriseVariant.GableFront ? ComposedRoof.FrontGable
                : mid.Attic && mid.Variant is MidriseVariant.PrewarApartments or MidriseVariant.BrickLoggia or MidriseVariant.TimberFrame ? ComposedRoof.SetbackAttic
                : ComposedRoof.FlatParapet;
            var spec = new ComposedBody(
                ring ? PlanForm.PerimeterRing : PlanForm.Block,
                roof,
                mid.Variant == MidriseVariant.Ribbon ? FacadeStyle.RibbonBand : FacadeStyle.ArticulatedBrick,
                GroundShops: mid.Shops);
            return Compile(spec, frontage, depth, storeys, attached, corner: false, ring: ring);
        }

        if (body.Terrace is { } terrace)
        {
            (PlanForm plan, ComposedRoof roof) = terrace.Form switch
            {
                TerraceForm.Parapet => (PlanForm.Block, ComposedRoof.FlatParapet),
                TerraceForm.Mansard => (PlanForm.Block, ComposedRoof.Mansard),
                TerraceForm.FrontGable or TerraceForm.PairedGable => (PlanForm.Block, ComposedRoof.FrontGable),
                TerraceForm.BayFront => (PlanForm.BayProjection, ComposedRoof.SideGable),
                _ => (PlanForm.Block, ComposedRoof.SideGable),
            };
            return Compile(new ComposedBody(plan, roof, FacadeStyle.PunchedBay, PitchDegrees: body.GableDegrees), frontage, depth, storeys, attached);
        }

        if (body.Apartment is { } apt)
        {
            (PlanForm plan, ComposedRoof roof) = apt.Form switch
            {
                ApartmentForm.Hipped or ApartmentForm.CentreGable => (PlanForm.Block, ComposedRoof.Hipped),
                ApartmentForm.SideGable => (PlanForm.Block, ComposedRoof.SideGable),
                ApartmentForm.Mansard => (PlanForm.Block, ComposedRoof.Mansard),
                ApartmentForm.BayFront => (PlanForm.BayProjection, ComposedRoof.FlatParapet),
                ApartmentForm.Forecourt => (PlanForm.Forecourt, ComposedRoof.FlatParapet),
                ApartmentForm.Setback => (PlanForm.SetbackTop, ComposedRoof.FlatParapet),
                _ => (PlanForm.Block, ComposedRoof.FlatParapet),
            };
            return Compile(new ComposedBody(plan, roof, FacadeStyle.PunchedBay, PitchDegrees: body.GableDegrees), frontage, depth, storeys, attached);
        }

        ComposedRoof fallbackRoof = body.GableDegrees > 0f ? ComposedRoof.SideGable : ComposedRoof.FlatParapet;
        return Compile(new ComposedBody(PlanForm.Block, fallbackRoof, body.Shopfront ? FacadeStyle.ShopfrontBase : FacadeStyle.PunchedBay,
            PitchDegrees: body.GableDegrees, GroundShops: body.Shopfront), frontage, depth, storeys, attached);
    }

    private static MassVolume VolumeAtCorner(List<MassVolume> volumes, float cx, float cy)
    {
        MassVolume best = volumes[0];
        float bestDist = float.MaxValue;
        for (int i = 0; i < volumes.Count; i++)
        {
            MassVolume v = volumes[i];
            if (v.BaseZ > Eps) continue;
            float dx = cx < v.Footprint.X0 ? v.Footprint.X0 - cx : cx > v.Footprint.X1 ? cx - v.Footprint.X1 : 0f;
            float dy = cy < v.Footprint.Y0 ? v.Footprint.Y0 - cy : cy > v.Footprint.Y1 ? cy - v.Footprint.Y1 : 0f;
            float dist = (dx * dx) + (dy * dy);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = v;
            }
        }

        return best;
    }

    /// <summary>
    /// Derives every exposed exterior wall stretch across all volumes by subtracting intervals occluded
    /// by sibling volumes that share the same plane and overlap vertically.
    /// </summary>
    private static List<MassFace> DeriveFaces(MassRect bounds, IReadOnlyList<MassVolume> volumes,
        AttachedSides attached, bool corner, bool ring, bool mirror)
    {
        var faces = new List<MassFace>(volumes.Count * 4);
        for (int i = 0; i < volumes.Count; i++)
        {
            MassVolume v = volumes[i];
            MassRect r = v.Footprint;
            // Four cardinal sides in Blender Z-up space: Front (-Y), Back (+Y), Left (-X), Right (+X).
            (Vector3 Origin, Vector3 Along, Vector3 Outward, float Span, int Axis, float PlaneCoord, int Dir)[] sides =
            [
                (new(r.X0, r.Y0, 0f), Vector3.UnitX, -Vector3.UnitY, r.Width, 0, r.Y0, -1),
                (new(r.X1, r.Y1, 0f), -Vector3.UnitX, Vector3.UnitY, r.Width, 0, r.Y1, 1),
                (new(r.X0, r.Y1, 0f), -Vector3.UnitY, -Vector3.UnitX, r.Depth, 1, r.X0, -1),
                (new(r.X1, r.Y0, 0f), Vector3.UnitY, Vector3.UnitX, r.Depth, 1, r.X1, 1),
            ];

            for (int s = 0; s < sides.Length; s++)
            {
                (Vector3 origin, Vector3 along, Vector3 outward, float span, int axis, float plane, int dir) = sides[s];
                FaceRole role = ClassifyFace(bounds, r, v, s, attached, corner, ring);

                // Subtract stretches occluded by another volume touching this face plane at overlapping Z.
                var open = new List<(float A, float B)> { (0f, span) };
                for (int j = 0; j < volumes.Count; j++)
                {
                    if (i == j) continue;
                    MassVolume other = volumes[j];
                    if (other.TopZ <= v.BaseZ + Eps || other.BaseZ >= v.TopZ - Eps) continue;
                    // Only subtract when the other volume covers the full vertical range of this volume (avoids vertical T-junction holes).
                    if (other.BaseZ > v.BaseZ + Eps || other.TopZ < v.TopZ - Eps) continue;

                    MassRect o = other.Footprint;
                    bool touches = axis == 0
                        ? (dir < 0 ? MathF.Abs(o.Y1 - plane) < Eps : MathF.Abs(o.Y0 - plane) < Eps)
                        : (dir < 0 ? MathF.Abs(o.X1 - plane) < Eps : MathF.Abs(o.X0 - plane) < Eps);
                    if (!touches) continue;

                    (float ca, float cb) = s switch
                    {
                        0 => (o.X0 - r.X0, o.X1 - r.X0),
                        1 => (r.X1 - o.X1, r.X1 - o.X0),
                        2 => (r.Y1 - o.Y1, r.Y1 - o.Y0),
                        _ => (o.Y0 - r.Y0, o.Y1 - r.Y0),
                    };
                    ca = MathF.Max(0f, ca);
                    cb = MathF.Min(span, cb);
                    if (cb - ca <= Eps) continue;

                    var next = new List<(float A, float B)>(open.Count + 1);
                    foreach ((float a, float b) in open)
                    {
                        if (cb <= a + Eps || ca >= b - Eps) next.Add((a, b));
                        else
                        {
                            if (ca > a + Eps) next.Add((a, ca));
                            if (cb < b - Eps) next.Add((cb, b));
                        }
                    }

                    open = next;
                }

                foreach ((float a, float b) in open)
                {
                    if (b - a < .15f) continue;
                    faces.Add(new MassFace(origin, along, outward, a, b, v.BaseZ, v.TopZ, v.BaseStorey, v.Storeys, role, mirror));
                }
            }
        }

        return faces;
    }

    private static FaceRole ClassifyFace(MassRect bounds, MassRect r, MassVolume v, int sideIndex,
        AttachedSides attached, bool corner, bool ring)
    {
        if (sideIndex == 0)
        {
            if (MathF.Abs(r.Y0 - bounds.Y0) < Eps || v.Role is MassRole.Main or MassRole.Attic or MassRole.TowerShaft or MassRole.BayProjection)
            {
                return ring && MathF.Abs(r.Y0 - bounds.Y0) > Eps ? FaceRole.Yard : FaceRole.Street;
            }

            return FaceRole.Street;
        }

        if (sideIndex == 1)
        {
            if (MathF.Abs(r.Y1 - bounds.Y1) < Eps) return ring ? FaceRole.Street : FaceRole.Back;
            return FaceRole.Yard;
        }

        if (sideIndex == 2)
        {
            if (MathF.Abs(r.X0 - bounds.X0) < Eps)
            {
                if (attached.HasFlag(AttachedSides.Left)) return FaceRole.Party;
                return corner ? FaceRole.SideStreet : FaceRole.End;
            }

            return ring ? FaceRole.Yard : FaceRole.Return;
        }

        // sideIndex == 3 (+X right)
        if (MathF.Abs(r.X1 - bounds.X1) < Eps)
        {
            if (attached.HasFlag(AttachedSides.Right)) return FaceRole.Party;
            return corner ? FaceRole.SideStreet : FaceRole.End;
        }

        return ring ? FaceRole.Yard : FaceRole.Return;
    }
}
