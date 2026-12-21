using System.Numerics;

namespace Borough.Appearance;

public static partial class FamilyBodyBuilder
{
    private static uint SocketHash(uint a, uint b, uint c)
    {
        uint x = (a * 0x9E3779B1U) ^ (b * 0x85EBCA77U) ^ (c * 0xC2B2AE3DU);
        x ^= x >> 15;
        x *= 0x2C1B3C6DU;
        x ^= x >> 12;
        return x;
    }

    private static void EmitBlockSockets(FamilyBodyMesh mesh, FamilyBody body, float frontage, float depth, int storeys)
    {
        float height = storeys * Storey;
        bool flatRoof = body.GableDegrees <= 0f;
        if (flatRoof && frontage >= 6f && depth >= 6f)
        {
            EmitFlatRoofSockets(mesh, -frontage / 2f, -depth / 2f, frontage / 2f, depth / 2f, height,
                allowWaterTank: false, allowPergola: storeys >= 3 && frontage >= 12f,
                allowSolar: !body.Rooflights, salt: 11U);
        }

        EmitDoorCanopySockets(mesh, modern: flatRoof);
        if (body.Shopfront)
        {
            EmitStreetShopSockets(mesh, frontage, depth / 2f, salt: 23U);
        }
        else if (storeys >= 2 && frontage >= 5f)
        {
            EmitWindowBoxSockets(mesh, frontage, depth / 2f, storeys, salt: 31U);
        }
    }

    private static void EmitTerraceSockets(FamilyBodyMesh mesh, TerraceBody terrace, float frontage, float depth, int storeys)
    {
        bool modern = terrace.Form == TerraceForm.Parapet;
        EmitDoorCanopySockets(mesh, modern);

        if (modern && frontage >= 5f && depth >= 6f)
        {
            float roofY = storeys * Storey;
            mesh.AddSocket(new BodySocket(BodySocketKind.RoofSkylight, new Vector3(0f, roofY, 0f), 0f, MathF.Min(frontage - 2f, 3.2f), SocketHash(41U, (uint)(frontage * 10f), (uint)storeys)));
        }

        if (terrace.Form is TerraceForm.SideGable or TerraceForm.FrontGable or TerraceForm.PairedGable or TerraceForm.Mansard or TerraceForm.Parapet
            && storeys >= 2 && frontage >= 4.5f)
        {
            // Place flowering sill window boxes on upper street windows (shell filters per Building id for natural variation).
            float wallZ = mesh.Doors.Count > 0 ? mesh.Doors[0].Forward : depth / 2f;
            EmitWindowBoxSockets(mesh, frontage, wallZ, storeys, salt: 47U);
        }
    }

    private static void EmitApartmentSockets(FamilyBodyMesh mesh, ApartmentBody apartment, float frontage, float depth, int storeys)
    {
        bool flat = apartment.Form is ApartmentForm.Parapet or ApartmentForm.BayFront or ApartmentForm.Forecourt or ApartmentForm.Setback;
        EmitDoorCanopySockets(mesh, modern: flat);

        if (flat && frontage >= 8f && depth >= 8f)
        {
            float roofY = apartment.Form == ApartmentForm.Setback ? Math.Max(1, storeys - 1) * Storey : storeys * Storey;
            if (apartment.Form == ApartmentForm.Setback)
            {
                // Setback roof terrace gets a rooftop pergola on the front terrace deck.
                if (frontage >= 10f)
                {
                    mesh.AddSocket(new BodySocket(BodySocketKind.RoofPergola, new Vector3(0f, roofY, (depth / 2f) - 1.9f), 0f, 4.4f, SocketHash(53U, (uint)(frontage * 10f), (uint)storeys)));
                }
            }
            else
            {
                EmitFlatRoofSockets(mesh, -frontage / 2f, -depth / 2f, frontage / 2f, depth / 2f, roofY,
                    allowWaterTank: false, allowPergola: storeys >= 4 && frontage >= 14f, allowSolar: true, salt: 59U);
            }
        }

        if (storeys >= 2 && frontage >= 8f)
        {
            float wallZ = mesh.Doors.Count > 0 ? mesh.Doors[0].Forward : depth / 2f;
            EmitWindowBoxSockets(mesh, frontage, wallZ, storeys, salt: 67U);
        }
    }

    private static void EmitMidriseSockets(FamilyBodyMesh mesh, MidriseBody shape, Rect bounds, Rect[] rects, int storeys, bool ring)
    {
        if (shape.Variant == MidriseVariant.GableFront) return;

        bool prewar = shape.Variant == MidriseVariant.PrewarApartments;
        bool slab = shape.Variant == MidriseVariant.PanelSlab;
        float roofY = (storeys * Storey) + .05f;
        if (prewar && shape.Attic)
        {
            // Attic roof sits flush atop the recessed top storey; inset inward by 2.6 m so sockets sit on the attic roof deck.
            for (int i = 0; i < rects.Length; i++)
            {
                Rect r = rects[i];
                if (r.Width < 9f || r.Depth < 9f) continue;
                EmitFlatRoofSockets(mesh, r.X0 + 2.6f, r.Y0 + 2.6f, r.X1 - 2.6f, r.Y1 - 2.6f, roofY,
                    allowWaterTank: i == 0 || i == 1, allowPergola: false, allowSolar: false, salt: 71U + (uint)i);
            }
        }
        else
        {
            for (int i = 0; i < rects.Length; i++)
            {
                Rect r = rects[i];
                if (r.Width < 7f || r.Depth < 7f) continue;
                float inset = shape.Variant is MidriseVariant.BrickLoggia or MidriseVariant.TimberFrame ? 2.6f : 1.8f;
                bool hasSlabPlant = slab && (!ring || r.Width > r.Depth);
                EmitFlatRoofSockets(mesh, r.X0 + inset, r.Y0 + inset, r.X1 - inset, r.Y1 - inset, roofY,
                    allowWaterTank: prewar && (i == 0 || i == 1),
                    allowPergola: !slab && !prewar && i == 0,
                    allowSolar: !prewar,
                    salt: 79U + (uint)i,
                    skipCenter: hasSlabPlant);
            }
        }

        if (shape.Shops)
        {
            EmitStreetShopSockets(mesh, bounds.Width, -bounds.Y0, salt: 89U);
            if (ring)
            {
                // Opposite street face of a hollow perimeter ring (+Y in Blender -> -Z in Godot, facing -Z / yaw PI).
                EmitStreetShopSockets(mesh, bounds.Width, bounds.Y1, salt: 97U, yaw: MathF.PI, zSign: -1f);
            }
        }
    }

