using Q16 = Borough.Core.Arithmetic.Fixed;
using System;
using System.Collections.Generic;
using System.Linq;
using Borough.Appearance;
using Borough.Core.Entities;
using Borough.Core.Space;
using Godot;

namespace Borough.Shell;

/// <summary>
/// Draws a Building whose Appearance Family has a body as that body, generated at the Building's
/// own size, in place of its massing. <c>ui family-bodies on|off [NEAR]</c>.
/// </summary>
/// <remarks>
/// Bodies sharing a mesh share an <see cref="InstanceLayer"/>, batched by chunk. A chunk within the
/// near band draws near bodies. Mid-rise and tower families draw simplified bodies beyond it, with
/// a per-Building cross-fade at the edge; low-rise families retain their chunk-switched massing boxes.
/// A Tower's podium and shaft are one body over the whole site; any other Building that draws as
/// several massing wings keeps its massing.
/// </remarks>
public partial class Main
{
    /// <summary>
    /// The parts a library's materials are matched to, by name or by name-and-hyphen prefix. A more
    /// specific name stands before the name it extends, so <c>wall-end</c> never resolves as
    /// <c>wall</c>.
    /// </summary>
    private static readonly string[] BodyParts =
    [
        "wall-end", "wall", "trim", "roof-new", "roof", "membrane", "glass", "door", "frame", "metal",
        "plinth", "storefront", "sign", "awning", "solar", "spandrel", "reveal", "paving", "planter",
        "tree", "band", "accent", "canopy", "lobby", "court", "sedum", "plant",
    ];

    private static readonly string[] RoofParts = ["roof-new", "roof", "membrane"];

    /// <summary>
    /// The parts a far box takes its wall colour from, the most wall-like first. A tower shaft has
    /// no wall part at all — its facade is spandrels and fins — so a body without one is painted in
    /// the surface that stands for it rather than in a default grey.
    /// </summary>
    private static readonly string[] WallParts = ["wall", "spandrel", "trim", "wall-end"];

    private readonly Dictionary<ulong, PlacedBody> _placedBodies = [];
    private readonly Dictionary<ulong, BodyNeighbours> _bodyNeighbours = [];
    private readonly Dictionary<BodyKey, BodyShape> _familyBodyMeshes = [];
    private readonly Dictionary<(ArrayMesh Mesh, bool Abandoned), InstanceLayer> _bodyLayers = [];

    /// <summary>The body layers that take a side of the cross-fade; see <see cref="BodyLayer"/>.</summary>
    private readonly HashSet<InstanceLayer> _fadingBodyLayers = [];
    private readonly Dictionary<string, Dictionary<string, Material>> _bodyLibraries = [];
    private readonly Dictionary<string, Material> _libraryMaterials = [];
    private readonly Dictionary<(string Texture, int Slot), Material> _libraryPaletteMaterials = [];
    private readonly Dictionary<(BaseMaterial3D Source, int Slot), Material> _kitPaletteMaterials = [];
    private readonly Dictionary<(Material? Source, bool IsLobby, int Slot, bool VertexTint), Material> _glassMaterials = [];
    private readonly Dictionary<(string FamilyId, string Variant, string Mode), Material> _farWindowMaterials = [];
    private readonly Dictionary<Material, (Material Painted, float Mean)> _paintedMaterials = [];
    private readonly Dictionary<Material, Color> _meanColours = [];
    private readonly HashSet<Vector2I> _nearChunks = [];
    private readonly List<ulong> _bodyLayerIds = [];
    private StylePreset? _palettePreset;
    private BodyPaletteTable? _paletteTable;
    private ImageTexture? _paletteTexture;
    private Dictionary<(int East, int North), List<int>>? _footprints;
    private StandardMaterial3D? _missingBodyPart;
    private bool _familyBodies;
    private bool _reportFamilyBodies;
    private float _bodyNearMetres = BodyNearMetres;

    /// <summary>How far an abandoned body's own materials give way to <see cref="Derelict"/>.</summary>
    private const float DerelictBodyShare = 0.75f;

    /// <summary>PROVISIONAL reach of the body band, from the camera to the nearest point of a chunk.</summary>
    private const float BodyNearMetres = 500f;

    /// <summary>The side of the square, in Tiles, that <see cref="Footprints"/> files Buildings under.</summary>
    private const int FootprintSquareTiles = 64;

    /// <summary>
    /// A Tower Lot's own plan, in the frame the body builder takes, so frontage runs along the Street.
    /// </summary>
    private readonly record struct TowerSite(int Storeys, int PodiumStoreys, float ShaftFrontage, float ShaftDepth);

    /// <summary>Where a body probed for side neighbours, and the Buildings it found there; 0 is none.</summary>
    private readonly record struct BodyNeighbours(int Slot, Vector3 LeftProbe, Vector3 RightProbe, ulong LeftId, ulong RightId);

    /// <summary>A generated body, its unpainted baseline far-box wall/roof parts, and its street doors.</summary>
    private sealed record BodyShape(
        ArrayMesh Mesh,
        Color Wall,
        Color Roof,
        string? WallPart,
        bool WallPaintable,
        string? RoofPart,
        bool RoofPaintable,
        FamilyBody Body,
        IReadOnlyList<FamilyDoor> Doors,
        IReadOnlyList<BodySocket> Sockets);

    private readonly record struct PlacedBody(
        ulong Id,
        InstanceLayer NearLayer,
        BodyShape NearShape,
        InstanceLayer? FarLayer,
        BodyShape? FarShape,
        Transform3D At,
        int PaletteRow,
        BodyKindTag KindTag,
        Color Wall,
        Color Roof);

    /// <summary>
    /// Geometry-only key for a generated mesh, in centimetres where it is a length. Paint schemes live
    /// in the shared <see cref="BodyPaletteTable"/> texture and <c>INSTANCE_CUSTOM.r</c>, so buildings
    /// differing only in paint share one <see cref="ArrayMesh"/> and <see cref="InstanceLayer"/>.
    /// </summary>
    private readonly record struct BodyKey(
        string Family, int Frontage, int Depth, int Storeys, AttachedSides Attached, int House, int Pitch,
        int PodiumStoreys, int ShaftFrontage, int ShaftDepth, bool Ring, TerracePlace Terrace, bool Corner, MansionGrounds Grounds,
        FamilyBodyDetail Detail, int VariantIndex = 0);

    /// <summary>Everything a Building's body is placed from, read from the World.</summary>
    private readonly record struct BodyRequest(
        Massing One, AppearanceFamily Family, FamilyBody Body, float Frontage, float Depth, int Storeys,
        AttachedSides Attached, int Paint, int House, int Pitch, float Turn, BodyNeighbours Neighbours, TowerSite? Site, Vector3 Origin, bool Ring,
        TerracePlace Terrace, bool Corner, MansionGrounds Grounds, BodyKindTag KindTag, int VariantIndex = 0)
    {
        public BodyKey Key(FamilyBodyDetail detail) => new(Family.Id, Mathf.RoundToInt(Frontage * 100f),
            Mathf.RoundToInt(Depth * 100f), Storeys, Attached, House, Pitch, Site?.PodiumStoreys ?? 0,
            Mathf.RoundToInt((Site?.ShaftFrontage ?? 0f) * 100f),
            Mathf.RoundToInt((Site?.ShaftDepth ?? 0f) * 100f), Ring,
            BodyGeometryKey.NormalizeTerrace(Body, Terrace), Corner, Grounds, detail, VariantIndex);
    }

    /// <summary><c>ui family-bodies on|off [NEAR]</c>; NEAR is the body band's reach in metres.</summary>
    private void FamilyBodyStudy(string[] words)
    {
        float near = BodyNearMetres;
        if (words.Length is < 2 or > 3 || words[1] is not ("on" or "off")
            || (words.Length == 3 && (!float.TryParse(words[2], System.Globalization.CultureInfo.InvariantCulture, out near) || near < 0f)))
        {
            _refused = "family-bodies on|off [NEAR]";
            return;
        }

        _familyBodies = words[1] == "on";
        _bodiesButton?.SetPressedNoSignal(_familyBodies);
        _bodyNearMetres = near;
        _reportFamilyBodies = _familyBodies;
        _nearChunks.Clear();
        foreach (InstanceLayer layer in new[] { _buildings, _roofs, _hips, _pairedRoofs, _parapets })
        {
            layer.Multimesh.Near = _familyBodies ? NearChunk : null;
            layer.Multimesh.Repartition();
        }

        foreach (InstanceLayer layer in _bodyLayers.Values) layer.Multimesh.Repartition();

        // The fade's ring ends at the band's reach, so a new NEAR moves it.
        ApplyFarFade();
        _world.Changes!.Invalidate();
    }

