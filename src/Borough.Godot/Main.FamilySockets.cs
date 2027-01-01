using System;
using System.Collections.Generic;
using System.Linq;
using Borough.Appearance;
using Borough.Core.Entities;
using Borough.Core.Space;
using Godot;

namespace Borough.Shell;

/// <summary>
/// Dresses near-band <see cref="BodySocket"/> attachment points emitted by <see cref="FamilyBodyBuilder"/>
/// with shared MultiMesh layers of Blender-authored detail kits (<c>scripts/art/building-details.py</c>):
/// rooftop life (HVAC chillers, plant screens, water tanks, skylights, solar banks, pergolas),
/// architectural facade details (entry canopies, porticos, live-occupancy shop awnings &amp; blade signs,
/// flowering window boxes), civic landmark accents (school cupolas, hospital helipads), and
/// multi-silhouette urban trees (columnar cypress, conifer, spreading canopy).
/// All layers stay strictly near-band (<c>NearOnly = true</c>) and move no simulation State Hash.
/// </summary>
public partial class Main
{
    private static readonly string[] SocketModules =
    [
        "hvac-chiller",
        "plant-screen",
        "water-tank",
        "skylight-ridge",
        "solar-bank",
        "roof-pergola",
        "entry-canopy-modern",
        "entry-portico",
        "shop-awning",
        "blade-sign",
        "window-box",
        "civic-cupola",
        "hospital-helipad",
        "tree-canopy",
        "porch-gable",
        "porch-veranda",
        "porch-modern-box",
        "stoop-steps",
        "dormer-gable",
        "dormer-shed",
        "chimney-brick-stack",
        "chimney-modern-flue",
        "bay-window-canted",
        "bay-window-box",
        "balcony-juliet",
        "balcony-cantilever",
    ];

    private static readonly string[] SocketPainted = ["canvas", "paint", "bloom"];

    private static readonly string[] TreeKitModules =
    [
        "tree-columnar",
        "tree-conifer",
        "tree-canopy",
    ];

    private static readonly Color[] AwningSwatches =
    [
        new Color(0.62f, 0.22f, 0.19f).SrgbToLinear(), // burgundy
        new Color(0.18f, 0.36f, 0.31f).SrgbToLinear(), // bottle green
        new Color(0.17f, 0.28f, 0.42f).SrgbToLinear(), // navy
        new Color(0.75f, 0.44f, 0.21f).SrgbToLinear(), // burnt ochre
        new Color(0.24f, 0.25f, 0.27f).SrgbToLinear(), // charcoal
        new Color(0.76f, 0.70f, 0.58f).SrgbToLinear(), // canvas cream
    ];

    private static readonly Color[] BloomSwatches =
    [
        new Color(0.84f, 0.28f, 0.38f).SrgbToLinear(), // geranium red-pink
        new Color(0.92f, 0.68f, 0.22f).SrgbToLinear(), // marigold
        new Color(0.72f, 0.44f, 0.78f).SrgbToLinear(), // lavender
        new Color(0.95f, 0.92f, 0.86f).SrgbToLinear(), // white petunia
        new Color(0.86f, 0.40f, 0.24f).SrgbToLinear(), // terracotta bloom
    ];

    private readonly InstanceLayer[] _socketLayers = new InstanceLayer[SocketModules.Length];
    private readonly List<InstanceValue>[] _socketEdits = [.. SocketModules.Select(_ => new List<InstanceValue>())];
    private readonly InstanceLayer[] _treeKitLayers = new InstanceLayer[TreeKitModules.Length];
    private readonly List<InstanceValue>[] _treeKitEdits = [.. TreeKitModules.Select(_ => new List<InstanceValue>())];
    private readonly HashSet<ulong> _socketPlacedIds = [];
    private bool _familySockets = true;