    private static void EmitCivicSockets(FamilyBodyMesh mesh, MidriseBody shape, Rect[] rects, int storeys, bool ring)
    {
        float roofY = (storeys * Storey) + .05f;
        switch (shape.Variant)
        {
            case MidriseVariant.SchoolRibbon:
                {
                    CivicLook look = CivicLookOf(shape);
                    for (int i = 0; i < rects.Length; i++)
                    {
                        Rect r = rects[i];
                        float hw = i == 0 && !ring && r.Width >= look.HallLeast
                            ? MathF.Min(look.Hall, r.Width * look.HallShare)
                            : 0f;
                        // Keep clear of the taller east hall wing and the boiler stack on the north edge.
                        float maxX = r.X1 - hw - 1.8f;
                        float maxY = r.Y1 - (hw == 0f && i == 0 ? 3.2f : 1.6f);
                        if (maxX - (r.X0 + 1.6f) < 6f || maxY - (r.Y0 + 1.6f) < 5f) continue;
                        EmitFlatRoofSockets(mesh, r.X0 + 1.6f, r.Y0 + 1.6f, maxX, maxY, roofY,
                            allowWaterTank: false, allowPergola: false, allowSolar: true, salt: 401U + (uint)i);
                    }

                    break;
                }

            case MidriseVariant.GateInterchange:
                {
                    for (int i = 0; i < rects.Length; i++)
                    {
                        Rect r = rects[i];
                        // Clear the corner clock pylon at the west street edge of the primary wing.
                        float minX = r.X0 + (i == 0 ? 3.2f : 1.8f);
                        float maxX = r.X1 - 1.8f;
                        float minY = r.Y0 + 1.8f;
                        float maxY = r.Y1 - 1.8f;
                        if (maxX - minX < 6f || maxY - minY < 5f) continue;
                        EmitFlatRoofSockets(mesh, minX, minY, maxX, maxY, roofY,
                            allowWaterTank: false, allowPergola: false, allowSolar: true, salt: 419U + (uint)i);
                    }

                    break;
                }
        }
    }

    private static void EmitTowerSockets(FamilyBodyMesh mesh, TowerPlan plan, float frontage, float depth)
    {
        // Shaft crown mechanical screens and chillers on the tallest wings.
        for (int i = 0; i < plan.Wings.Count; i++)
        {
            TowerWing wing = plan.Wings[i];
            if (wing.Name.EndsWith("-front", StringComparison.Ordinal))
            {
                // Stepped front terrace gets a contemporary pergola if wide enough.
                if (wing.Rect.Width >= 8f && wing.Rect.Depth >= 6f)
                {
                    float cx = .5f * (wing.Rect.X0 + wing.Rect.X1);
                    float cz = -.5f * (wing.Rect.Y0 + wing.Rect.Y1);
                    mesh.AddSocket(new BodySocket(BodySocketKind.RoofPergola, new Vector3(cx, wing.Top + .20f, cz), 0f, 4.4f, SocketHash(101U, (uint)i, (uint)plan.PodiumStoreys)));
                }

                continue;
            }

            if (wing.Rect.Width >= 10f && wing.Rect.Depth >= 8f)
            {
                float cx = .5f * (wing.Rect.X0 + wing.Rect.X1);
                float cz = -.5f * (wing.Rect.Y0 + wing.Rect.Y1);
                float topY = wing.Top + .05f;
                mesh.AddSocket(new BodySocket(BodySocketKind.RoofPlantScreen, new Vector3(cx, topY, cz), 0f, 4.2f, SocketHash(107U, (uint)i, (uint)(wing.Top * 10f))));
                if (wing.Rect.Width >= 14f)
                {
                    mesh.AddSocket(new BodySocket(BodySocketKind.RoofHvac, new Vector3(cx + 4.2f, topY, cz), 0f, 2.6f, SocketHash(109U, (uint)i, (uint)(wing.Top * 10f))));
                }
            }
        }

        // Active podium roof terrace outside shaft wings: probe centre, mid-edges and corners so both central-shaft
        // and corner-shaft towers receive rooftop pergolas and skylights on clear podium deck areas.
        float podiumY = plan.PodiumStoreys * Storey;
        float halfX = (frontage / 2f) - 4.2f;
        float halfY = (depth / 2f) - 4.2f;
        if (halfX > 3f && halfY > 3f)
        {
            (float BX, float BY)[] candidates =
            [
                (0f, 0f),
                (0f, -halfY), (0f, halfY), (-halfX, 0f), (halfX, 0f),
                (-halfX, -halfY), (halfX, -halfY), (-halfX, halfY), (halfX, halfY),
            ];
            var placed = new List<(float BX, float BY)>(4);
            for (int c = 0; c < candidates.Length && placed.Count < 4; c++)
            {
                (float bx, float by) = candidates[c];
                bool clear = true;
                foreach (TowerWing wing in plan.Wings)
                {
                    if (bx >= wing.Rect.X0 - 2.8f && bx <= wing.Rect.X1 + 2.8f
                        && by >= wing.Rect.Y0 - 2.4f && by <= wing.Rect.Y1 + 2.4f)
                    {
                        clear = false;
                        break;
                    }
                }

                if (clear)
                {
                    foreach ((float px, float py) in placed)
                    {
                        if (MathF.Abs(bx - px) < 6.5f && MathF.Abs(by - py) < 5.5f)
                        {
                            clear = false;
                            break;
                        }
                    }
                }

                if (!clear) continue;
                placed.Add((bx, by));
                BodySocketKind kind = placed.Count % 3 == 1 ? BodySocketKind.RoofPergola
                    : placed.Count % 3 == 2 ? BodySocketKind.PodiumTree
                    : BodySocketKind.RoofSkylight;
                mesh.AddSocket(new BodySocket(kind, new Vector3(bx, podiumY, -by), 0f, 4.4f, SocketHash(113U, (uint)c, (uint)plan.PodiumStoreys)));
                // Pair landscaped podium plazas with accent roof trees beside pergolas/skylights.
                if (kind != BodySocketKind.PodiumTree && MathF.Abs(bx) + 3.2f < (frontage / 2f) - 1.5f)
                {
                    float tx = bx > 0f ? bx - 3.2f : bx + 3.2f;
                    mesh.AddSocket(new BodySocket(BodySocketKind.PodiumTree, new Vector3(tx, podiumY, -by), 0f, 3.2f, SocketHash(119U, (uint)c, (uint)plan.PodiumStoreys)));
                }
            }
        }
    }