    private void PlaceFamilyBodies()
    {
        foreach ((ulong id, PlacedBody placed) in _placedBodies)
        {
            placed.NearLayer.Multimesh.Replace(id, []);
            placed.FarLayer?.Multimesh.Replace(id, []);
        }
        _placedBodies.Clear();
        _bodyNeighbours.Clear();
        OverlayAbandonedBodies();
        if (!_familyBodies) return;

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        _footprints = Footprints();
        var requests = new List<BodyRequest>();
        for (int slot = 0; slot < _world.Buildings.Rows.SlotCount; slot++)
        {
            if (_world.Buildings.Rows.IsLive(slot) && RequestBody(slot) is { } request) requests.Add(request);
        }

        _footprints = null;
        BuildBodyMeshes(requests);
        foreach (BodyRequest request in requests) PlaceBody(request);

        GD.Print($"family_bodies\t{_placedBodies.Count}\t{_familyBodyMeshes.Count} meshes\t{_bodyLayers.Count} layers"
            + $"\t{System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
        _reportFamilyBodies = false;
    }

    /// <summary>
    /// Keeps the placed bodies through a pass that changed no geometry beyond the changed
    /// Buildings. Their bodies and their neighbours' are placed again; <see cref="Massings"/>
    /// retints the rest.
    /// </summary>
    private void RefreshFamilyBodies(ReadOnlySpan<int> changed)
    {
        OverlayAbandonedBodies();
        if (!_familyBodies) return;

        var changedIds = new HashSet<ulong>();
        var placed = new List<int>();
        foreach (int slot in changed)
        {
            if (_renderedBuildings.TryGetValue(slot, out (ulong Id, bool Drawn) old))
            {
                RemoveFamilyBody(old.Id);
                changedIds.Add(old.Id);
            }

            if (!_world.Buildings.Rows.IsLive(slot)) continue;
            ulong id = IdAt(slot);
            changedIds.Add(id);
            placed.Add(slot);
            PlaceFamilyBody(slot);
        }

        RefreshNeighbourBodies(changedIds, placed);
    }

    private void OverlayAbandonedBodies()
    {
        foreach (((ArrayMesh _, bool abandoned), InstanceLayer layer) in _bodyLayers)
        {
            if (abandoned) layer.MaterialOverlay = _washing == Wash.None ? DerelictBody(layer) : null;
        }
    }

    /// <returns><c>true</c> where a body stood and has been taken out.</returns>
    private bool RemoveFamilyBody(ulong id)
    {
        bool stood = _placedBodies.Remove(id, out PlacedBody placed);
        if (stood)
        {
            placed.NearLayer.Multimesh.Replace(id, []);
            placed.FarLayer?.Multimesh.Replace(id, []);
        }
        _bodyNeighbours.Remove(id);
        ClearBuildingSockets(id);
        return stood;
    }

    /// <returns><c>true</c> where the Building now draws as its family's body.</returns>
    private bool PlaceFamilyBody(int slot) => PlaceFamilyBody(slot, out _);

    /// <param name="geometry">
    /// Whether the body appeared, went, moved or changed shape — which is what the foliage
    /// exclusions and the vacant-Lot drawing key off. 🔴 A MID-RISE OR TOWER WRITES NO MASSING BOX,
    /// so <see cref="ReplaceBuilding"/> reports nothing about it and this is the only word the
    /// incremental pass gets that the ground under a Building has changed.
    /// </param>
    /// <returns><c>true</c> where the Building now draws as its family's body.</returns>
    private bool PlaceFamilyBody(int slot, out bool geometry)
    {
        ulong id = IdAt(slot);
        _placedBodies.TryGetValue(id, out PlacedBody before);
        RemoveFamilyBody(id);
        if (RequestBody(slot) is { } request) PlaceBody(request);
        _placedBodies.TryGetValue(id, out PlacedBody after);

        // One shape per BodyKey, so comparing the shapes compares the Building's size and form.
        geometry = before.At != after.At || before.NearShape != after.NearShape;
        return after.NearShape is not null;
    }

    private BodyRequest? RequestBody(int slot)
    {
        if (!_familyBodies) return null;
        if (FamilyOf(slot).Family is not { Body: { } body } family) return null;

        using IEnumerator<Massing> parts = Buildings(slot).GetEnumerator();
        if (!parts.MoveNext()) return null;
        Massing one = parts.Current;
        if (_exactBodies.ContainsKey(one.Id)) return null;

        // THE PODIUM IS MASSING 0 AND IT CARRIES THE WHOLE SITE, so a Tower's placement, frontage,
        // depth and facing come off the same box every other Building's do. Its height does not,
        // because a Tower's storeys are the Lot's and the podium box holds only the first few.
        Vector3 size = one.Body.Basis.Scale;
        float faceEast = (one.Reads.R * 2f) - 1f;
        float faceSouth = (one.Reads.G * 2f) - 1f;
        int lot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[slot]);
        bool alongA = LotGeometry.Front(_world, lot).Y != 0;
        float frontage = alongA ? size.X : size.Z;
        float depth = alongA ? size.Z : size.X;
        bool isTowerBody = body.Tower is not null || body.Composed is { Plan: PlanForm.PodiumTower };
        TowerSite? site = isTowerBody ? TowerSiteOf(slot, alongA) : null;
        if (body.Tower is not null && site is null) return null;
        Vector3 origin = one.Body.Origin;
        float turn = Mathf.Atan2(faceEast, faceSouth);
        bool ring = false;
        if (site is null && parts.MoveNext())
        {
            if ((body.Midrise is null && body.Composed is null) || RingOf(slot) is not { } footprint) return null;

            // Every outer face of a ring is a street face, so the ring is built facing south.
            ring = true;
            (origin, frontage, depth, turn) = (footprint.Centre, footprint.Wide, footprint.Deep,
                Mathf.Atan2(_world.Lots.AxisNorthQ16[lot], _world.Lots.AxisEastQ16[lot]));
        }

        int storeys = site?.Storeys ?? Mathf.Max(1, Mathf.RoundToInt(size.Y / StoreyMetres));
        AttachedSides attached = Attached(slot, origin, turn, frontage, out BodyNeighbours neighbours);
        if (Preset() is not { } preset || !BuildingFacts.TryOf(_world, _names, slot, out BuildingFacts facts)) return null;
        int paint = FamilyPicker.Paint(family, preset, _world.Key, facts);
        (int house, int pitch) = body.House is null ? (0, 0) : FamilyPicker.House(preset, _world.Key, facts);
        Terrace? run = FamilyPicker.FormRunOf(family, preset, _world.Key, facts);
        TerracePlace terrace = run is { } span
            ? new TerracePlace(FamilyPicker.TerracePitch(family, _world.Key, span), span.Index, span.Houses,
                body.Terrace is { Period: true } ? FamilyPicker.RunSeed(_world.Key, span) : 0)
            : default;
        if (body.Shop is not null || Dressed(body))
        {
            house = FamilyPicker.House(_world.Key, facts.Id);
            pitch = run is { } parade ? FamilyPicker.RunSeed(_world.Key, parade) : house;
        }

        MansionGrounds grounds = default;
        if (body.House is { } home && FamilyBodyBuilder.IsMansion(home.Variant))
        {
            house = pitch = FamilyPicker.House(_world.Key, facts.Id);
            grounds = facts.Units > 1 ? MansionGrounds.Apartments : MansionGrounds.OneHousehold;
        }

        int variantIndex = body.Composed is not null ? FamilyPicker.ComposedVariant(family, preset, _world.Key, facts) : 0;
        BodyKindTag kindTag = BodyInstanceData.KindTagOf(facts.Kind, body);
        return new BodyRequest(one, family, body, frontage, depth, storeys, attached, paint, house, pitch, turn, neighbours, site, origin, ring,
            terrace, (body.Shop is not null || body.Shopfront) && facts.Corner, grounds, kindTag, variantIndex);
    }