    private void CreateFamilySocketLayers()
    {
        if (SocketModules.Length != Enum.GetValues<BodySocketKind>().Length)
        {
            throw new InvalidOperationException($"SocketModules ({SocketModules.Length}) must match BodySocketKind count ({Enum.GetValues<BodySocketKind>().Length}).");
        }

        for (int i = 0; i < SocketModules.Length; i++)
        {
            _socketLayers[i] = Layer(Colors.White, Commit(Load($"building-details/{SocketModules[i]}", SocketPainted).Corners), perInstance: true);
            _socketLayers[i].Multimesh.NearOnly = true;
            BodyResidency(_socketLayers[i]);
        }

        for (int i = 0; i < TreeKitModules.Length; i++)
        {
            _treeKitLayers[i] = Layer(Colors.White, Commit(Load($"building-details/{TreeKitModules[i]}").Corners), perInstance: true);
            _treeKitLayers[i].Multimesh.NearOnly = true;
            BodyResidency(_treeKitLayers[i]);
        }
    }

    private IEnumerable<(string Name, InstanceLayer Layer, bool Colours, List<ulong>? Ids)> FamilySocketLayers()
    {
        for (int i = 0; i < SocketModules.Length; i++) yield return ($"socket-{SocketModules[i]}", _socketLayers[i], true, null);
        for (int i = 0; i < TreeKitModules.Length; i++) yield return ($"tree-kit-{TreeKitModules[i]}", _treeKitLayers[i], true, null);
    }

    /// <summary><c>ui sockets on|off</c> — toggles near-band Blender detail kits live.</summary>
    private void FamilySocketsStudy(string[] words)
    {
        if (words.Length != 2 || words[1] is not ("on" or "off"))
        {
            _refused = "sockets on|off";
            return;
        }

        _familySockets = words[1] == "on";
        foreach (InstanceLayer layer in _socketLayers) layer.Visible = _familySockets;
        GD.Print($"family_sockets_toggle\t{words[1]}");
    }

    private void ClearBuildingSockets(ulong id)
    {
        if (!_socketPlacedIds.Remove(id)) return;
        for (int i = 0; i < _socketLayers.Length; i++) _socketLayers[i].Multimesh.Replace(id, []);
    }

    private void PlaceFamilySockets()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (ulong id in _socketPlacedIds)
        {
            for (int i = 0; i < _socketLayers.Length; i++) _socketLayers[i].Multimesh.Replace(id, []);
        }

        _socketPlacedIds.Clear();
        if (!_familyBodies) return;

        int total = 0;
        BuildingTable buildings = _world.Buildings;
        LotTable lots = _world.Lots;
        for (int slot = 0; slot < buildings.Rows.SlotCount; slot++)
        {
            if (!buildings.Rows.IsLive(slot)) continue;
            total += PlaceSocketsForBuilding(slot, buildings, lots);
        }

        foreach (InstanceLayer layer in _socketLayers) layer.Visible = _familySockets;
        GD.Print($"family_sockets\t{total}\t{_socketLayers.Length} layers\t{System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
    }