    private static void EmitShopSockets(FamilyBodyMesh mesh, ShopBody shop, float frontage, float depth, int storeys)
    {
        EmitStreetShopSockets(mesh, frontage, depth / 2f, salt: 127U);

        bool flat = shop.Form is ShopForm.MainStreet or ShopForm.InterwarCurve or ShopForm.SixtiesCanopy;
        if (flat && frontage >= 7f && depth >= 7f)
        {
            EmitFlatRoofSockets(mesh, -frontage / 2f, -depth / 2f, frontage / 2f, depth / 2f, storeys * Storey,
                allowWaterTank: false, allowPergola: false, allowSolar: true, salt: 131U);
        }

        if (storeys >= 2 && shop.Form is ShopForm.VictorianGable or ShopForm.PantileHipped or ShopForm.MainStreet or ShopForm.Mansard)
        {
            EmitWindowBoxSockets(mesh, frontage, depth / 2f, storeys, salt: 137U);
        }
    }

    private static void EmitHouseSockets(FamilyBodyMesh mesh, HouseVariant variant, float frontage, float depth, int storeys, int seed)
    {
        EmitDoorCanopySockets(mesh, modern: false);

        if (storeys >= 2 && frontage >= 5f && variant is not (HouseVariant.Villa or HouseVariant.LPlan)
            && (SocketHash(211U, (uint)seed, (uint)variant) % 5U) < 3U)
        {
            float wallZ = mesh.Doors.Count > 0 ? mesh.Doors[0].Forward : depth / 2f;
            EmitWindowBoxSockets(mesh, frontage, wallZ, storeys, salt: 213U + (uint)seed);
        }
    }

    private static void EmitWideSockets(FamilyBodyMesh mesh, HouseVariant form, float frontage, float depth, int storeys, int seed)
    {
        bool contemporary = IsContemporary(form);
        if (contemporary)
        {
            EmitDoorCanopySockets(mesh, modern: true);
        }

        bool isDeep = form is HouseVariant.DeepFlat or HouseVariant.DeepGables or HouseVariant.DeepSawtooth or HouseVariant.DeepSpan;
        float y0 = -depth / 2f;
        float pile = 2f * Math.Clamp(depth * .37f, 8f, 13f);
        float frontY1 = isDeep ? y0 + pile : depth / 2f;

        if (form is HouseVariant.FlatSetback or HouseVariant.DeepFlat)
        {
            if (storeys >= 3)
            {
                float topY0 = y0 + 2.8f;
                float topY1 = frontY1 - 1.1f;
                if (frontage >= 7f && topY1 - topY0 >= 4.5f)
                {
                    EmitFlatRoofSockets(mesh, (-frontage / 2f) + 1.2f, topY0, (frontage / 2f) - 1.2f, topY1,
                        (storeys * Storey) + .25f, allowWaterTank: false, allowPergola: false, allowSolar: true,
                        salt: 223U + (uint)seed);
                }
            }
            else if (frontage >= 6.5f && frontY1 - y0 >= 6.5f)
            {
                EmitFlatRoofSockets(mesh, (-frontage / 2f) + 1.1f, y0 + 1.1f, (frontage / 2f) - 1.1f, frontY1 - 1.1f,
                    (storeys * Storey) + .02f, allowWaterTank: false,
                    allowPergola: frontage >= 16f && (frontY1 - y0) >= 10f,
                    allowSolar: true, salt: 227U + (uint)seed);
            }
        }

        if (isDeep)
        {
            float end = depth / 2f;
            if (end - frontY1 > 5.0f)
            {
                int outStoreys = Math.Max(1, storeys - 1);
                float outRoofY = (outStoreys * Storey) + .02f;
                (int n, float width) = WideHouses(frontage, 6.5f);
                for (int k = 1; k < n; k += 2)
                {
                    EmitOutriggerSocket((-frontage / 2f) + (k * width) - (width / 2f), (-frontage / 2f) + (k * width) + (width / 2f), k);
                }

                if (n % 2 == 1)
                {
                    EmitOutriggerSocket((-frontage / 2f) + (n * width) - (width / 2f), frontage / 2f, n);
                }

                void EmitOutriggerSocket(float ox0, float ox1, int idx)
                {
                    float ow = ox1 - ox0;
                    if (ow < 4.5f) return;
                    uint sh = SocketHash(233U + (uint)seed, (uint)idx, (uint)storeys);
                    BodySocketKind kind = sh % 3U == 0U ? BodySocketKind.RoofSkylight : BodySocketKind.RoofSolarBank;
                    mesh.AddSocket(new BodySocket(kind,
                        new Vector3(.5f * (ox0 + ox1), outRoofY, -.5f * (frontY1 + end)),
                        0f, MathF.Min(ow - 1.4f, 3.6f), sh));
                }
            }
        }

        if (!contemporary && storeys >= 2 && frontage >= 6f && (SocketHash(239U, (uint)seed, (uint)form) % 3U == 0U))
        {
            EmitWindowBoxSockets(mesh, frontage, depth / 2f, storeys, salt: 241U + (uint)seed);
        }
    }

