using System.Numerics;
using Borough.Core.Determinism;
using Borough.Core.Quantities;
using Borough.Core.Space;

namespace Borough.Appearance;

public enum FamilyChoice : byte
{
    /// <summary>A family's conditions admitted the Building.</summary>
    Eligible,

    /// <summary>No family admitted the Building, so its kind's fallback draws it.</summary>
    Fallback,

    /// <summary>No family admitted the Building and its kind has no fallback.</summary>
    Missing,
}

public readonly record struct FamilyPick(AppearanceFamily? Family, FamilyChoice Choice);

/// <summary>The run a detached house stands in: the coordinates its shared draws use, and what it shares.</summary>
public readonly record struct HouseRun(ulong Entity, Ticks Era, RunShare Share);

/// <summary>
/// The terrace an attached house, or the run an apartment Building, stands in: the coordinates its
/// shared draws use, the Building's place in it counted from the face's start, and how many Lots it spans.
/// </summary>
public readonly record struct Terrace(ulong Entity, Ticks Era, ulong Cell, int Index, int Houses);

/// <summary>
/// Chooses one Appearance Family per Building by a weighted draw over the families that admit it.
/// </summary>
/// <remarks>
/// The draw is a function of the Building's own facts and id, so no edit elsewhere in the city can
/// change it (adr/0173). Attached Buildings on one block face raised in the same era draw with a
/// shared seed, and a shared eligible set then gives them the same family. Detached houses on one
/// block face and era fall into runs of neighboring Lots by their position along the face, so a run
/// is a function of each Building's own facts too. Attached houses that only terrace families admit
/// fall into terraces the same way, and a terrace never shares its form with the terraces either
/// side of it. A Building whose draw falls to an apartment family stands in a run of apartments on
/// any face, and the run ranks its form among the apartment families the same way.
/// </remarks>
public static class FamilyPicker
{
    private const ulong FaceSpace = 1UL << 63;
    private const ulong RunSpace = FaceSpace | (1UL << 62);
    private const ulong TerraceSpace = FaceSpace | (1UL << 61);
    private const ulong ApartmentSpace = FaceSpace | (1UL << 60);
    private const ulong ShopSpace = FaceSpace | (1UL << 59);
    private const ulong WorkshopSpace = FaceSpace | (1UL << 58);
    private const ulong WideSpace = FaceSpace | (1UL << 57);
    private const ulong MidriseSpace = FaceSpace | (1UL << 56);
    private const ulong CustomGroupSpace = FaceSpace | (1UL << 55);
    private const int RunFaceShift = 20;

    /// <summary>
    /// Six urban palette anchors (warm terracotta brick, golden sandstone, pale limestone,
    /// muted sage, cool slate, deep charcoal) used by deterministic Voronoi spatial coherence
    /// to harmonize color schemes across families in the same neighborhood.
    /// </summary>
    private static readonly Paint[] DistrictMoodAnchors =
    [
        new(165, 92, 72),
        new(206, 186, 148),
        new(226, 222, 212),
        new(136, 152, 130),
        new(106, 124, 140),
        new(78, 84, 92),
    ];