    private static bool ComposedFades(BodyRequest request) =>
        request.Body.Composed is { } c
        && (request.Ring
            || c.Plan is PlanForm.PerimeterRing or PlanForm.PodiumTower
            || (c.Plans is { } ps && ps.Contains(PlanForm.PerimeterRing)));

    private void PlaceBody(BodyRequest request)
    {
        Massing one = request.One;
        bool fades = request.Body.Midrise is not null || request.Body.Tower is not null || ComposedFades(request);
        BodyShape nearShape = BodyMesh(request, FamilyBodyDetail.Near);
        InstanceLayer nearLayer = BodyLayer(nearShape.Mesh, one.Abandoned, far: false, fades);
        var at = new Transform3D(new Basis(Vector3.Up, request.Turn), request.Origin with { Y = 0f });

        int paletteRow = UsesPalette(request.Family, request.Body)
            ? PaletteTable().RowOf(request.Family.Id, request.Paint)
            : -1;
        Color wall = ResolvePartColor(nearShape.Wall, nearShape.WallPart, nearShape.WallPaintable, request.Family, request.Paint);
        Color roof = ResolvePartColor(nearShape.Roof, nearShape.RoofPart, nearShape.RoofPaintable, request.Family, request.Paint);
        var placed = new PlacedBody(one.Id, nearLayer, nearShape, null, null, at, paletteRow, request.KindTag, wall, roof);
        Color custom = BodyCustom(one, placed);
        nearLayer.Multimesh.Replace(one.Id, [new InstanceValue(at, Colors.White, custom)]);

        BodyShape? farShape = null;
        InstanceLayer? farLayer = null;
        if (fades)
        {
            farShape = BodyMesh(request, FamilyBodyDetail.Far);
            farLayer = BodyLayer(farShape.Mesh, one.Abandoned, far: true, fades);
            farLayer.Multimesh.Replace(one.Id, [new InstanceValue(at, Colors.White, custom, Far: true)]);
        }

        _placedBodies[one.Id] = placed with { FarLayer = farLayer, FarShape = farShape };
        _bodyNeighbours[one.Id] = request.Neighbours;
        if (_reportFamilyBodies)
        {
            GD.Print($"family_body\t{request.Family.Id}\tbuilding {one.Id}\t{request.Frontage}x{request.Depth} m\t{request.Storeys} storeys"
                + $"\tattached {request.Attached}\tpaint {request.Paint}"
                + $"\ttile {Mathf.RoundToInt(one.Body.Origin.X / MetresPerTile)} {Mathf.RoundToInt(-one.Body.Origin.Z / MetresPerTile)}"
                + (request.Site is { } t ? $"\tpodium {t.PodiumStoreys}\tshaft {t.ShaftFrontage}x{t.ShaftDepth} m" : "")
                + $"\tfront {Mathf.RoundToInt(Mathf.Sin(request.Turn))} {Mathf.RoundToInt(-Mathf.Cos(request.Turn))}"
                + (request.Ring ? "\tring" : "")
                + (request.Body.Terrace is { } form ? $"\tterrace {form.Form} {request.Terrace.PitchDegrees}° house {request.Terrace.Index + 1} of {request.Terrace.Houses}" : "")
                + (request.Body.Shop is { } shop ? $"\tshop {FamilyBodyBuilder.Drawn(shop, request.Storeys)} {request.Terrace.PitchDegrees}° lot {request.Terrace.Index + 1} of {request.Terrace.Houses}{(request.Corner ? " corner" : "")}" : "")
                + (request.Body.Workshop is { } works ? $"\tworkshop {works.Form} {request.Terrace.PitchDegrees}° lot {request.Terrace.Index + 1} of {request.Terrace.Houses}" : "")
                + (request.Body.House is { Wide: true } home ? $"\thouse {home.Variant} {FamilyBodyBuilder.HousePitchDegrees(home.Variant, request.Pitch, request.Frontage, request.Depth, request.Storeys)}° draw {request.House}" : "")
                + (request.Body.House is { } estate && FamilyBodyBuilder.IsMansion(estate.Variant)
                    ? $"\tmansion {FamilyBodyBuilder.PlanMansion(estate.Variant, request.Frontage, request.Depth, request.Storeys, request.House, request.Grounds).Kind} {request.Grounds}"
                    : "")
                + (request.Body.Apartment is { } block ? $"\tapartment {block.Form} {request.Terrace.PitchDegrees}° lot {request.Terrace.Index + 1} of {request.Terrace.Houses}" : "")
                + (one.Abandoned ? "\tabandoned" : ""));
        }
    }

    /// <summary>
    /// A Tower Lot's own plan, read from the same <see cref="BuildingPlan.Tower"/> partition the
    /// Massings and the Lot's floor area come from.
    /// </summary>
    /// <returns><c>null</c> where the Lot is gone or its block raises no Tower.</returns>
    private TowerSite? TowerSiteOf(int slot, bool alongA)
    {
        LotTable lots = _world.Lots;
        if (!lots.Rows.TryResolve(_world.Buildings.Lot[slot], out int lot)
            || lots.PatternOf(lot) != BlockPattern.Tower) return null;

        int storeys = Mathf.Max(1, lots.Storeys[lot]);
        BuildingPlan.TowerForm form = BuildingPlan.Tower(
            lots.Footprint(lot).Wide, lots.Footprint(lot).Deep, storeys, lots.PodiumStoreys[lot]);
        float eastWest = form.ShaftWide * MetresPerTile, southNorth = form.ShaftDeep * MetresPerTile;
        return new TowerSite(storeys, form.PodiumStoreys,
            alongA ? eastWest : southNorth,
            alongA ? southNorth : eastWest);
    }

    /// <summary>A hollow Lot's whole footprint in metres, read from the same <see cref="BuildingPlan.Hollow"/> call its wings are.</summary>
    /// <returns><c>null</c> where the Lot is gone or its footprint is solid.</returns>
    private (Vector3 Centre, float Wide, float Deep)? RingOf(int slot)
    {
        LotTable lots = _world.Lots;
        if (!lots.Rows.TryResolve(_world.Buildings.Lot[slot], out int lot)) return null;
        int wide = lots.Footprint(lot).Wide, deep = lots.Footprint(lot).Deep;
        if (!BuildingPlan.Hollow(lots.PatternOf(lot), wide, deep, out _, out _)) return null;
        Vector3 centre = RectanglePoint(lots.Footprint(lot), wide * .5f, 0f, deep * .5f);
        return (centre, wide * MetresPerTile, deep * MetresPerTile);
    }

    /// <summary>
    /// A body's per-instance <c>INSTANCE_CUSTOM</c> data: overlay colour during a wash, or packed
    /// <c>(PaletteRow, Occupancy, Wear/Derelict, KindAndHash)</c> during normal rendering.
    /// </summary>
    private Color BodyCustom(Massing one, PlacedBody placed)
    {
        if (_washing != Wash.None) return BuildingWash ? one.Paint with { A = 1f } : Colors.White;
        System.Numerics.Vector4 packed = BodyInstanceData.Pack(
            placed.PaletteRow, one.Reads.B, one.Abandoned, 0f, one.Id, placed.KindTag);
        return new Color(packed.X, packed.Y, packed.Z, packed.W);
    }

    /// <summary>
    /// The colour a bodied Building's far box is drawn in: the family's own material under no wash,
    /// greyed as its body is when abandoned.
    /// </summary>
    private Color FarPaint(Massing one, Color family, Color massing)
    {
        if (_washing != Wash.None) return massing;
        return one.Abandoned ? family.Lerp(Derelict.SrgbToLinear(), DerelictBodyShare) : family;
    }


    /// <summary>
    /// Harmonizes a bodied Building's far-band roof colour so flat bitumen/membrane decks separate
    /// cleanly from asphalt road grey and pitched tile/slate roofs retain warm chromatic presence
    /// across the 500-1,000 m horizon.
    /// </summary>
    private Color FarRoofPaint(Massing one, Color family, FamilyBody body, Color massing)
    {
        if (_washing != Wash.None) return massing;
        Color c = family;
        bool pitched = FarPitchDegrees(body) > 0f;
        if (pitched)
        {
            // Keep warm clay/terracotta and crisp slate roofs legible at aerial distance.
            float lift = 1.08f;
            c = new Color(Mathf.Min(1f, c.R * lift), Mathf.Min(1f, c.G * lift), Mathf.Min(1f, c.B * lift), c.A);
        }
        else
        {
            // Lift dark asphalt-like flat membranes toward warm gravel-limestone so blocks read apart from roads.
            float lum = (0.2126f * c.R) + (0.7152f * c.G) + (0.0722f * c.B);
            if (lum < 0.14f)
            {
                Color gravel = new Color(0.41f, 0.39f, 0.36f).SrgbToLinear();
                c = c.Lerp(gravel, 0.52f);
            }
        }

        return one.Abandoned ? c.Lerp(Derelict.SrgbToLinear(), DerelictBodyShare) : c;
    }