    private static void EmitComposedSockets(FamilyBodyMesh mesh, MassPlan plan, ComposedBody spec, int storeys, float bayTarget = 3.2f)
    {
        bool modern = spec.Roof is ComposedRoof.FlatParapet or ComposedRoof.MonoPitch or ComposedRoof.Butterfly or ComposedRoof.Sawtooth or ComposedRoof.SetbackAttic
            || spec.Facade is FacadeStyle.RibbonBand or FacadeStyle.GridFrame or FacadeStyle.TimberBatten;
        bool lowRiseResidential = !spec.Industrial && !spec.GroundShops && spec.Facade != FacadeStyle.ShopfrontBase && storeys <= 3;

        if (lowRiseResidential)
        {
            EmitComposedEntrySockets(mesh, plan, spec, storeys, modern);
        }
        else
        {
            EmitDoorCanopySockets(mesh, modern: modern || spec.Industrial);
        }

        for (int i = 0; i < plan.Roofs.Count; i++)
        {
            MassRoofDeck deck = plan.Roofs[i];
            if (!deck.AllowSockets) continue;
            if (spec.Plan == PlanForm.PodiumTower && i == 0 && plan.Volumes.Count >= 2)
            {
                // Active landscaped podium terrace around a composed tower shaft: avoid overlapping the shaft footprint.
                MassRect pod = deck.Footprint;
                MassRect shaft = plan.Volumes[1].Footprint;
                float hx = (pod.Width * .5f) - 3.6f;
                float hy = (pod.Depth * .5f) - 3.6f;
                if (hx > 2f && hy > 2f)
                {
                    (float BX, float BY)[] pts =
                    [
                        (-hx, -hy), (hx, -hy), (-hx, hy), (hx, hy),
                        (0f, -hy), (0f, hy), (-hx, 0f), (hx, 0f),
                    ];
                    int placed = 0;
                    for (int p = 0; p < pts.Length && placed < 5; p++)
                    {
                        (float bx, float by) = pts[p];
                        if (bx >= shaft.X0 - 2.6f && bx <= shaft.X1 + 2.6f && by >= shaft.Y0 - 2.6f && by <= shaft.Y1 + 2.6f) continue;
                        BodySocketKind kind = placed % 2 == 0 ? BodySocketKind.PodiumTree : BodySocketKind.RoofPergola;
                        mesh.AddSocket(new BodySocket(kind, new Vector3(bx, deck.EavesZ + .05f, -by), 0f, 4.0f, SocketHash(167U, (uint)p, (uint)storeys)));
                        placed++;
                    }
                }

                continue;
            }

            if (deck.Roof == ComposedRoof.FlatParapet)
            {
                MassRect r = deck.Footprint;
                float inset = MathF.Min(1.6f, MathF.Min(r.Width, r.Depth) * .22f);
                float innerW = r.Width - (2f * inset);
                float innerD = r.Depth - (2f * inset);
                if (innerW >= 4.5f && innerD >= 4.5f)
                {
                    EmitFlatRoofSockets(mesh, r.X0 + inset, r.Y0 + inset, r.X1 - inset, r.Y1 - inset, deck.EavesZ + .05f,
                        allowWaterTank: !modern && i == 0 && storeys >= 4,
                        allowPergola: storeys >= 3 && MathF.Max(r.Width, r.Depth) >= 10f,
                        allowSolar: true,
                        salt: 163U + (uint)i);
                }
                else if (lowRiseResidential && r.Width >= 4.2f && r.Depth >= 4.2f)
                {
                    uint rh = SocketHash(169U, (uint)spec.VariantSeed, (uint)i);
                    BodySocketKind kind = (rh & 1U) == 0U ? BodySocketKind.RoofSolarBank : BodySocketKind.RoofSkylight;
                    float yaw = r.Depth > r.Width && r.Width < 5.0f ? MathF.PI * .5f : 0f;
                    float span = MathF.Min(MathF.Max(r.Width, r.Depth) - 1.2f, 3.4f);
                    mesh.AddSocket(new BodySocket(kind, new Vector3(r.CenterX, deck.EavesZ + .05f, -r.CenterY), yaw, span, rh));
                }
            }
            else if (deck.Roof == ComposedRoof.SetbackAttic && deck.Footprint.Width >= 8f)
            {
                // Front terrace deck of a setback attic gets a rooftop pergola overlooking the street.
                float terraceZ = deck.Footprint.Y0 + 1.15f;
                mesh.AddSocket(new BodySocket(BodySocketKind.RoofPergola,
                    new Vector3(deck.Footprint.CenterX, deck.EavesZ + .04f, -terraceZ),
                    0f, MathF.Min(deck.Footprint.Width - 2.4f, 4.2f),
                    SocketHash(173U, (uint)i, (uint)storeys)));

                // Populate large penthouse bitumen decks with HVAC, solar banks, skylights and plant screens.
                MassRect r = deck.Footprint;
                bool leftAtt = deck.Attached.HasFlag(AttachedSides.Left);
                bool rightAtt = deck.Attached.HasFlag(AttachedSides.Right);
                float sbY = MathF.Min(2.2f, r.Depth * .22f);
                float sbX = leftAtt && rightAtt ? 0f : MathF.Min(1.6f, r.Width * .16f);
                float ax0 = (leftAtt ? r.X0 : r.X0 + sbX) + 1.4f;
                float ax1 = (rightAtt ? r.X1 : r.X1 - sbX) - 1.4f;
                float ay0 = r.Y0 + sbY + 1.4f;
                float ay1 = r.Y1 - (sbY * .5f) - 1.4f;
                if (ax1 - ax0 >= 6f && ay1 - ay0 >= 6f)
                {
                    EmitFlatRoofSockets(mesh, ax0, ay0, ax1, ay1, deck.EavesZ + Storey + .25f,
                        allowWaterTank: !modern && i == 0 && storeys >= 4,
                        allowPergola: false,
                        allowSolar: true,
                        salt: 175U + (uint)i);
                }
            }
            else if ((lowRiseResidential || (!spec.GroundShops && spec.Facade != FacadeStyle.ShopfrontBase && storeys <= 5)
                    || (spec.GroundShops && storeys <= 4 && !modern))
                && FamilyBodyBuilder.TryComposedRoofSlopeZ(deck, deck.Footprint.CenterX, deck.Footprint.CenterY, out _, out float ridgeY, out _))
            {
                EmitComposedRoofKitSockets(mesh, deck, spec, storeys, modern || spec.Industrial, i, ridgeY,
                    allowDormers: lowRiseResidential || (spec.GroundShops && storeys <= 3 && !modern));
            }
            else if (spec.Industrial && deck.Roof == ComposedRoof.Sawtooth && deck.Footprint.Width >= 8f && deck.Footprint.Depth >= 8f)
            {
                uint ih = SocketHash(179U, (uint)spec.VariantSeed, (uint)i);
                float fx = deck.Footprint.X1 - MathF.Min(2.4f, deck.Footprint.Width * .15f);
                float fy = deck.Footprint.Y1 - MathF.Min(2.0f, deck.Footprint.Depth * .2f);
                mesh.AddSocket(new BodySocket(BodySocketKind.ChimneyModernFlue,
                    new Vector3(fx, deck.EavesZ + .45f, -fy), 0f, 1.0f, ih));
            }
        }

        if (spec.GroundShops || spec.Facade == FacadeStyle.ShopfrontBase)
        {
            EmitStreetShopSockets(mesh, plan.Bounds.Width, -plan.Bounds.Y0, salt: 181U);
        }
        else if (lowRiseResidential)
        {
            EmitComposedFacadeKitSockets(mesh, plan, spec, storeys, modern, bayTarget);
        }
        else if (!spec.Industrial && storeys >= 2 && plan.Bounds.Width >= 5f && spec.Facade is FacadeStyle.PunchedBay or FacadeStyle.ArticulatedBrick or FacadeStyle.TimberBatten)
        {
            float wallZ = mesh.Doors.Count > 0 ? mesh.Doors[0].Forward : -plan.Bounds.Y0;
            EmitWindowBoxSockets(mesh, plan.Bounds.Width, wallZ, storeys, salt: 191U);
        }
    }