    /// <summary>
    /// Deterministic Voronoi district hash for a world position. Uses a 3×3 neighborhood of
    /// jittered coarse cells so district boundaries form organic polygons with zero simulation state.
    /// </summary>
    public static ulong DistrictOf(WorldKey world, int eastMetres, int northMetres, int cellMetres)
    {
        int cell = Math.Max(32, cellMetres);
        int gx = FloorDiv(eastMetres, cell);
        int gy = FloorDiv(northMetres, cell);
        int margin = cell * 15 / 100;
        int span = Math.Max(1, cell - (margin * 2));

        ulong worldSeed = Randomness.Draw(world, CustomGroupSpace, Ticks.Zero, PurposeTag.AppearanceFamily);
        long bestDist2 = long.MaxValue;
        ulong bestHash = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = gx + dx;
                int cy = gy + dy;
                ulong h = Mix(worldSeed
                    ^ ((ulong)(uint)cx * 0x9E3779B97F4A7C15UL)
                    ^ ((ulong)(uint)cy * 0xBF58476D1CE4E5B9UL));
                int sx = (cx * cell) + margin + (int)(((h & 0xFFFFUL) * (ulong)span) >> 16);
                int sy = (cy * cell) + margin + (int)((((h >> 16) & 0xFFFFUL) * (ulong)span) >> 16);
                long ddx = (long)eastMetres - sx;
                long ddy = (long)northMetres - sy;
                long dist2 = (ddx * ddx) + (ddy * ddy);
                if (dist2 < bestDist2 || (dist2 == bestDist2 && h < bestHash))
                {
                    bestDist2 = dist2;
                    bestHash = h;
                }
            }
        }

        return bestHash;
    }

    private static int FloorDiv(int value, int divisor)
    {
        int q = value / divisor;
        int r = value % divisor;
        return r < 0 ? q - 1 : q;
    }

    private static ulong StableStringHash(string text)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static int EffectiveFamilyWeight(AppearanceFamily family, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        if (preset.Coherence is not { FamilyBias: > 0f } coherence
            || facts.EastMetres == int.MinValue || facts.NorthMetres == int.MinValue) return family.Weight;

        ulong district = DistrictOf(world, facts.EastMetres, facts.NorthMetres, coherence.CellMetres);
        ulong h = Mix(district ^ StableStringHash(family.Id));
        long u = (long)(h & 0x3FFUL); // 0..1023
        // Top ~32% of families per district receive a crisp weight boost so each neighborhood
        // develops a recognizable architectural signature rather than smearing weight evenly.
        if (u < 700L) return family.Weight;
        long ramp = ((u - 700L) * 1024L) / 323L; // 0..1024
        long biasScaled = (long)MathF.Round(coherence.FamilyBias * 2048f);
        long factor = 1024L + ((biasScaled * (512L + (ramp / 2L))) >> 10);
        return (int)Math.Clamp(((family.Weight * factor) + 512L) >> 10, 1L, 1000L);
    }

    private static int EffectivePaintWeight(PaintScheme scheme, int schemeIndex, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        if (preset.Coherence is not { PaletteBias: > 0f } coherence
            || facts.EastMetres == int.MinValue || facts.NorthMetres == int.MinValue) return scheme.Weight;

        ulong district = DistrictOf(world, facts.EastMetres, facts.NorthMetres, coherence.CellMetres);
        long affScaled; // 0..1024
        if (PrimaryPaintOf(scheme) is { } paint)
        {
            Paint anchor = DistrictMoodAnchors[(int)(district % (ulong)DistrictMoodAnchors.Length)];
            int tr = Math.Clamp(anchor.R + (int)((district >> 8) % 37UL) - 18, 0, 255);
            int tg = Math.Clamp(anchor.G + (int)((district >> 16) % 37UL) - 18, 0, 255);
            int tb = Math.Clamp(anchor.B + (int)((district >> 24) % 37UL) - 18, 0, 255);
            long dr = paint.R - tr;
            long dg = paint.G - tg;
            long db = paint.B - tb;
            long dist2 = (dr * dr) + (dg * dg) + (db * db);
            affScaled = Math.Clamp(1024L - ((dist2 * 1024L) / 6500L), 0L, 1024L);
        }
        else
        {
            ulong h = Mix(district ^ ((ulong)(uint)schemeIndex * 0x9E3779B97F4A7C15UL));
            affScaled = (long)(h & 0x3FFUL);
        }

        long biasScaled = (long)MathF.Round(coherence.PaletteBias * 1024f);
        long factor = 1024L + ((biasScaled * affScaled * affScaled) >> 20);
        return (int)Math.Clamp(((scheme.Weight * factor) + 512L) >> 10, 1L, 1000L);
    }

    private static Paint? PrimaryPaintOf(PaintScheme scheme)
    {
        if (scheme.Parts.TryGetValue("wall", out Paint wall)) return wall;
        if (scheme.Parts.TryGetValue("spandrel", out Paint spandrel)) return spandrel;
        if (scheme.Parts.TryGetValue("panel", out Paint panel)) return panel;
        if (scheme.Parts.TryGetValue("trim", out Paint trim)) return trim;
        foreach (Paint p in scheme.Parts.Values) return p;
        return null;
    }

    /// <remarks>
    /// The apartment families share one place in the draw, weighted by their total over the number of
    /// forms the Lot admits, so adding forms does not crowd out other families. The shop families share
    /// another the same way. An apartment or shop then takes its run's form, or a weighted draw among
    /// its group's families where it stands in no run.
    /// </remarks>
    public static FamilyPick Pick(StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(preset);

        int customCount = preset.Groups?.Count ?? 0;
        long total = 0;
        Span<long> weights = stackalloc long[Groups];
        Span<ulong> forms = stackalloc ulong[Groups];
        long[]? customWeights = customCount > 0 ? new long[customCount] : null;
        int[]? customMembers = customCount > 0 ? new int[customCount] : null;
        bool terraced = true;
        foreach (AppearanceFamily family in preset.Families)
        {
            if (family.Fallback || !family.Admits(facts)) continue;
            int w = EffectiveFamilyWeight(family, preset, world, facts);
            terraced &= IsTerraceFamily(family, preset, facts);
            if (CustomGroupIndex(preset, family) is { } ci)
            {
                customWeights![ci] += w;
                customMembers![ci]++;
            }
            else if (GroupOf(family) is { } group)
            {
                weights[(int)group] += w;
                forms[(int)group] |= 1UL << FormOf(family);
            }
            else
            {
                total += w;
            }
        }

        if (total > 0 && terraced && TerraceOf(preset, world, facts) is { } terrace)
        {
            return new FamilyPick(TerraceFamily(preset, world, facts, terrace), FamilyChoice.Eligible);
        }

        Span<long> pools = stackalloc long[Groups];
        long pooled = 0;
        for (int g = 0; g < Groups; g++)
        {
            pools[g] = weights[g] > 0 ? Math.Max(1L, weights[g] / BitOperations.PopCount(forms[g])) : 0;
            pooled += pools[g];
        }

        long[]? customPools = customCount > 0 ? new long[customCount] : null;
        for (int ci = 0; ci < customCount; ci++)
        {
            GroupRule rule = preset.Groups![ci];
            customPools![ci] = customWeights![ci] > 0
                ? (rule.PoolByForm ? Math.Max(1L, customWeights[ci] / Math.Max(1, customMembers![ci])) : customWeights[ci])
                : 0;
            pooled += customPools[ci];
        }

        if (total + pooled > 0)
        {
            (ulong entity, Ticks era) = SeedOf(preset, world, facts);
            ulong draw = Randomness.Draw(world, entity, era, PurposeTag.AppearanceFamily);
            long at = (long)(draw % (ulong)(total + pooled));
            for (int g = 0; g < Groups; g++)
            {
                if (at >= pools[g])
                {
                    at -= pools[g];
                    continue;
                }

                var group = (FormGroup)g;
                if (GroupRunOf(group, preset, world, facts) is { } run)
                {
                    return new FamilyPick(TerraceFamily(preset, world, facts, run, group), FamilyChoice.Eligible);
                }

                long within = (long)(draw / (ulong)(total + pooled) % (ulong)weights[g]);
                foreach (AppearanceFamily family in preset.Families)
                {
                    if (family.Fallback || !family.Admits(facts) || CustomGroupIndex(preset, family) is not null || GroupOf(family) != group) continue;
                    within -= EffectiveFamilyWeight(family, preset, world, facts);
                    if (within < 0) return new FamilyPick(family, FamilyChoice.Eligible);
                }
            }

            for (int ci = 0; ci < customCount; ci++)
            {
                if (at >= customPools![ci])
                {
                    at -= customPools[ci];
                    continue;
                }

                GroupRule rule = preset.Groups![ci];
                if (CustomGroupRunOf(rule, ci, preset, world, facts) is { } run)
                {
                    return new FamilyPick(CustomGroupFamily(preset, world, facts, run, rule), FamilyChoice.Eligible);
                }

                long within = (long)(draw / (ulong)(total + pooled) % (ulong)customWeights![ci]);
                foreach (AppearanceFamily family in preset.Families)
                {
                    if (family.Fallback || !family.Admits(facts) || family.Group != rule.Id) continue;
                    within -= EffectiveFamilyWeight(family, preset, world, facts);
                    if (within < 0) return new FamilyPick(family, FamilyChoice.Eligible);
                }
            }

            foreach (AppearanceFamily family in preset.Families)
            {
                if (family.Fallback || !family.Admits(facts) || CustomGroupIndex(preset, family) is not null || GroupOf(family) is not null) continue;
                at -= EffectiveFamilyWeight(family, preset, world, facts);
                if (at < 0) return new FamilyPick(family, FamilyChoice.Eligible);
            }
        }

        string kind = facts.Kind;
        AppearanceFamily? fallback = Array.Find(preset.Families, f => f.Fallback && Array.IndexOf(f.Kinds, kind) >= 0);
        return fallback is null
            ? new FamilyPick(null, FamilyChoice.Missing)
            : new FamilyPick(fallback, FamilyChoice.Fallback);
    }

    /// <summary>The families whose forms share one place in the draw and stand in runs that differ in form.</summary>
    private enum FormGroup
    {
        Apartment,
        Shop,
        Workshop,
        WideHouse,
        Midrise,
    }

    private const int Groups = 5;

    private static FormGroup? GroupOf(AppearanceFamily family) => family.Body switch
    {
        { Apartment: not null } => FormGroup.Apartment,
        { Shop: not null } => FormGroup.Shop,
        { Workshop: not null } => FormGroup.Workshop,
        { House.Wide: true } => FormGroup.WideHouse,
        { Midrise: not null } => FormGroup.Midrise,
        _ => null,
    };

    /// <remarks>
    /// Each mid-rise family is its own form, and all of them share form 0 here so the group keeps its
    /// families' whole weight in the draw.
    /// </remarks>
    private static int FormOf(AppearanceFamily family) => family.Body switch
    {
        { Apartment: { } a } => (int)a.Form,
        { Shop: { } s } => (int)s.Form,
        { Workshop: { } w } => (int)w.Form,
        { House: { } h } => (int)h.Variant,
        _ => 0,
    };

    /// <summary>Which of <see cref="FamilyBodyBuilder.HouseSeeds"/> draws a Building's house body is built from.</summary>
    public static int House(WorldKey world, ulong building) => House(world, building, Ticks.Zero);

    /// <summary>
    /// The draw a Building's house body is built from, and the draw whose roof pitch it takes. A matched
    /// run shares the pitch and a run of copies shares both.
    /// </summary>
    public static (int House, int Pitch) House(StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(preset);
        HouseRun run = RunOf(preset, world, facts);
        int own = House(world, facts.Id);
        int shared = House(world, run.Entity, run.Era);
        return run.Share switch
        {
            RunShare.Copies => (shared, shared),
            RunShare.Matched => (own, shared),
            _ => (own, own),
        };
    }

    /// <summary>
    /// The run a Building stands in. Only Buildings on a <see cref="BlockPattern.Detached"/> face that
    /// is not attached run together, and a preset without runs leaves every Building alone.
    /// </summary>
    /// <remarks>
    /// A face draws one run length in Lots for each era. A run is the stretch of the face that many
    /// parcels long holding the Lot's Address, so faces carved into equal parcels split into equal runs.
    /// </remarks>
    public static HouseRun RunOf(StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (preset.Runs is not { } runs || RunSpan(preset, world, facts) is not { } span)
        {
            return new HouseRun(facts.Id, Ticks.Zero, RunShare.Alone);
        }

        (Ticks era, _, ulong cell) = span;
        ulong entity = RunSpace | (facts.Face << RunFaceShift) | cell;

        long total = runs.Alone + runs.Matched + runs.Copies;
        long at = (long)(Randomness.Draw(world, entity, era, PurposeTag.AppearanceRunShare) % (ulong)total);
        RunShare share = at < runs.Alone ? RunShare.Alone
            : at < runs.Alone + runs.Matched ? RunShare.Matched
            : RunShare.Copies;
        return new HouseRun(entity, era, share);
    }

    /// <summary>The era, length in Lots and cell of the run of detached houses a Building stands in.</summary>
    private static (Ticks Era, int Houses, ulong Cell)? RunSpan(StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        if (preset.Runs is not { } runs || facts.Face == 0 || facts.ParcelFrontage <= 0
            || facts.Pattern != BlockPattern.Detached || Array.IndexOf(preset.Attached, facts.Pattern) >= 0)
        {
            return null;
        }

        Ticks era = EraOf(preset, facts);
        ulong lengths = (ulong)(runs.Houses.High - runs.Houses.Low + 1);
        int houses = (int)(runs.Houses.Low + (long)(Randomness.Draw(world, FaceSpace | facts.Face, era, PurposeTag.AppearanceRun) % lengths));
        return (era, houses, (ulong)(facts.Offset / (facts.ParcelFrontage * houses)));
    }

    /// <summary>
    /// The terrace an attached Building stands in, or <c>null</c> where the preset has no terraces or
    /// the Building stands on no attached face.
    /// </summary>
    /// <remarks>
    /// A face draws one terrace length in Lots for each era, and a terrace is that many parcels of the
    /// face, as a run of detached houses is.
    /// </remarks>
    public static Terrace? TerraceOf(StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (preset.Terraces is not { } span || facts.Face == 0 || facts.ParcelFrontage <= 0
            || Array.IndexOf(preset.Attached, facts.Pattern) < 0)
        {
            return null;
        }

        Ticks era = EraOf(preset, facts);
        ulong lengths = (ulong)(span.High - span.Low + 1);
        int houses = (int)(span.Low + (long)(Randomness.Draw(world, FaceSpace | facts.Face, era, PurposeTag.AppearanceTerrace) % lengths));
        int parcel = facts.Offset / facts.ParcelFrontage;
        ulong cell = (ulong)(parcel / houses);
        return new Terrace(TerraceSpace | (facts.Face << RunFaceShift) | cell, era, cell, parcel % houses, houses);
    }

    /// <summary>
    /// The run of apartment Buildings a Building stands in, or <c>null</c> where the preset has no
    /// apartment runs or the Building stands on no block face.
    /// </summary>
    /// <remarks>
    /// A face side draws one run length in Lots and splits into runs as it does into terraces, but
    /// not by era, so neighbors raised years apart still stand in neighboring runs and differ in form.
    /// </remarks>
    public static Terrace? ApartmentRunOf(StylePreset preset, WorldKey world, in BuildingFacts facts) =>
        GroupRunOf(FormGroup.Apartment, preset, world, facts);

    /// <summary>
    /// The parade of shop Buildings a Building stands in, or <c>null</c> where the preset has no shop
    /// runs or the Building stands on no block face. A face side splits into parades as it does into
    /// apartment runs.
    /// </summary>
    public static Terrace? ShopRunOf(StylePreset preset, WorldKey world, in BuildingFacts facts) =>
        GroupRunOf(FormGroup.Shop, preset, world, facts);

    /// <summary>
    /// The run of workshop Buildings a Building stands in, or <c>null</c> where the preset has no
    /// workshop runs or the Building stands on no block face.
    /// </summary>
    public static Terrace? WorkshopRunOf(StylePreset preset, WorldKey world, in BuildingFacts facts) =>
        GroupRunOf(FormGroup.Workshop, preset, world, facts);

    /// <summary>
    /// The run of detached houses a wide house ranks its form on, or <c>null</c> where the Building
    /// stands in no run. Neighboring runs of one era differ in form.
    /// </summary>
    public static Terrace? WideHouseRunOf(StylePreset preset, WorldKey world, in BuildingFacts facts) =>
        GroupRunOf(FormGroup.WideHouse, preset, world, facts);

    /// <summary>
    /// The run of one mid-rise Building a Building ranks its family on, or <c>null</c> where it stands
    /// on no block face. A mid-rise Building differs in family from its neighbors on the face.
    /// </summary>
    public static Terrace? MidriseRunOf(StylePreset preset, WorldKey world, in BuildingFacts facts) =>
        GroupRunOf(FormGroup.Midrise, preset, world, facts);

    private static Terrace? GroupRunOf(FormGroup group, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (group == FormGroup.WideHouse)
        {
            if (RunSpan(preset, world, facts) is not { } run) return null;
            int place = facts.Offset / facts.ParcelFrontage % run.Houses;
            return new Terrace(WideSpace | (facts.Face << RunFaceShift) | run.Cell, run.Era, run.Cell, place, run.Houses);
        }

        if (group == FormGroup.Midrise)
        {
            if (facts.Face == 0 || facts.ParcelFrontage <= 0) return null;
            ulong place = (ulong)(facts.Offset / facts.ParcelFrontage);
            return new Terrace(MidriseSpace | (facts.Face << RunFaceShift) | place, new Ticks((ulong)facts.Side), place, 0, 1);
        }

        Bounds? lengths = group switch
        {
            FormGroup.Shop => preset.ShopRuns,
            FormGroup.Workshop => preset.WorkshopRuns,
            _ => preset.ApartmentRuns,
        };
        if (lengths is not { } span || facts.Face == 0 || facts.ParcelFrontage <= 0) return null;

        var era = new Ticks((ulong)facts.Side);
        (ulong space, PurposeTag tag) = group switch
        {
            FormGroup.Shop => (ShopSpace, PurposeTag.AppearanceShopRun),
            FormGroup.Workshop => (WorkshopSpace, PurposeTag.AppearanceWorkshopRun),
            _ => (ApartmentSpace, PurposeTag.AppearanceApartmentRun),
        };
        ulong choices = (ulong)(span.High - span.Low + 1);
        int lots = (int)(span.Low + (long)(Randomness.Draw(world, FaceSpace | facts.Face, era, tag) % choices));
        int parcel = facts.Offset / facts.ParcelFrontage;
        ulong cell = (ulong)(parcel / lots);
        return new Terrace(space | (facts.Face << RunFaceShift) | cell, era, cell, parcel % lots, lots);
    }

    /// <summary>The draw a run's shared look is built from, out of <see cref="FamilyBodyBuilder.HouseSeeds"/>.</summary>
    public static int RunSeed(WorldKey world, Terrace run) => House(world, run.Entity, run.Era);

    private static int? CustomGroupIndex(StylePreset preset, AppearanceFamily family)
    {
        if (family.Group is not { } id || preset.Groups is not { Count: > 0 } groups) return null;
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i].Id == id) return i;
        }

        return null;
    }

    private static Terrace? CustomGroupRunOf(GroupRule rule, int groupIndex, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        if (facts.Face == 0 || facts.ParcelFrontage <= 0) return null;
        if (rule.AttachedOnly && Array.IndexOf(preset.Attached, facts.Pattern) < 0) return null;

        Ticks era = rule.ByEra ? EraOf(preset, facts) : new Ticks((ulong)facts.Side);
        ulong space = CustomGroupSpace | (((ulong)groupIndex & 0x7FUL) << 48);
        ulong choices = (ulong)(rule.Lots.High - rule.Lots.Low + 1);
        ulong runDraw = Mix(Randomness.Draw(world, FaceSpace | facts.Face, era, PurposeTag.AppearanceTerrace) ^ StableStringHash(rule.Id));
        int lots = (int)(rule.Lots.Low + (long)(runDraw % choices));
        int parcel = facts.Offset / facts.ParcelFrontage;
        ulong cell = (ulong)(parcel / lots);
        return new Terrace(space | (facts.Face << RunFaceShift) | cell, era, cell, parcel % lots, lots);
    }

    private static AppearanceFamily CustomGroupFamily(StylePreset preset, WorldKey world, in BuildingFacts facts, Terrace run, GroupRule rule)
    {
        ulong Seed(ulong cell) => Randomness.Draw(world, (run.Entity & ~CellMask) | cell, run.Era, PurposeTag.AppearanceFamily);

        if (!rule.AvoidNeighborRepeat || run.Cell % 2 == 0)
        {
            return Ranked(preset, world, facts, Seed(run.Cell), group: null, customGroup: rule.Id);
        }

        AppearanceFamily before = Ranked(preset, world, facts, Seed(run.Cell - 1), group: null, customGroup: rule.Id);
        AppearanceFamily after = Ranked(preset, world, facts, Seed(run.Cell + 1), group: null, customGroup: rule.Id);
        return Ranked(preset, world, facts, Seed(run.Cell), group: null, customGroup: rule.Id, before, after);
    }

    /// <summary>The terrace or apartment run a family's form spans, or <c>null</c> for a family without one.</summary>
    public static Terrace? FormRunOf(AppearanceFamily family, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(family);
        if (CustomGroupIndex(preset, family) is { } ci)
        {
            return CustomGroupRunOf(preset.Groups![ci], ci, preset, world, facts);
        }

        return family.Body switch
        {
            { Terrace: not null } => TerraceOf(preset, world, facts),
            { Apartment: not null } => ApartmentRunOf(preset, world, facts),
            { Shop: not null } => ShopRunOf(preset, world, facts),
            { Workshop: not null } => WorkshopRunOf(preset, world, facts),
            _ => null,
        };
    }

    /// <summary>The roof pitch in degrees a terrace's or apartment run's Buildings share, or 0 for a form without one.</summary>
    public static int TerracePitch(AppearanceFamily family, WorldKey world, Terrace terrace)
    {
        ArgumentNullException.ThrowIfNull(family);
        if ((family.Body?.Terrace?.PitchDegrees ?? family.Body?.Apartment?.PitchDegrees ?? family.Body?.Shop?.PitchDegrees ?? family.Body?.Workshop?.PitchDegrees) is not { } pitch) return 0;
        ulong draw = Randomness.Draw(world, terrace.Entity, terrace.Era, PurposeTag.AppearanceTerracePitch);
        return (int)(pitch.Low + (long)(draw % (ulong)(pitch.High - pitch.Low + 1)));
    }

    /// <summary>
    /// A terrace's or apartment run's family. An even run takes its first-ranked family; an odd one
    /// passes over the forms its two neighbors took, so no two neighboring runs share a form.
    /// </summary>
    /// <remarks>
    /// Each terrace ranks every family once, so two Buildings that admit different families still
    /// agree on a terrace's pick unless the pick admits only one of them. A neighbor whose Lot admits
    /// a family this Building does not can therefore still match it.
    /// </remarks>
    /// <param name="group">Rank only this group's families, once the Building's draw has put it in the group.</param>
    private static AppearanceFamily TerraceFamily(StylePreset preset, WorldKey world, in BuildingFacts facts, Terrace terrace,
        FormGroup? group = null)
    {
        ulong Seed(ulong cell) => Randomness.Draw(world, (terrace.Entity & ~CellMask) | cell, terrace.Era, PurposeTag.AppearanceFamily);

        if (terrace.Cell % 2 == 0) return Ranked(preset, world, facts, Seed(terrace.Cell), group, customGroup: null);
        AppearanceFamily before = Ranked(preset, world, facts, Seed(terrace.Cell - 1), group, customGroup: null);
        AppearanceFamily after = Ranked(preset, world, facts, Seed(terrace.Cell + 1), group, customGroup: null);
        return Ranked(preset, world, facts, Seed(terrace.Cell), group, customGroup: null, before, after);
    }

    private const ulong CellMask = (1UL << RunFaceShift) - 1;

    /// <summary>
    /// The lowest-scoring family that admits the Building, leaving out the forms of up to two families
    /// while any other remains. A family's score is its lowest of one hashed ticket per unit of weight,
    /// so each family ranks first in proportion to its weight.
    /// </summary>
    private static AppearanceFamily Ranked(StylePreset preset, WorldKey world, in BuildingFacts facts, ulong seed, FormGroup? group,
        string? customGroup, AppearanceFamily? skip = null, AppearanceFamily? also = null)
    {
        AppearanceFamily? best = null, first = null;
        ulong bestScore = ulong.MaxValue, firstScore = ulong.MaxValue;
        for (int i = 0; i < preset.Families.Length; i++)
        {
            AppearanceFamily family = preset.Families[i];
            if (family.Fallback || !family.Admits(facts)) continue;
            if (customGroup is not null)
            {
                if (family.Group != customGroup) continue;
            }
            else if (group is not null && (CustomGroupIndex(preset, family) is not null || GroupOf(family) != group))
            {
                continue;
            }

            int tickets = EffectiveFamilyWeight(family, preset, world, facts);
            ulong score = ulong.MaxValue;
            for (int ticket = 0; ticket < tickets; ticket++)
            {
                score = Math.Min(score, Mix(seed ^ ((ulong)i << 32) ^ (ulong)ticket));
            }

            if (first is null || score < firstScore) (first, firstScore) = (family, score);
            if (SameForm(family, skip) || SameForm(family, also)) continue;
            if (best is null || score < bestScore) (best, bestScore) = (family, score);
        }

        return best ?? first!;
    }

    /// <summary>Two families share a form where they name the same terrace or apartment form.</summary>
    private static bool SameForm(AppearanceFamily family, AppearanceFamily? other) => other is not null
        && (ReferenceEquals(family, other)
            || family.Body?.Terrace is { } t && t.Form == other.Body?.Terrace?.Form
            || family.Body?.Apartment is { } a && a.Form == other.Body?.Apartment?.Form
            || family.Body?.Shop is { } s && s.Form == other.Body?.Shop?.Form
            || family.Body?.Workshop is { } w && w.Form == other.Body?.Workshop?.Form
            || family.Body?.House is { Wide: true } h && h.Variant == other.Body?.House?.Variant);

    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
        z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
        return z ^ (z >> 31);
    }

    private static int House(WorldKey world, ulong entity, Ticks era) =>
        (int)(Randomness.Draw(world, entity, era, PurposeTag.AppearanceHouse) % FamilyBodyBuilder.HouseSeeds);

    /// <summary>
    /// Chooses a bounded structural variant index in <c>[0, EffectiveVariantPool)</c> for a
    /// combinatorial <see cref="ComposedBody"/>, applying soft Voronoi district coherence and
    /// even/odd parcel anti-clumping so immediate neighbors along a block face avoid repeating
    /// the same <c>(Plan, Roof)</c> pair.
    /// </summary>
    public static int ComposedVariant(AppearanceFamily family, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(preset);
        if (family.Body?.Composed is not { } composed || !composed.HasVariation) return 0;

        int pool = composed.EffectiveVariantPool;
        if (pool <= 1) return 0;

        Span<(PlanForm Plan, ComposedRoof Roof)> forms = stackalloc (PlanForm, ComposedRoof)[pool];
        Span<int> weights = stackalloc int[pool];
        ulong familyHash = StableStringHash(family.Id);
        bool hasCoherence = preset.Coherence is { FamilyBias: > 0f }
            && facts.EastMetres != int.MinValue && facts.NorthMetres != int.MinValue;
        ulong district = hasCoherence
            ? DistrictOf(world, facts.EastMetres, facts.NorthMetres, preset.Coherence!.CellMetres)
            : 0UL;
        int boosted = hasCoherence
            ? Math.Min(64, 4 + Math.Max(1, (int)MathF.Round(preset.Coherence!.FamilyBias * 6f)))
            : 4;

        for (int v = 0; v < pool; v++)
        {
            ComposedBody resolved = composed.Resolve(v);
            forms[v] = (resolved.Plan, resolved.Roof);
            weights[v] = hasCoherence && (Mix(district ^ familyHash ^ ((ulong)(uint)v * 0x9E3779B97F4A7C15UL)) & 0x3FFUL) >= 620UL
                ? boosted
                : 4;
        }

        if (facts.Face != 0 && facts.ParcelFrontage > 0)
        {
            int parcel = facts.Offset / facts.ParcelFrontage;
            ulong faceSeed = Mix(Randomness.Draw(world, FaceSpace | facts.Face, new Ticks((ulong)facts.Side), PurposeTag.AppearanceHouse)
                ^ familyHash ^ 0x517CC1B727220A95UL);
            ulong SlotSeed(int p) => Mix(faceSeed ^ ((ulong)(uint)p * 0x9E3779B97F4A7C15UL));

            if ((parcel & 1) == 0)
            {
                return RankedVariant(SlotSeed(parcel), forms, weights, skipA: -1, skipB: -1);
            }

            int left = RankedVariant(SlotSeed(parcel - 1), forms, weights, skipA: -1, skipB: -1);
            int right = RankedVariant(SlotSeed(parcel + 1), forms, weights, skipA: -1, skipB: -1);
            return RankedVariant(SlotSeed(parcel), forms, weights, left, right);
        }

        ulong ownSeed = Mix(Randomness.Draw(world, facts.Id, Ticks.Zero, PurposeTag.AppearanceHouse) ^ familyHash ^ 0x517CC1B727220A95UL);
        return RankedVariant(ownSeed, forms, weights, skipA: -1, skipB: -1);
    }

    private static int RankedVariant(ulong seed, ReadOnlySpan<(PlanForm Plan, ComposedRoof Roof)> forms,
        ReadOnlySpan<int> weights, int skipA, int skipB)
    {
        int best = -1, fallbackNonLeft = -1, first = 0;
        ulong bestScore = ulong.MaxValue, nonLeftScore = ulong.MaxValue, firstScore = ulong.MaxValue;
        for (int v = 0; v < forms.Length; v++)
        {
            int tickets = weights[v];
            ulong score = ulong.MaxValue;
            for (int ticket = 0; ticket < tickets; ticket++)
            {
                score = Math.Min(score, Mix(seed ^ ((ulong)v << 32) ^ (ulong)ticket));
            }

            if (score < firstScore) (first, firstScore) = (v, score);
            bool matchesA = skipA >= 0 && forms[v] == forms[skipA];
            bool matchesB = skipB >= 0 && forms[v] == forms[skipB];
            if (!matchesA && score < nonLeftScore) (fallbackNonLeft, nonLeftScore) = (v, score);
            if (matchesA || matchesB) continue;
            if (score < bestScore) (best, bestScore) = (v, score);
        }

        return best >= 0 ? best : fallbackNonLeft >= 0 ? fallbackNonLeft : first;
    }

    /// <summary>
    /// Chooses a body's paint scheme by a weighted draw on the Building's own id, so each house in an
    /// attached run is painted on its own.
    /// </summary>
    /// <returns>The scheme's index in <see cref="AppearanceFamily.Paints"/>, or -1 where the family has none.</returns>
    public static int Paint(AppearanceFamily family, WorldKey world, ulong building) => Paint(family, world, building, Ticks.Zero);

    /// <summary>
    /// Chooses a body's paint scheme, shared by a run of copies, with even/odd neighbor avoidance
    /// inside attached terraces so adjacent rowhouses never share identical paint, and optional
    /// spatial district coherence weighting.
    /// </summary>
    public static int Paint(AppearanceFamily family, StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(preset);
        if (family.Paints is not { Length: > 0 } schemes) return -1;

        HouseRun run = RunOf(preset, world, facts);
        if (run.Share == RunShare.Copies)
        {
            return PaintWeighted(schemes, preset, world, run.Entity, run.Era, facts);
        }

        if (schemes.Length >= 2 && IsTerraceFamily(family, preset, facts) && TerraceOf(preset, world, facts) is { } terrace)
        {
            return TerraceHousePaint(schemes, preset, world, terrace, facts);
        }

        return PaintWeighted(schemes, preset, world, facts.Id, Ticks.Zero, facts);
    }

    private static bool IsTerraceFamily(AppearanceFamily family, StylePreset preset, in BuildingFacts facts) =>
        family.Body?.Terrace is not null
        || (family.Body?.Composed is { Plan: PlanForm.Block or PlanForm.BayProjection, GroundShops: false }
            && facts.FrontageMetres <= 12
            && Array.IndexOf(preset.Attached, facts.Pattern) >= 0);

    private static int TerraceHousePaint(PaintScheme[] schemes, StylePreset preset, WorldKey world, Terrace terrace, in BuildingFacts facts)
    {
        ulong baseSeed = Randomness.Draw(world, terrace.Entity, terrace.Era, PurposeTag.AppearancePaint);
        ulong SlotSeed(int index) => Mix(baseSeed ^ ((ulong)(uint)index * 0x9E3779B97F4A7C15UL));

        if (terrace.Index % 2 == 0)
        {
            return RankedPaint(schemes, preset, world, facts, SlotSeed(terrace.Index), skipA: -1, skipB: -1);
        }

        int left = RankedPaint(schemes, preset, world, facts, SlotSeed(terrace.Index - 1), skipA: -1, skipB: -1);
        int right = terrace.Index + 1 < terrace.Houses
            ? RankedPaint(schemes, preset, world, facts, SlotSeed(terrace.Index + 1), skipA: -1, skipB: -1)
            : -1;
        return RankedPaint(schemes, preset, world, facts, SlotSeed(terrace.Index), left, right);
    }

    private static int RankedPaint(PaintScheme[] schemes, StylePreset preset, WorldKey world, in BuildingFacts facts,
        ulong seed, int skipA, int skipB)
    {
        int best = -1, fallbackNonLeft = -1, first = 0;
        ulong bestScore = ulong.MaxValue, nonLeftScore = ulong.MaxValue, firstScore = ulong.MaxValue;
        for (int i = 0; i < schemes.Length; i++)
        {
            int tickets = EffectivePaintWeight(schemes[i], i, preset, world, facts);
            ulong score = ulong.MaxValue;
            for (int ticket = 0; ticket < tickets; ticket++)
            {
                score = Math.Min(score, Mix(seed ^ ((ulong)i << 32) ^ (ulong)ticket));
            }

            if (score < firstScore) (first, firstScore) = (i, score);
            if (i != skipA && score < nonLeftScore) (fallbackNonLeft, nonLeftScore) = (i, score);
            if (i == skipA || i == skipB) continue;
            if (score < bestScore) (best, bestScore) = (i, score);
        }

        return best >= 0 ? best : fallbackNonLeft >= 0 ? fallbackNonLeft : first;
    }

    private static int PaintWeighted(PaintScheme[] schemes, StylePreset preset, WorldKey world, ulong entity, Ticks era, in BuildingFacts facts)
    {
        if (preset.Coherence is not { PaletteBias: > 0f })
        {
            long rawTotal = 0;
            foreach (PaintScheme scheme in schemes) rawTotal += scheme.Weight;
            long rawAt = (long)(Randomness.Draw(world, entity, era, PurposeTag.AppearancePaint) % (ulong)rawTotal);
            for (int i = 0; i < schemes.Length; i++)
            {
                rawAt -= schemes[i].Weight;
                if (rawAt < 0) return i;
            }

            return schemes.Length - 1;
        }

        long total = 0;
        for (int i = 0; i < schemes.Length; i++) total += EffectivePaintWeight(schemes[i], i, preset, world, facts);
        long at = (long)(Randomness.Draw(world, entity, era, PurposeTag.AppearancePaint) % (ulong)total);
        for (int i = 0; i < schemes.Length; i++)
        {
            at -= EffectivePaintWeight(schemes[i], i, preset, world, facts);
            if (at < 0) return i;
        }

        return schemes.Length - 1;
    }

    private static int Paint(AppearanceFamily family, WorldKey world, ulong entity, Ticks era)
    {
        ArgumentNullException.ThrowIfNull(family);
        if (family.Paints is not { Length: > 0 } schemes) return -1;

        long total = 0;
        foreach (PaintScheme scheme in schemes) total += scheme.Weight;
        long at = (long)(Randomness.Draw(world, entity, era, PurposeTag.AppearancePaint) % (ulong)total);
        for (int i = 0; i < schemes.Length; i++)
        {
            at -= schemes[i].Weight;
            if (at < 0) return i;
        }

        return schemes.Length - 1;
    }

    /// <summary>
    /// The entity and Tick coordinates of a Building's draw. An attached Building draws on its block
    /// face and era, a house in a matched run or a run of copies on its run, and any other on its own id.
    /// </summary>
    /// <remarks>Face and run keys carry the top bit, so they never meet a Building id.</remarks>
    private static (ulong Entity, Ticks Era) SeedOf(StylePreset preset, WorldKey world, in BuildingFacts facts)
    {
        if (facts.Face != 0 && Array.IndexOf(preset.Attached, facts.Pattern) >= 0)
        {
            return (FaceSpace | facts.Face, EraOf(preset, facts));
        }

        HouseRun run = RunOf(preset, world, facts);
        return run.Share == RunShare.Alone ? (facts.Id, Ticks.Zero) : (run.Entity, run.Era);
    }

    private static Ticks EraOf(StylePreset preset, in BuildingFacts facts)
    {
        ulong era = (ulong)(facts.RaisedDay / preset.EraDays);
        return new Ticks((era * 4) + (ulong)facts.Side);
    }
}