    private static float FarPitchDegrees(FamilyBody body)
    {
        if (body.GableDegrees > 0f) return body.GableDegrees;
        if (body.Terrace is { Form: TerraceForm.Mansard }) return 32f;
        if (body.Apartment is { Form: ApartmentForm.Mansard }) return 30f;
        if (body.Shop is { } shop)
        {
            if (shop.Form == ShopForm.Mansard) return 32f;
            if (shop.PitchDegrees is { } sp) return (sp.Low + sp.High) * 0.5f;
        }

        if (body.House is { } house)
        {
            // Non-flat detached/wide/mansion house forms keep pitched far-band silhouettes beyond 500 m.
            if (house.Variant is not (HouseVariant.FlatSetback or HouseVariant.DeepFlat or HouseVariant.MansionMidCentury or HouseVariant.MansionCalifornia))
            {
                return 28f;
            }
        }

        if (body.Composed is { } comp)
        {
            if (comp.Roof is ComposedRoof.SideGable or ComposedRoof.FrontGable or ComposedRoof.Hipped or ComposedRoof.Mansard
                or ComposedRoof.HalfHip or ComposedRoof.Gambrel or ComposedRoof.Saltbox)
            {
                return comp.PitchDegrees > 0f ? comp.PitchDegrees : 28f;
            }
        }

        return 0f;
    }

    /// <summary>
    /// A bodied Building's far box, roofed as its body is: a pitched or mansard family keeps a pitched cap
    /// (including detached houses, pitched shops and composed pitched forms) and a flat family wears its parapet.
    /// </summary>
    /// <remarks>
    /// ⚠ The cap sits on THIS box's top and not at its height above the ground. The two agree for
    /// a box standing on the ground and part company for a Tower's shaft, which starts at its
    /// podium's top.
    /// </remarks>
    private static Massing FarMassing(Massing one, FamilyBody body)
    {
        Vector3 plan = one.Body.Basis.Scale;
        Vector3 at = one.Body.Origin;
        Basis rotation = one.Body.Basis.Orthonormalized();
        float top = at.Y + (plan.Y * 0.5f);
        float pitch = FarPitchDegrees(body);
        if (pitch <= 0f)
        {
            if (body.ParapetMetres <= 0f) return one with { Cap = Cap.Flat };
            var tray = Basis.FromScale(new Vector3(plan.X + (CopingMetres * 2f), body.ParapetMetres, plan.Z + (CopingMetres * 2f)));
            return one with { Cap = Cap.Parapet, Roof = new Transform3D(rotation * tray, at with { Y = top + (body.ParapetMetres * 0.5f) }) };
        }

        if (one.Cap is Cap.Gable or Cap.Hip or Cap.PairedGable) return one;

        Cap cap = body.Apartment is { Form: ApartmentForm.Hipped or ApartmentForm.CentreGable or ApartmentForm.Mansard }
            || body.Terrace is { Form: TerraceForm.Mansard }
            || body.Shop is { Form: ShopForm.PantileHipped or ShopForm.TurretCorner or ShopForm.Mansard }
            || body.Composed is { Roof: ComposedRoof.Hipped or ComposedRoof.HalfHip or ComposedRoof.Mansard }
            ? Cap.Hip : Cap.Gable;
        float span = Mathf.Min(plan.X, plan.Z), ridge = Mathf.Max(plan.X, plan.Z);
        float rise = RoofHeight(cap, Mathf.Tan(Mathf.DegToRad(pitch)) * span * 0.5f);
        Basis capped = CapBasis(cap, plan.X > plan.Z, span, ridge, rise);
        return one with { Cap = cap, Roof = new Transform3D(rotation * capped, at with { Y = top + (rise * 0.5f) }) };
    }

    /// <param name="fades">
    /// Whether the family draws a far body, so this layer takes one side of the cross-fade. A
    /// low-rise body has no far form and draws across the whole band, well past the ring.
    /// </param>
    private InstanceLayer BodyLayer(ArrayMesh mesh, bool abandoned, bool far, bool fades)
    {
        if (_bodyLayers.TryGetValue((mesh, abandoned), out InstanceLayer? found)) return found;

        var layer = new InstanceLayer();
        layer.Multimesh.Mesh = mesh;
        layer.Multimesh.UseCustomData = true;
        layer.Multimesh.NearOnly = !far;
        if (fades) _fadingBodyLayers.Add(layer);
        BodyResidency(layer);
        layer.MaterialOverride = BodyWash(layer);
        if (abandoned && _washing == Wash.None) layer.MaterialOverlay = DerelictBody(layer);
        AddChild(layer);
        _bodyLayers[(mesh, abandoned)] = layer;
        return layer;
    }

    /// <summary>Whether a chunk lies within the body band of the camera, with 15% hysteresis.</summary>
    private bool NearChunk(Vector2I key)
    {
        float size = InstanceLayer.ChunkMetres;
        Vector3 eye = _camera.GlobalPosition;
        var nearest = new Vector3(
            Mathf.Clamp(eye.X, key.X * size, (key.X + 1) * size), 0f, Mathf.Clamp(eye.Z, key.Y * size, (key.Y + 1) * size));
        float reach = _bodyNearMetres * (_nearChunks.Contains(key) ? 1.15f : 1f);
        bool near = eye.DistanceSquaredTo(nearest) <= reach * reach;
        if (near) _nearChunks.Add(key);
        else _nearChunks.Remove(key);
        return near;
    }

    /// <summary>
    /// The side walls another Building's footprint touches, found half a metre outside the middle of
    /// each wall. Left and right are as seen from the street, the body's +Z.
    /// </summary>
    private AttachedSides Attached(int slot, Vector3 centre, float turn, float frontage, out BodyNeighbours neighbours)
    {
        var right = new Vector3(Mathf.Cos(turn), 0f, -Mathf.Sin(turn));
        float reach = (frontage / 2f) + .5f;
        int lot = _world.Lots.Rows.Resolve(_world.Buildings.Lot[slot]);
        Vector3 axis = RectangleBasis(_world.Lots.Footprint(lot)).X;
        bool alongA = Mathf.Abs(right.Dot(axis)) > .5f;
        Vector3 leftProbe = centre - (right * reach), rightProbe = centre + (right * reach);
        int left = Covering(slot, leftProbe), rightSide = Covering(slot, rightProbe);
        AttachedSides attached = AttachedSides.None;
        if (left >= 0) attached |= AttachedSides.Left | (Crosswise(slot, left, alongA) ? AttachedSides.LeftCrosswise : 0);
        if (rightSide >= 0) attached |= AttachedSides.Right | (Crosswise(slot, rightSide, alongA) ? AttachedSides.RightCrosswise : 0);
        neighbours = new BodyNeighbours(slot, leftProbe, rightProbe, IdAt(left), IdAt(rightSide));
        return attached;
    }

    /// <summary>
    /// Re-places each body whose side wall touched a changed Building, or now falls inside a placed
    /// one. A removed Building's Lot may already be freed, so the body's remembered neighbour ids
    /// find the walls it leaves bare.
    /// </summary>
    private void RefreshNeighbourBodies(HashSet<ulong> changed, List<int> placed)
    {
        var stale = new List<(ulong Id, int Slot)>();
        foreach ((ulong id, BodyNeighbours seen) in _bodyNeighbours)
        {
            if (changed.Contains(id)) continue;
            if (changed.Contains(seen.LeftId) || changed.Contains(seen.RightId)
                || placed.Exists(slot => Covers(slot, seen.LeftProbe) || Covers(slot, seen.RightProbe)))
            {
                stale.Add((id, seen.Slot));
            }
        }

        foreach ((ulong id, int slot) in stale)
        {
            // By the remembered id as well as by the slot's, so a body outlives neither.
            RemoveFamilyBody(id);
            PlaceFamilyBody(slot);
            PlaceFrontYard(slot);
        }
    }