    private int PlaceSocketsForBuilding(int slot, BuildingTable buildings, LotTable lots)
    {
        ulong id = buildings.Rows.IdAt(slot);
        ClearBuildingSockets(id);

        for (int i = 0; i < _socketEdits.Length; i++) _socketEdits[i].Clear();

        bool abandoned = buildings.IsAbandoned(slot);
        string? kind = _names.KindId(buildings.Kind[slot]);
        int added = 0;

        if (_placedBodies.TryGetValue(id, out PlacedBody placed) && placed.NearShape.Sockets.Count > 0)
        {
            int letUnits = 0;
            foreach (int unit in _world.BuildingUnits.Walk(slot))
            {
                if (_world.Units.TenantSlot(unit) >= 0) letUnits++;
            }

            uint bHash = (uint)(((id * 0x9E3779B97F4A7C15UL) >> 32) ^ id);
            bool hasWindowBoxes = !abandoned && (bHash % 10U) < 4U;

            foreach (BodySocket socket in placed.NearShape.Sockets)
            {
                if (socket.Kind == BodySocketKind.WindowBox && !hasWindowBoxes) continue;
                if (socket.Kind is BodySocketKind.ShopAwning or BodySocketKind.BladeSign && (abandoned || letUnits == 0)) continue;

                uint sh = bHash ^ socket.Seed;
                Basis rot = new(Vector3.Up, socket.Yaw);
                Vector3 scale = Vector3.One;
                Color tint = Colors.White;

                switch (socket.Kind)
                {
                    case BodySocketKind.ShopAwning:
                        scale = new Vector3(Mathf.Clamp(socket.Span / 3.2f, 0.72f, 1.35f), 1f, 1f);
                        tint = AwningSwatches[sh % (uint)AwningSwatches.Length];
                        break;
                    case BodySocketKind.BladeSign:
                        tint = AwningSwatches[(sh >> 4) % (uint)AwningSwatches.Length];
                        break;
                    case BodySocketKind.WindowBox:
                        tint = BloomSwatches[sh % (uint)BloomSwatches.Length];
                        break;
                    case BodySocketKind.RoofHvac:
                    case BodySocketKind.RoofSolarBank:
                    case BodySocketKind.RoofSkylight:
                        // Slight deterministic 0 / 180 turn variation on symmetrical rooftop units.
                        if ((sh & 1U) != 0) rot = new Basis(Vector3.Up, socket.Yaw + Mathf.Pi);
                        break;
                    case BodySocketKind.PodiumTree:
                        {
                            float treeScale = 0.68f + (((sh >> 3) % 25U) * 0.01f);
                            scale = new Vector3(treeScale, treeScale, treeScale);
                            rot = new Basis(Vector3.Up, ((sh >> 8) % 360U) * (Mathf.Pi / 180f));
                            break;
                        }
                }

                Transform3D local = new(rot * Basis.FromScale(scale), new Vector3(socket.LocalPos.X, socket.LocalPos.Y, socket.LocalPos.Z));
                _socketEdits[(int)socket.Kind].Add(new InstanceValue(placed.At * local, tint));
                added++;
            }
        }

        // Civic landmark identity modules (Kit D): crown schools/colleges/universities with a clock cupola
        // and hospitals with a rooftop helipad so civic kinds announce themselves from every camera.
        if (kind is "school" or "primary" or "secondary" or "college" or "university" or "hospital"
            && lots.Rows.TryResolve(buildings.Lot[slot], out int lot))
        {
            OrientedRectangle foot = lots.Footprint(lot);
            int storeys = Math.Max(1, (int)lots.Storeys[lot]);
            float roofY = storeys * StoreyMetres;
            Vector3 centre = RectanglePoint(foot, foot.Wide * .5f, roofY, foot.Deep * .5f);
            float yaw = Mathf.Atan2(lots.AxisNorthQ16[lot], lots.AxisEastQ16[lot]);
            var at = new Transform3D(new Basis(Vector3.Up, yaw), centre);
            if (kind == "hospital" && foot.Wide * MetresPerTile >= 12f && foot.Deep * MetresPerTile >= 12f)
            {
                _socketEdits[(int)BodySocketKind.HospitalHelipad].Add(new InstanceValue(at, Colors.White));
                added++;
            }
            else if (kind != "hospital" && foot.Wide * MetresPerTile >= 8f && foot.Deep * MetresPerTile >= 8f)
            {
                _socketEdits[(int)BodySocketKind.CivicCupola].Add(new InstanceValue(at, Colors.White));
                added++;
            }
        }

        if (added > 0)
        {
            _socketPlacedIds.Add(id);
            for (int i = 0; i < _socketEdits.Length; i++)
            {
                if (_socketEdits[i].Count > 0) _socketLayers[i].Multimesh.Replace(id, _socketEdits[i]);
            }
        }

        return added;
    }

    private void AddVariedYardTree(YardDraw draw, float u, float s, float tall, uint seed, Color shade)
    {
        // Distribute yard & street trees across 4 distinct silhouettes: round, columnar cypress, conifer, spreading canopy.
        uint pick = seed % 4U;
        if (pick == 0U)
        {
            _frontTreeEdits.Add(draw.Tree(u, s, tall, shade));
            return;
        }

        Vector3 at = draw.Origin + (draw.Across * u) + (draw.Forward * s) + (Vector3.Up * .05f);
        float scale = tall / 7.8f;
        float yaw = ((seed * 2654435761U) % 360U) * Mathf.Pi / 180f;
        var xf = new Transform3D(new Basis(Vector3.Up, yaw) * Basis.FromScale(new Vector3(scale, scale, scale)), at);
        _treeKitEdits[(int)(pick - 1U)].Add(new InstanceValue(xf, shade));
    }
}