    private static void EmitComposedEntrySockets(FamilyBodyMesh mesh, MassPlan plan, ComposedBody spec, int storeys, bool modern)
    {
        if (spec.Plan == PlanForm.RecessedPorch && plan.Bounds.Width >= 6f && plan.Bounds.Depth >= 7f)
        {
            return;
        }

        for (int i = 0; i < mesh.Doors.Count; i++)
        {
            FamilyDoor door = mesh.Doors[i];
            if (door.Sill > StreetDoorSill) continue;

            uint sh = SocketHash(301U, (uint)spec.VariantSeed, (uint)i);
            float leftClear = door.Across - plan.Bounds.X0;
            float rightClear = plan.Bounds.X1 - door.Across;
            float minClear = MathF.Min(leftClear, rightClear);

            bool apartmentScale = storeys >= 3 && plan.Bounds.Width >= 18f;
            BodySocketKind kind;
            if (modern)
            {
                uint pick = sh % 4U;
                kind = pick <= 1U && minClear >= 1.35f ? BodySocketKind.PorchModernBox
                    : pick == 2U ? BodySocketKind.EntryCanopyModern
                    : BodySocketKind.StoopSteps;
            }
            else if (apartmentScale)
            {
                uint pick = sh % 3U;
                kind = pick == 0U ? BodySocketKind.EntryPortico
                    : pick == 1U ? BodySocketKind.StoopSteps
                    : BodySocketKind.EntryCanopyModern;
            }
            else
            {
                uint pick = sh % 4U;
                kind = pick == 1U && plan.Bounds.Width >= 6.8f && minClear >= 2.55f ? BodySocketKind.PorchVeranda
                    : pick <= 1U && minClear >= 1.45f ? BodySocketKind.PorchGable
                    : pick == 2U ? BodySocketKind.StoopSteps
                    : BodySocketKind.EntryPortico;
            }

            float y = kind is BodySocketKind.EntryCanopyModern or BodySocketKind.EntryPortico
                ? door.Sill + 2.42f
                : 0f;
            float span = kind == BodySocketKind.PorchVeranda ? 4.88f : Math.Clamp(door.Width + .9f, 1.8f, 2.8f);
            mesh.AddSocket(new BodySocket(kind, new Vector3(door.Across, y, door.Forward), 0f, span, sh));
        }
    }