    private ulong IdAt(int slot) => slot >= 0 ? _world.Buildings.Rows.IdAt(slot) : 0;

    /// <summary>Whether the neighbour's footprint spans a different stretch of this Building's depth.</summary>
    private bool Crosswise(int slot, int neighbour, bool alongA)
    {
        LotTable lots = _world.Lots;
        if (!lots.Rows.TryResolve(_world.Buildings.Lot[slot], out int own)
            || !lots.Rows.TryResolve(_world.Buildings.Lot[neighbour], out int other)) return false;
        return !LotGeometry.SameDepth(lots.Footprint(own), lots.Footprint(other), alongA);
    }

    /// <returns>The Building slot whose footprint covers the point, or -1.</returns>
    private int Covering(int slot, Vector3 point)
    {
        if (_footprints is not null)
        {
            float square = MetresPerTile * FootprintSquareTiles;
            if (!_footprints.TryGetValue((Mathf.FloorToInt(point.X / square), Mathf.FloorToInt(-point.Z / square)), out List<int>? near)) return -1;
            foreach (int other in near)
            {
                if (other != slot && Covers(other, point)) return other;
            }

            return -1;
        }

        BuildingTable table = _world.Buildings;
        for (int other = 0; other < table.Rows.SlotCount; other++)
        {
            if (other != slot && table.Rows.IsLive(other) && Covers(other, point)) return other;
        }

        return -1;
    }

    /// <summary>
    /// The live Building slots whose footprint overlaps each square of <see cref="FootprintSquareTiles"/>,
    /// in slot order, for a whole-city placement pass.
    /// </summary>
    private Dictionary<(int East, int North), List<int>> Footprints()
    {
        var squares = new Dictionary<(int East, int North), List<int>>();
        LotTable lots = _world.Lots;
        BuildingTable table = _world.Buildings;
        for (int slot = 0; slot < table.Rows.SlotCount; slot++)
        {
            if (!table.Rows.IsLive(slot) || !lots.Rows.TryResolve(table.Lot[slot], out int lot)) continue;
            var range = LotGeometry.Buckets(lots.Footprint(lot), FootprintSquareTiles);
            for (int east = range.FirstEast; east <= range.LastEast; east++)
            {
                for (int north = range.FirstNorth; north <= range.LastNorth; north++)
                {
                    if (!squares.TryGetValue((east, north), out List<int>? square)) squares[(east, north)] = square = [];
                    square.Add(slot);
                }
            }
        }

        return squares;
    }

    private bool Covers(int building, Vector3 point)
    {
        LotTable lots = _world.Lots;
        if (!lots.Rows.TryResolve(_world.Buildings.Lot[building], out int lot)) return false;
        float east = point.X / MetresPerTile, north = -point.Z / MetresPerTile;
        return lots.Footprint(lot).Contains(Mathf.RoundToInt(east * Q16.One), Mathf.RoundToInt(north * Q16.One));
    }

    /// <summary>Generates the surfaces of every body the requests need and no mesh yet holds, across worker threads.</summary>
    private void BuildBodyMeshes(List<BodyRequest> requests)
    {
        Build(FamilyBodyDetail.Near, requests);
        long farStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int farMeshes = Build(FamilyBodyDetail.Far,
            requests.Where(request => request.Body.Midrise is not null || request.Body.Tower is not null || ComposedFades(request)));
        GD.Print($"far_body_meshes\t{farMeshes}\t{System.Diagnostics.Stopwatch.GetElapsedTime(farStart).TotalMilliseconds:F1} ms");

        int Build(FamilyBodyDetail detail, IEnumerable<BodyRequest> source)
        {
            var missing = new List<BodyRequest>();
            var seen = new HashSet<BodyKey>();
            foreach (BodyRequest request in source)
            {
                BodyKey key = request.Key(detail);
                if (!_familyBodyMeshes.ContainsKey(key) && seen.Add(key)) missing.Add(request);
            }

            var surfaces = new (List<BodySurface>, IReadOnlyList<FamilyDoor>, IReadOnlyList<BodySocket>)[missing.Count];
            System.Threading.Tasks.Parallel.For(0, missing.Count,
                i => surfaces[i] = BodySurfaces(missing[i], detail));
            for (int i = 0; i < missing.Count; i++) BodyMesh(missing[i], detail, surfaces[i]);
            return missing.Count;
        }
    }

    private readonly record struct BodySurface(string Part, Godot.Collections.Array Arrays, int VertexCount);

    /// <summary>A body's surfaces with tangents and no colour. Touches no scene or rendering server, so any thread may call it.</summary>
    private static (List<BodySurface> Surfaces, IReadOnlyList<FamilyDoor> Doors, IReadOnlyList<BodySocket> Sockets) BodySurfaces(BodyRequest request, FamilyBodyDetail detail)
    {
        var surfaces = new List<BodySurface>();
        TerracePlace normalizedTerrace = BodyGeometryKey.NormalizeTerrace(request.Body, request.Terrace);
        FamilyBodyMesh built = request switch
        {
            { Body.Composed: not null } => FamilyBodyBuilder.BuildComposed(request.Body, request.Frontage, request.Depth,
                request.Storeys, request.Attached, request.Corner, request.Ring, normalizedTerrace, detail, request.VariantIndex),
            { Site: { } tower } => FamilyBodyBuilder.BuildTower(request.Body, request.Frontage, request.Depth,
                request.Storeys, tower.PodiumStoreys, tower.ShaftFrontage, tower.ShaftDepth, detail),
            { Body.Midrise: not null } => FamilyBodyBuilder.BuildMidrise(request.Body, request.Frontage, request.Depth,
                request.Storeys, request.Ring, request.Attached, detail),
            { Body.House: not null } => FamilyBodyBuilder.BuildHouse(request.Body, request.Frontage, request.Depth,
                request.Storeys, request.House, request.Pitch, request.Grounds),
            { Body.Shop: not null } => FamilyBodyBuilder.BuildShop(request.Body, request.Frontage, request.Depth, request.Storeys,
                request.Attached, request.Corner, request.House, request.Pitch, normalizedTerrace),
            { Body.Workshop: { Form: not WorkshopForm.PanelShed } } => FamilyBodyBuilder.BuildWorkshop(request.Body, request.Frontage,
                request.Depth, request.Storeys, request.Attached, request.House, request.Pitch, normalizedTerrace),
            _ => FamilyBodyBuilder.Build(request.Body, request.Frontage, request.Depth, request.Storeys, request.Attached, normalizedTerrace),
        };
        foreach ((string part, ShellMesh source) in built.Parts)
        {
            var positions = new Vector3[source.VertexCount];
            var normals = new Vector3[source.VertexCount];
            var uvs = new Vector2[source.VertexCount];
            var uv2s = new Vector2[source.VertexCount];
            for (int i = 0; i < source.VertexCount; i++)
            {
                System.Numerics.Vector3 p = source.Positions[i], n = source.Normals[i];
                positions[i] = new Vector3(p.X, p.Y, p.Z);
                normals[i] = new Vector3(n.X, n.Y, n.Z);
                uvs[i] = new Vector2(source.Uvs[i].X, source.Uvs[i].Y);
                uv2s[i] = new Vector2(source.Uv2s[i].X, source.Uv2s[i].Y);
            }

            int[] indices = source.Indices.ToArray();
            if (part is "glass" or "lobby") PackGlassPaneCenters(positions, indices, uv2s);

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = positions;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            arrays[(int)Mesh.ArrayType.TexUV2] = uv2s;
            if (VertexPainted(request.Body))
            {
                var colors = new Color[source.VertexCount];
                for (int i = 0; i < colors.Length; i++)
                {
                    System.Numerics.Vector4 c = source.Colors[i];
                    colors[i] = new Color(c.X, c.Y, c.Z, c.W);
                }

                arrays[(int)Mesh.ArrayType.Color] = colors;
            }

            arrays[(int)Mesh.ArrayType.Index] = indices;
            var tool = new SurfaceTool();
            tool.CreateFromArrays(arrays);
            tool.GenerateTangents();
            surfaces.Add(new BodySurface(part, tool.CommitToArrays(), source.VertexCount));
        }

        return (surfaces, request.Ring ? [] : built.Doors, built.Sockets);
    }