    private static void EmitComposedRoofKitSockets(FamilyBodyMesh mesh, MassRoofDeck deck, ComposedBody spec,
        int storeys, bool modern, int deckIndex, float ridgeY, bool allowDormers = true)
    {
        MassRect r = deck.Footprint;
        if (r.Width < 3.6f || r.Depth < 4.5f) return;

        uint ch = SocketHash(311U, (uint)spec.VariantSeed, (uint)deckIndex);
        if (ch % 3U != 0U)
        {
            bool leftAtt = deck.Attached.HasFlag(AttachedSides.Left);
            bool rightAtt = deck.Attached.HasFlag(AttachedSides.Right);
            float cx;
            if (deck.Roof == ComposedRoof.FrontGable)
            {
                cx = deck.PairHalf > 0 ? r.X1 - .75f
                    : deck.PairHalf < 0 ? r.X0 + .75f
                    : r.CenterX + (r.Width >= 6f ? ((ch & 1U) == 0U ? .70f : -.70f) : 0f);
            }
            else if (deck.Roof is ComposedRoof.Hipped or ComposedRoof.HalfHip)
            {
                float eave = deck.Roof == ComposedRoof.Hipped ? .38f : .28f;
                float gLeft = leftAtt ? r.X0 : r.X0 - eave;
                float gRight = rightAtt ? r.X1 : r.X1 + eave;
                float hipInset = deck.Roof == ComposedRoof.Hipped
                    ? MathF.Min((gRight - gLeft) * .32f, (r.Depth + .76f) * .5f)
                    : MathF.Min((gRight - gLeft) * .20f, r.Depth * .25f);
                float rx0 = leftAtt ? gLeft : gLeft + hipInset;
                float rx1 = rightAtt ? gRight : gRight - hipInset;
                cx = rx1 - rx0 >= 1.5f
                    ? ((ch & 1U) == 0U ? rx1 - .45f : rx0 + .45f)
                    : r.CenterX;
            }
            else
            {
                float inset = 1.35f;
                cx = (ch & 1U) == 0U ? r.X1 - inset : r.X0 + inset;
            }

            cx = Math.Clamp(cx, r.X0 + .75f, r.X1 - .75f);
            float cy = deck.Roof == ComposedRoof.FrontGable
                ? r.CenterY
                : Math.Clamp(ridgeY + .35f, r.Y0 + .65f, r.Y1 - .65f);
            if (TryComposedRoofSlopeZ(deck, cx, cy, out float cz, out _, out _))
            {
                BodySocketKind chimneyKind = modern ? BodySocketKind.ChimneyModernFlue : BodySocketKind.ChimneyBrickStack;
                mesh.AddSocket(new BodySocket(chimneyKind, new Vector3(cx, cz - .05f, -cy), 0f, 1.0f, ch));
            }
        }

        if (allowDormers && deck.Roof is ComposedRoof.SideGable or ComposedRoof.HalfHip or ComposedRoof.Saltbox
            && r.Width >= 5.5f && r.Depth >= 7.5f && deck.PitchDegrees >= 22f && storeys >= 2)
        {
            uint dh = SocketHash(317U, (uint)spec.VariantSeed, (uint)deckIndex);
            if ((dh & 1U) == 0U)
            {
                BodySocketKind dormerKind = (modern || dh % 3U == 0U) && r.Width >= 6.2f
                    ? BodySocketKind.DormerShed
                    : BodySocketKind.DormerGable;
                float dormerH = dormerKind == BodySocketKind.DormerGable ? 1.82f : 1.59f;
                float dy = r.Y0 + ((ridgeY - r.Y0) * .34f);
                if (ridgeY - dy >= 2.85f)
                {
                    if (r.Width >= 8.5f)
                    {
                        float d0 = r.X0 + (r.Width * .30f);
                        float d1 = r.X0 + (r.Width * .70f);
                        if (TryComposedRoofSlopeZ(deck, d0, dy, out float z0, out _, out float rise0)
                            && z0 + dormerH <= deck.EavesZ + rise0 + .06f)
                        {
                            mesh.AddSocket(new BodySocket(dormerKind, new Vector3(d0, z0, -dy), 0f, 2.2f, dh));
                        }

                        if (TryComposedRoofSlopeZ(deck, d1, dy, out float z1, out _, out float rise1)
                            && z1 + dormerH <= deck.EavesZ + rise1 + .06f)
                        {
                            mesh.AddSocket(new BodySocket(dormerKind, new Vector3(d1, z1, -dy), 0f, 2.2f, dh ^ 0xA5U));
                        }
                    }
                    else if (TryComposedRoofSlopeZ(deck, r.CenterX, dy, out float surfaceZ, out _, out float rise)
                        && surfaceZ + dormerH <= deck.EavesZ + rise + .06f)
                    {
                        mesh.AddSocket(new BodySocket(dormerKind, new Vector3(r.CenterX, surfaceZ, -dy), 0f, 2.2f, dh));
                    }
                }
            }
        }
    }

    private static void EmitComposedFacadeKitSockets(FamilyBodyMesh mesh, MassPlan plan, ComposedBody spec,
        int storeys, bool modern, float bayTarget)
    {
        float threshold = spec.ArticulationMetres > 8f ? spec.ArticulationMetres : 24f;
        bool bayEligible = spec.Plan != PlanForm.BayProjection && spec.Facade is not FacadeStyle.RibbonBand;
        bool balconyEligible = spec.Balconies && spec.Facade is FacadeStyle.PunchedBay or FacadeStyle.TimberBatten or FacadeStyle.ArticulatedBrick or FacadeStyle.GridFrame or FacadeStyle.RibbonBand;
        bool windowBoxEligible = spec.Facade is FacadeStyle.PunchedBay or FacadeStyle.ArticulatedBrick or FacadeStyle.TimberBatten;

        for (int fIdx = 0; fIdx < plan.Faces.Count; fIdx++)
        {
            MassFace mf = plan.Faces[fIdx];
            if (mf.Role != FaceRole.Street || mf.Length < 2.2f) continue;

            // Emit across unsplit street faces or individual articulated modules.
            if (mf.Length > threshold)
            {
                int modules = Math.Max(2, (int)MathF.Ceiling(mf.Length / MathF.Min(threshold, 20f)));
                float slotW = .65f;
                float segW = (mf.Length - ((modules - 1) * slotW)) / modules;
                float cursor = mf.From;
                for (int m = 0; m < modules; m++)
                {
                    float segEnd = m == modules - 1 ? mf.To : cursor + segW;
                    EmitFaceSegmentSockets(cursor, segEnd, m);
                    cursor = segEnd + slotW;
                }
            }
            else
            {
                EmitFaceSegmentSockets(mf.From, mf.To, 0);
            }

            void EmitFaceSegmentSockets(float from, float to, int segIdx)
            {
                float span = to - from;
                if (span < 2.0f) return;
                int bays = Math.Max(1, (int)MathF.Round(span / bayTarget));
                float bay = span / bays;
                float wallZ = -mf.Origin.Y;
                float faceYaw = mf.Outward.Y > 0f ? MathF.PI : 0f;
                bool isRecessedInner = spec.Plan == PlanForm.RecessedPorch
                    && mf.BaseStorey == 0
                    && MathF.Abs(mf.Origin.Y - plan.Bounds.Y0) > .05f;
                uint fh = SocketHash(331U, (uint)spec.VariantSeed, (uint)((fIdx * 16) + segIdx));

                // Ground-floor bay window on one clear non-door bay (~50% of variants).
                if (mf.BaseStorey == 0 && bayEligible && !isRecessedInner && bays >= 2 && bay >= 2.6f && (fh & 1U) == 0U)
                {
                    for (int offset = 0; offset < bays; offset++)
                    {
                        int b = ((int)(fh >> 2) + offset) % bays;
                        float bx = mf.Origin.X + (mf.Along.X * (from + ((b + .5f) * bay)));
                        if (bx - plan.Bounds.X0 < 1.25f || plan.Bounds.X1 - bx < 1.25f) continue;

                        bool clearOfDoor = true;
                        for (int d = 0; d < mesh.Doors.Count; d++)
                        {
                            FamilyDoor door = mesh.Doors[d];
                            if (MathF.Abs(door.Forward - wallZ) < .35f && MathF.Abs(door.Across - bx) < 2.1f)
                            {
                                clearOfDoor = false;
                                break;
                            }
                        }

                        if (!clearOfDoor) continue;
                        BodySocketKind bayKind = modern || (fh % 3U == 0U) ? BodySocketKind.BayWindowBox : BodySocketKind.BayWindowCanted;
                        float by = bayKind == BodySocketKind.BayWindowBox ? .82f : 0f;
                        mesh.AddSocket(new BodySocket(bayKind, new Vector3(bx, by, wallZ), faceYaw, 2.32f, fh));
                        break;
                    }
                }

                // Upper-floor balconies and window boxes on street windows.
                int doorBay = spec.Rhythm switch
                {
                    FacadeRhythm.AsymmetricLeft => 0,
                    FacadeRhythm.AsymmetricRight => bays - 1,
                    FacadeRhythm.WideGlazing => bays >= 3 ? 0 : (bays == 2 && mf.Mirrored ? 1 : 0),
                    _ => bays >= 3 ? bays / 2 : (bays == 2 && mf.Mirrored ? 1 : 0),
                };

                for (int s = 0; s < mf.Storeys; s++)
                {
                    int absStorey = mf.BaseStorey + s;
                    if (absStorey < 1 || absStorey > 2) continue;

                    for (int b = 0; b < bays; b++)
                    {
                        float bx = mf.Origin.X + (mf.Along.X * (from + ((b + .5f) * bay)));
                        bool hasFrenchDoor = balconyEligible && ((bays >= 3 && (b == 1 || b == bays - 2)) || (bays == 2 && bay >= 2.8f && b != doorBay));
                        uint bh = SocketHash(347U, fh, (uint)((absStorey * 16) + b));

                        if (hasFrenchDoor)
                        {
                            float minCantileverBay = spec.Facade == FacadeStyle.RibbonBand ? 2.2f : 2.7f;
                            bool useCantilever = modern && bay >= minCantileverBay && bx - plan.Bounds.X0 >= 1.35f && plan.Bounds.X1 - bx >= 1.35f;
                            if (useCantilever)
                            {
                                mesh.AddSocket(new BodySocket(BodySocketKind.BalconyCantilever, new Vector3(bx, absStorey * Storey, wallZ), faceYaw, 2.57f, bh));
                                continue;
                            }

                            if (spec.Facade != FacadeStyle.RibbonBand && bay >= 2.0f && bx - plan.Bounds.X0 >= .90f && plan.Bounds.X1 - bx >= .90f)
                            {
                                mesh.AddSocket(new BodySocket(BodySocketKind.BalconyJuliet, new Vector3(bx, absStorey * Storey, wallZ), faceYaw, 1.64f, bh));
                                continue;
                            }
                        }

                        if (windowBoxEligible && bay >= 2.2f && bx - plan.Bounds.X0 >= .80f && plan.Bounds.X1 - bx >= .80f)
                        {
                            mesh.AddSocket(new BodySocket(BodySocketKind.WindowBox, new Vector3(bx, (absStorey * Storey) + .78f, wallZ), faceYaw, 1.45f, bh));
                        }
                    }
                }
            }
        }
    }