    /// <summary>
    /// Groups connected glass triangles into individual window panes and stores each pane's
    /// constant <c>(horiz + 10000, centerY + 10000)</c> in <paramref name="uv2s"/> so
    /// <c>body-glass.gdshader</c> never splits a single window pane across a bay boundary.
    /// Continuous curtain-wall ribbons wider than 4.2 m or taller than 4.5 m keep <c>(0, 0)</c>
    /// so the shader subdivides them on its architectural bay rhythm.
    /// </summary>
    private static void PackGlassPaneCenters(Vector3[] positions, int[] indices, Vector2[] uv2s)
    {
        int triCount = indices.Length / 3;
        if (triCount == 0) return;

        var parent = new int[triCount];
        for (int t = 0; t < triCount; t++) parent[t] = t;

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            int ra = Find(a), rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }

        var firstTri = new Dictionary<(int X, int Y, int Z), int>(positions.Length);
        for (int t = 0; t < triCount; t++)
        {
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = positions[indices[(t * 3) + k]];
                var key = (Mathf.RoundToInt(p.X * 500f), Mathf.RoundToInt(p.Y * 500f), Mathf.RoundToInt(p.Z * 500f));
                if (firstTri.TryGetValue(key, out int other)) Union(t, other);
                else firstTri[key] = t;
            }
        }

        var bounds = new Dictionary<int, (Vector3 Min, Vector3 Max)>();
        for (int t = 0; t < triCount; t++)
        {
            int root = Find(t);
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = positions[indices[(t * 3) + k]];
                if (bounds.TryGetValue(root, out (Vector3 Min, Vector3 Max) b))
                {
                    bounds[root] = (
                        new Vector3(Mathf.Min(b.Min.X, p.X), Mathf.Min(b.Min.Y, p.Y), Mathf.Min(b.Min.Z, p.Z)),
                        new Vector3(Mathf.Max(b.Max.X, p.X), Mathf.Max(b.Max.Y, p.Y), Mathf.Max(b.Max.Z, p.Z)));
                }
                else
                {
                    bounds[root] = (p, p);
                }
            }
        }

        for (int t = 0; t < triCount; t++)
        {
            (Vector3 min, Vector3 max) = bounds[Find(t)];
            float dx = max.X - min.X, dy = max.Y - min.Y, dz = max.Z - min.Z;
            if (Mathf.Max(dx, dz) > 4.2f || dy > 4.5f) continue;

            float horiz = dx >= dz ? 0.5f * (min.X + max.X) : 0.5f * (min.Z + max.Z);
            float cy = 0.5f * (min.Y + max.Y);
            var encoded = new Vector2(horiz + 10000f, cy + 10000f);
            uv2s[indices[t * 3]] = encoded;
            uv2s[indices[(t * 3) + 1]] = encoded;
            uv2s[indices[(t * 3) + 2]] = encoded;
        }
    }


    private BodyShape BodyMesh(BodyRequest request, FamilyBodyDetail detail,
        (List<BodySurface> Surfaces, IReadOnlyList<FamilyDoor> Doors, IReadOnlyList<BodySocket> Sockets)? built = null)
    {
        BodyKey key = request.Key(detail);
        if (_familyBodyMeshes.TryGetValue(key, out BodyShape? cached)) return cached;

        (List<BodySurface> surfaces, IReadOnlyList<FamilyDoor> doors, IReadOnlyList<BodySocket> sockets) = built ?? BodySurfaces(request, detail);

        (AppearanceFamily family, FamilyBody body) = (request.Family, request.Body);
        Dictionary<string, Material> library = BodyLibrary(body.Library);
        var mesh = new ArrayMesh();
        bool usesPalette = UsesPalette(family, body);
        bool usesFarCells = detail == FamilyBodyDetail.Far && (body.Midrise is not null || body.Tower is not null);
        IReadOnlyDictionary<string, Color>? farPaints = usesFarCells
            ? FarPaintColors(body, library, scheme: null)
            : null;
        FamilyBodyFarFacade? farFacade = usesFarCells
            ? FamilyBodyBuilder.FarFacadeDescription(body)
            : null;
        FarWindowFactoryInput? farInput = farFacade is null
            ? null
            : new FarWindowFactoryInput(
                family.Id,
                farFacade.Variant,
                farPaints!,
                farFacade.Cells,
                usesPalette ? PaletteTexture() : null,
                usesPalette ? FarFrameSlot(family, body, farFacade.Variant) : -1,
                usesPalette && IsPartPaintable(body, "glass") ? BodyPalette.SlotOf("glass") : -1);
        var reads = new Dictionary<string, Color>();
        foreach ((string part, Godot.Collections.Array arrays, int vertexCount) in surfaces)
        {
            if (part == "far-facade" && farInput is not null)
            {
                Material farMaterial = CachedFarWindowMaterial(farInput);
                Vector2[] cellIds = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
                Dictionary<int, FamilyBodyFarCell> cells = farInput.CellTable.ToDictionary(cell => cell.Id);
                var colors = new Color[vertexCount];
                Color wallPaint = farInput.PaintSrgb.GetValueOrDefault("wall", new Color(.65f, .65f, .62f));
                for (int i = 0; i < colors.Length; i++)
                {
                    int cell = Mathf.RoundToInt(cellIds[i].X);
                    string paintPart = cells.GetValueOrDefault(cell)?.PaintPart ?? "wall";
                    colors[i] = farInput.PaintSrgb.GetValueOrDefault(paintPart, wallPaint).SrgbToLinear();
                    int slot = usesPalette && IsPartPaintable(body, paintPart) ? BodyPalette.SlotOf(paintPart) : -1;
                    cellIds[i] = new Vector2(cellIds[i].X, slot >= 0 ? slot + 1 : 0f);
                }

                arrays[(int)Mesh.ArrayType.TexUV2] = cellIds;
                arrays[(int)Mesh.ArrayType.Color] = colors;
                reads[part] = wallPaint.SrgbToLinear();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, farMaterial);
                continue;
            }

            if (VertexPainted(body))
            {
                HouseSurface(mesh, part, arrays, library, family.Id, reads);
                continue;
            }

            bool dressed = body.Materials.TryGetValue(part, out string? texture);
            Material material = dressed ? LibraryMaterial(texture!)
                : library.GetValueOrDefault(part) ?? MissingBodyPart;
            bool paintable = IsPartPaintable(body, part);
            reads[part] = MeanColour(material);

            int paletteSlot = usesPalette && paintable && AnySchemePaints(family.Paints!, part)
                ? BodyPalette.SlotOf(part)
                : -1;
            if (!dressed && part is "glass" or "lobby")
            {
                material = GlassMaterial(part, material, paletteSlot, vertexTint: false);
            }
            else if (paletteSlot >= 0)
            {
                if (dressed)
                {
                    material = LibraryPaletteMaterial(texture!, paletteSlot);
                }
                else if (material is BaseMaterial3D authored)
                {
                    material = KitPaletteMaterial(authored, paletteSlot);
                }
            }
            else if (dressed)
            {
                arrays[(int)Mesh.ArrayType.Color] = Enumerable.Repeat(new Color(1f, 1f, 1f, 0f), vertexCount).ToArray();
            }

            // Each side of the fade takes a copy of its material, because a far-window option and a
            // low-rise near body, which has no far form to cross-fade with, dress themselves from
            // the same library.
            bool bodied = body.Midrise is not null || body.Tower is not null || ComposedFades(request);
            material = detail == FamilyBodyDetail.Far ? FadeMaterial(material)
                : bodied ? FadingNear(material)
                : material;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }

        Color fallback = MeanColour(null);
        string? wallPart = WallParts.FirstOrDefault(reads.ContainsKey);
        string? roofPart = RoofParts.FirstOrDefault(reads.ContainsKey);
        Color wall = wallPart is not null ? reads[wallPart] : fallback;
        Color roof = roofPart is not null ? reads[roofPart] : fallback;
        FamilyBody resolvedBody = body.Composed is not null
            ? body with { Composed = body.Composed.Resolve(request.VariantIndex) }
            : body;
        var shape = new BodyShape(
            mesh,
            wall,
            roof,
            wallPart,
            wallPart is not null && !VertexPainted(body) && IsPartPaintable(body, wallPart),
            roofPart,
            roofPart is not null && !VertexPainted(body) && IsPartPaintable(body, roofPart),
            resolvedBody,
            doors,
            sockets);
        _familyBodyMeshes[key] = shape;
        return shape;
    }

    private static bool UsesPalette(AppearanceFamily family, FamilyBody body) =>
        family.Paints is { Length: > 0 } && !VertexPainted(body);

    private static bool AnySchemePaints(PaintScheme[] schemes, string part)
    {
        foreach (PaintScheme scheme in schemes)
        {
            if (scheme.Parts.ContainsKey(part)) return true;
        }

        return false;
    }

    private bool IsPartPaintable(FamilyBody body, string part) =>
        !body.Materials.TryGetValue(part, out string? texture) || _textureLibrary!.Paintable.Contains(texture);

    private static Color ResolvePartColor(Color baseline, string? part, bool paintable, AppearanceFamily family, int paint)
    {
        if (paintable && part is not null && paint >= 0 && family.Paints is { Length: > 0 } schemes
            && schemes[paint].Parts.TryGetValue(part, out Paint colour))
        {
            return Color.Color8(colour.R, colour.G, colour.B).SrgbToLinear();
        }

        return baseline;
    }

    private int FarFrameSlot(AppearanceFamily family, FamilyBody body, string variant)
    {
        string preferred = variant is "stepped-point" or "l" or "h" ? "frame" : "trim";
        if (IsPartPaintable(body, preferred) && AnySchemePaints(family.Paints!, preferred)) return BodyPalette.SlotOf(preferred);
        if (IsPartPaintable(body, "frame") && AnySchemePaints(family.Paints!, "frame")) return BodyPalette.SlotOf("frame");
        if (IsPartPaintable(body, "trim") && AnySchemePaints(family.Paints!, "trim")) return BodyPalette.SlotOf("trim");
        return -1;
    }

    private Material CachedFarWindowMaterial(FarWindowFactoryInput input)
    {
        var key = (input.FamilyId, input.BodyVariant, _farWindowName);
        if (_farWindowMaterials.TryGetValue(key, out Material? found)) return found;
        Material created = FadingFacade(FarWindowMaterial(input));
        if (created is ShaderMaterial farShader) RegisterBodyFarShader(farShader);
        _farWindowMaterials[key] = created;
        return created;
    }

    private BodyPaletteTable PaletteTable()
    {
        StylePreset preset = Preset()!;
        if (_paletteTable is not null && ReferenceEquals(_palettePreset, preset)) return _paletteTable;

        _palettePreset = preset;
        _paletteTable = BodyPaletteTable.Build(preset);
        var image = Image.CreateFromData(_paletteTable.Width, _paletteTable.Height, false, Image.Format.Rgba8, _paletteTable.Rgba);
        _paletteTexture = ImageTexture.CreateFromImage(image);
        _libraryPaletteMaterials.Clear();
        _kitPaletteMaterials.Clear();
        _glassMaterials.Clear();
        _farWindowMaterials.Clear();
        return _paletteTable;
    }

    private ImageTexture PaletteTexture()
    {
        PaletteTable();
        return _paletteTexture!;
    }

    private Material GlassMaterial(string part, Material? authored, int paletteSlot, bool vertexTint)
    {
        bool isLobby = part == "lobby";
        var key = (authored, isLobby, paletteSlot, vertexTint);
        if (_glassMaterials.TryGetValue(key, out Material? found)) return found;

        var shader = new ShaderMaterial
        {
            ResourceName = $"{authored?.ResourceName ?? part}-glass-{paletteSlot}",
            Shader = GD.Load<Shader>("res://body-glass.gdshader"),
        };
        if (authored is BaseMaterial3D baseMat)
        {
            shader.SetShaderParameter("albedo", baseMat.AlbedoColor);
            shader.SetShaderParameter("base_roughness", baseMat.Roughness);
            shader.SetShaderParameter("base_metallic", baseMat.Metallic);
            shader.SetShaderParameter("base_specular", baseMat.MetallicSpecular);
        }

        shader.SetShaderParameter("is_lobby", isLobby);
        shader.SetShaderParameter("tint_by_vertex_colour", vertexTint);
        if (paletteSlot >= 0)
        {
            shader.SetShaderParameter("palette_map", PaletteTexture());
            shader.SetShaderParameter("palette_slot", paletteSlot);
        }

        RegisterBodyGlassShader(shader);
        _glassMaterials[key] = shader;
        return shader;
    }

    private Material LibraryPaletteMaterial(string texture, int slot)
    {
        var key = (texture, slot);
        if (_libraryPaletteMaterials.TryGetValue(key, out Material? found)) return found;

        var copy = (ShaderMaterial)LibraryMaterial(texture).Duplicate();
        copy.ResourceName = $"{texture}-slot-{slot}";
        copy.SetShaderParameter("palette_map", PaletteTexture());
        copy.SetShaderParameter("palette_slot", slot);
        RegisterBodyWallShader(copy);
        _libraryPaletteMaterials[key] = copy;
        return copy;
    }

    private Material KitPaletteMaterial(BaseMaterial3D authored, int slot)
    {
        var key = (authored, slot);
        if (_kitPaletteMaterials.TryGetValue(key, out Material? found)) return found;

        ShaderMaterial shader;
        if (authored.AlbedoTexture is not null)
        {
            shader = new ShaderMaterial
            {
                ResourceName = $"{authored.ResourceName}-tex-slot-{slot}",
                Shader = GD.Load<Shader>("res://body-textured-kit.gdshader"),
            };
            shader.SetShaderParameter("albedo_map", authored.AlbedoTexture);
            if (authored.NormalTexture is not null)
            {
                shader.SetShaderParameter("normal_map", authored.NormalTexture);
                shader.SetShaderParameter("has_normal_map", true);
            }

            if (authored.RoughnessTexture is not null) shader.SetShaderParameter("roughness_map", authored.RoughnessTexture);
            shader.SetShaderParameter("base_albedo", authored.AlbedoColor);
            shader.SetShaderParameter("roughness_scale", authored.Roughness);
            shader.SetShaderParameter("metallic", authored.Metallic);
            shader.SetShaderParameter("specular", authored.MetallicSpecular);
            shader.SetShaderParameter("mean_luminance", MeanLuminance(authored.AlbedoTexture));
        }
        else
        {
            shader = Rebuilt(authored);
            shader.ResourceName = $"{authored.ResourceName}-slot-{slot}";
            shader.SetShaderParameter("tint_by_vertex_colour", false);
        }

        shader.SetShaderParameter("palette_map", PaletteTexture());
        shader.SetShaderParameter("palette_slot", slot);
        RegisterBodyWallShader(shader);
        _kitPaletteMaterials[key] = shader;
        return shader;
    }

    /// <summary>Whether a body draws its own dressed surfaces, as a workshop form other than the panel shed does.</summary>
    private static bool Dressed(FamilyBody body) => body.Workshop is { Form: not WorkshopForm.PanelShed };

    /// <summary>Whether a body's surfaces name their own textures and carry their paint in vertex colors.</summary>
    private static bool VertexPainted(FamilyBody body) =>
        body.House is not null || body.Shop is not null || Dressed(body) || body.Terrace is { Period: true };

    /// <summary>
    /// A house surface. Its part is <c>part@texture</c> for a library texture or a bare part for the
    /// authored model's own material, and each vertex carries its sRGB paint with 1 in alpha.
    /// </summary>
    private void HouseSurface(ArrayMesh mesh, string part, Godot.Collections.Array arrays,
        Dictionary<string, Material> library, string family, Dictionary<string, Color> reads)
    {
        int at = part.IndexOf('@', System.StringComparison.Ordinal);
        string name = at < 0 ? part : part[..at];
        Color[] colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
        Material material;
        Color? first = colors.Length > 0 && colors[0].A > .5f ? colors[0] : null;
        if (at >= 0)
        {
            material = LibraryMaterial(part[(at + 1)..]);
        }
        else if (name is "glass" or "lobby")
        {
            Material? authored = library.GetValueOrDefault(name);
            reads.TryAdd(name, first is { } glassPaint ? new Color(glassPaint.R, glassPaint.G, glassPaint.B).SrgbToLinear() : MeanColour(authored));
            material = GlassMaterial(name, authored, paletteSlot: -1, vertexTint: first is not null);
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
            return;
        }
        else
        {
            material = library.GetValueOrDefault(name) ?? MissingBodyPart;
            if (first is not null && material is BaseMaterial3D authored)
            {
                var tints = new Dictionary<Color, Color>();
                for (int i = 0; i < colors.Length; i++)
                {
                    Color srgb = colors[i];
                    if (srgb.A < .5f)
                    {
                        colors[i] = Colors.White;
                        continue;
                    }

                    if (!tints.TryGetValue(srgb, out Color tint))
                    {
                        var paint = new Paint((byte)Mathf.RoundToInt(srgb.R * 255f), (byte)Mathf.RoundToInt(srgb.G * 255f), (byte)Mathf.RoundToInt(srgb.B * 255f));
                        (material, tint) = Painted(authored, paint, family, name);
                        tints[srgb] = tint;
                    }

                    colors[i] = tint;
                }

                arrays[(int)Mesh.ArrayType.Color] = colors;
            }
        }

        reads.TryAdd(name, first is { } paint0 ? new Color(paint0.R, paint0.G, paint0.B).SrgbToLinear() : MeanColour(material));
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
    }

    private Dictionary<string, Color> FarPaintColors(FamilyBody body,
        Dictionary<string, Material> library, IReadOnlyDictionary<string, Paint>? scheme)
    {
        string[] parts = ["wall", "wall-end", "trim", "glass", "frame", "spandrel", "panel", "attic"];
        var colors = new Dictionary<string, Color>();
        foreach (string part in parts)
        {
            bool dressed = body.Materials.TryGetValue(part, out string? texture);
            bool present = dressed || library.ContainsKey(part) || (scheme?.ContainsKey(part) ?? false);
            if (!present) continue;
            Material material = dressed ? LibraryMaterial(texture!)
                : library.GetValueOrDefault(part) ?? MissingBodyPart;
            Color color = MeanColour(material).LinearToSrgb();
            bool paintable = !dressed || _textureLibrary!.Paintable.Contains(texture!);
            if (paintable && scheme is not null && scheme.TryGetValue(part, out Paint paint))
            {
                color = Color.Color8(paint.R, paint.G, paint.B);
            }

            colors[part] = color;
        }

        colors.TryAdd("wall", new Color(.65f, .65f, .62f));
        return colors;
    }

    /// <summary>
    /// What a part wears where its library holds no material for it. One material for every such
    /// part, so the fade's copies, the mean-colour cache and the kit check each hold one entry.
    /// </summary>
    /// <remarks>
    /// ⚠ <b>Double-sided, which is <c>body-kit.gdshader</c>'s own culling.</b> A shell-built
    /// fallback that kept Godot's default would make the fade's rebuild warn about a drift the
    /// shell itself wrote.
    /// </remarks>
    private StandardMaterial3D MissingBodyPart => _missingBodyPart ??= new StandardMaterial3D
    {
        ResourceName = "missing-body-part",
        AlbedoColor = new Color(.8f, .8f, .78f),
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>A material's mean albedo in linear light, its texture sampled on a 32 × 32 grid.</summary>
    private Color MeanColour(Material? material)
    {
        (Texture2D? albedo, Color tint) = material switch
        {
            BaseMaterial3D surface => (surface.AlbedoTexture, surface.AlbedoColor.SrgbToLinear()),
            ShaderMaterial shader => (shader.GetShaderParameter("albedo_map").As<Texture2D>(), Colors.White),
            _ => (null, new Color(0.6f, 0.6f, 0.58f)),
        };
        if (material is not (BaseMaterial3D or ShaderMaterial)) return tint;
        if (_meanColours.TryGetValue(material, out Color found)) return found;

        Color mean = Colors.White;
        if (albedo?.GetImage() is { } image)
        {
            if (image.IsCompressed()) image.Decompress();
            const int Grid = 32;
            float r = 0f, g = 0f, b = 0f;
            for (int y = 0; y < Grid; y++)
            {
                for (int x = 0; x < Grid; x++)
                {
                    Color texel = image.GetPixel(((2 * x) + 1) * image.GetWidth() / (2 * Grid), ((2 * y) + 1) * image.GetHeight() / (2 * Grid)).SrgbToLinear();
                    r += texel.R; g += texel.G; b += texel.B;
                }
            }

            mean = new Color(r / (Grid * Grid), g / (Grid * Grid), b / (Grid * Grid));
        }

        Color colour = new(tint.R * mean.R, tint.G * mean.G, tint.B * mean.B);
        _meanColours[material] = colour;
        return colour;
    }

    /// <summary>
    /// A copy of an authored material that takes its colour from the vertices, and the vertex colour
    /// that paints it. A photograph's mean linear luminance divides out, so the paint reads true.
    /// </summary>
    /// <remarks>Vertex colours stop at 1, so a paint brighter than its photograph's mean is clamped.</remarks>
    private (Material Painted, Color Tint) Painted(BaseMaterial3D authored, Paint paint, string family, string part)
    {
        if (!_paintedMaterials.TryGetValue(authored, out (Material Painted, float Mean) found))
        {
            var copy = (BaseMaterial3D)authored.Duplicate();
            copy.AlbedoColor = Colors.White;
            copy.VertexColorUseAsAlbedo = true;
            found = (copy, MeanLuminance(authored.AlbedoTexture));
            _paintedMaterials[authored] = found;
        }

        Color linear = Color.Color8(paint.R, paint.G, paint.B).SrgbToLinear();
        var tint = new Color(linear.R / found.Mean, linear.G / found.Mean, linear.B / found.Mean);
        if (tint.R > 1f || tint.G > 1f || tint.B > 1f)
        {
            GD.PushWarning($"family '{family}' paints {part} brighter than its photograph allows; the paint is clamped.");
            tint = new Color(Mathf.Min(tint.R, 1f), Mathf.Min(tint.G, 1f), Mathf.Min(tint.B, 1f));
        }

        return (found.Painted, tint);
    }

    /// <returns>The mean linear luminance of an albedo photograph, or 1 where there is none.</returns>
    private static float MeanLuminance(Texture2D? albedo)
    {
        if (albedo?.GetImage() is not { } image) return 1f;
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgb8);
        float sum = 0f;
        int count = 0;
        for (int y = 0; y < image.GetHeight(); y += 3)
        {
            for (int x = 0; x < image.GetWidth(); x += 3, count++)
            {
                Color c = image.GetPixel(x, y).SrgbToLinear();
                sum += (0.2126f * c.R) + (0.7152f * c.G) + (0.0722f * c.B);
            }
        }

        return sum / count;
    }

    /// <summary>
    /// A texture library entry's albedo, normal and roughness maps as one <c>library-body.gdshader</c>
    /// material. The part's vertex colour carries its paint.
    /// </summary>
    private Material LibraryMaterial(string texture)
    {
        if (_libraryMaterials.TryGetValue(texture, out Material? found)) return found;

        string stem = TextureLibraryDirectory + texture;
        var material = new ShaderMaterial { ResourceName = texture, Shader = GD.Load<Shader>("res://library-body.gdshader") };
        material.SetShaderParameter("albedo_map", GD.Load<Texture2D>(stem + "-albedo.jpg"));
        material.SetShaderParameter("normal_map", GD.Load<Texture2D>(stem + "-normal.jpg"));
        if (ResourceLoader.Exists(stem + "-roughness.jpg")) material.SetShaderParameter("roughness_map", GD.Load<Texture2D>(stem + "-roughness.jpg"));
        material.SetShaderParameter("mean_luminance", _textureLibrary!.MeanLuminance[texture]);
        RegisterBodyWallShader(material);

        _libraryMaterials[texture] = material;
        return material;
    }

    /// <summary>The materials of an authored model, by the part each one dresses.</summary>
    private Dictionary<string, Material> BodyLibrary(string library)
    {
        if (_bodyLibraries.TryGetValue(library, out Dictionary<string, Material>? found)) return found;

        var materials = new Dictionary<string, Material>();
        Node scene = GD.Load<PackedScene>($"res://assets/{library}.glb").Instantiate();
        foreach (MeshInstance3D instance in scene.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Prepend(scene as MeshInstance3D).OfType<MeshInstance3D>())
        {
            for (int surface = 0; surface < instance.Mesh.GetSurfaceCount(); surface++)
            {
                Material material = instance.Mesh.SurfaceGetMaterial(surface);
                string? part = BodyParts.FirstOrDefault(p => material.ResourceName == p || material.ResourceName.StartsWith(p + "-", System.StringComparison.Ordinal));
                if (part is not null) materials.TryAdd(part, material);
            }
        }

        scene.Free();
        _bodyLibraries[library] = materials;
        return materials;
    }
}