    private static void EmitFlatRoofSockets(FamilyBodyMesh mesh, float x0, float y0, float x1, float y1, float roofY,
        bool allowWaterTank, bool allowPergola, bool allowSolar, uint salt, bool skipCenter = false)
    {
        float w = x1 - x0;
        float d = y1 - y0;
        if (w < 4.5f || d < 4.5f) return;

        float cx = .5f * (x0 + x1);
        float cy = .5f * (y0 + y1);
        uint h = SocketHash(salt, (uint)MathF.Round(w * 10f), (uint)MathF.Round(d * 10f));
        float longSpan = MathF.Max(w, d);
        float shortSpan = MathF.Min(w, d);

        // Mechanical equipment, solar banks, skylights, water tanks and rooftop pergolas along clear roof spans.
        if (longSpan >= 12f && shortSpan >= 6.5f)
        {
            bool alongX = w >= d;
            int slots = Math.Clamp((int)(longSpan / 9.5f), 2, 5);
            for (int i = 0; i < slots; i++)
            {
                // Avoid colliding with built-in PanelSlab PlantRooms positioned along the wing centreline.
                if (skipCenter && slots % 2 == 1 && i == slots / 2) continue;

                float frac = ((i + .5f) / slots) - .5f;
                float bx = alongX ? cx + (frac * (w - 5.5f)) : cx;
                float by = alongX ? cy : cy + (frac * (d - 5.5f));
                uint sh = SocketHash(h, (uint)i, 17U);
                BodySocketKind kind;
                if (allowWaterTank && i == 0) kind = BodySocketKind.RoofWaterTank;
                else if (allowPergola && i == slots - 1) kind = BodySocketKind.RoofPergola;
                else if (!skipCenter && i == slots / 2 && shortSpan >= 8.5f && longSpan >= 14f) kind = BodySocketKind.RoofPlantScreen;
                else if (allowSolar && (sh % 5 <= 1)) kind = BodySocketKind.RoofSolarBank;
                else if (sh % 3 == 0) kind = BodySocketKind.RoofPlantScreen;
                else if (sh % 2 == 0) kind = BodySocketKind.RoofHvac;
                else kind = BodySocketKind.RoofSkylight;

                float yaw = alongX ? 0f : MathF.PI * .5f;
                mesh.AddSocket(new BodySocket(kind, new Vector3(bx, roofY, -by), yaw, 4.0f, sh));
            }
        }
        else if (!skipCenter)
        {
            BodySocketKind kind = allowWaterTank && (h % 2 == 0) ? BodySocketKind.RoofWaterTank
                : allowSolar && (h % 3 == 0) ? BodySocketKind.RoofSolarBank
                : BodySocketKind.RoofHvac;
            mesh.AddSocket(new BodySocket(kind, new Vector3(cx, roofY, -cy), 0f, MathF.Min(shortSpan - 1.5f, 3.4f), h));
        }
    }

    private static void EmitDoorCanopySockets(FamilyBodyMesh mesh, bool modern)
    {
        BodySocketKind kind = modern ? BodySocketKind.EntryCanopyModern : BodySocketKind.EntryPortico;
        for (int i = 0; i < mesh.Doors.Count; i++)
        {
            FamilyDoor door = mesh.Doors[i];
            if (door.Sill > StreetDoorSill) continue;
            mesh.AddSocket(new BodySocket(kind, new Vector3(door.Across, door.Sill + 2.42f, door.Forward), 0f,
                Math.Clamp(door.Width + .9f, 1.8f, 2.6f), SocketHash(151U, (uint)i, (uint)MathF.Round((door.Across + 50f) * 10f))));
        }
    }

    private static void EmitStreetShopSockets(FamilyBodyMesh mesh, float frontage, float wallZ, uint salt, float yaw = 0f, float zSign = 1f)
    {
        int bays = Math.Max(1, (int)MathF.Floor(frontage / 5.2f));
        float step = frontage / bays;
        for (int b = 0; b < bays; b++)
        {
            float across = (-frontage / 2f) + ((b + .5f) * step);
            uint sh = SocketHash(salt, (uint)b, (uint)MathF.Round(frontage * 10f));
            float awningSpan = Math.Clamp(step - 1.2f, 2.4f, 4.0f);
            mesh.AddSocket(new BodySocket(BodySocketKind.ShopAwning, new Vector3(across, 2.38f, wallZ * zSign), yaw, awningSpan, sh, UnitIndex: b));
            // Hanging blade sign on the pier to the right of the shopfront.
            if (step >= 4.2f)
            {
                float pierX = across + (step * .42f);
                mesh.AddSocket(new BodySocket(BodySocketKind.BladeSign, new Vector3(pierX, 2.95f, wallZ * zSign), yaw, .95f, sh ^ 0x5A5AU, UnitIndex: b));
            }
        }
    }

    private static void EmitWindowBoxSockets(FamilyBodyMesh mesh, float frontage, float wallZ, int storeys, uint salt)
    {
        int bays = Math.Clamp((int)MathF.Floor(frontage / 3.4f), 1, 6);
        float step = frontage / bays;
        int topFloor = Math.Min(storeys - 1, 2);
        for (int f = 1; f <= topFloor; f++)
        {
            float sillY = (f * Storey) + .78f;
            for (int b = 0; b < bays; b++)
            {
                float across = (-frontage / 2f) + ((b + .5f) * step);
                mesh.AddSocket(new BodySocket(BodySocketKind.WindowBox, new Vector3(across, sillY, wallZ), 0f, 1.45f,
                    SocketHash(salt, (uint)(f * 16 + b), (uint)MathF.Round(frontage * 10f))));
            }
        }
    }
}
