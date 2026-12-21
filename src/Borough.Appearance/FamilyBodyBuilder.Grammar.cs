using System.Numerics;

namespace Borough.Appearance;

public static partial class FamilyBodyBuilder
{
    /// <summary>
    /// Builds a building through the two-stage composable pipeline:
    /// Stage 1 compiles <see cref="MassPlan"/> volumes, exposed faces, roof decks and corners;
    /// Stage 2 runs <c>FacadeGrammar</c>, <c>RoofGrammar</c>, <c>CornerGrammar</c> and <c>SocketEmitter</c>.
    /// </summary>
    public static FamilyBodyMesh BuildComposed(FamilyBody body, float frontage, float depth, int storeys,
        AttachedSides attached = AttachedSides.None, bool corner = false, bool ring = false,
        TerracePlace place = default, FamilyBodyDetail detail = FamilyBodyDetail.Near, int variantIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Composed is not { } spec)
        {
            throw new ArgumentException("A composed body must declare a Composed recipe.", nameof(body));
        }

        spec = spec.Resolve(variantIndex);

        MassPlan plan = MassPlan.Compile(spec, frontage, depth, storeys, attached, corner, ring, place);
        var mesh = new FamilyBodyMesh();
        var w = new Writer(mesh, body);
        bool far = detail == FamilyBodyDetail.Far;

        // Pass 1 — Plinths on ground-level volumes.
        foreach (MassVolume vol in plan.Volumes)
        {
            if (vol.BaseZ > 1e-3f) continue;
            float left = vol.Attached.HasFlag(AttachedSides.Left) ? vol.Footprint.X0 : vol.Footprint.X0 - .04f;
            float right = vol.Attached.HasFlag(AttachedSides.Right) ? vol.Footprint.X1 : vol.Footprint.X1 + .04f;
            w.Box(new Vector3(left, vol.Footprint.Y0 - .04f, 0f), new Vector3(right, vol.Footprint.Y1 + .04f, PlinthHeight), "plinth");
        }

        if (!far && spec.Plan == PlanForm.RecessedPorch
            && MassPlan.TryRecessedPorch(spec, frontage, depth, place.Index % 2 == 1, out float px0, out float px1, out float recess, out bool porchCenter))
        {
            float yFront = -depth * .5f;
            w.Box(new Vector3(px0, yFront, Storey - .14f), new Vector3(px1, yFront + recess, Storey), "trim");
            float postY = yFront + .18f;
            float minX = plan.Bounds.X0 + .14f;
            float maxX = plan.Bounds.X1 - .14f;
            if (porchCenter)
            {
                EmitPorchPost(w, Math.Clamp(px0 + .18f, minX, maxX), postY);
                EmitPorchPost(w, Math.Clamp(px1 - .18f, minX, maxX), postY);
            }
            else if (px0 > (-frontage * .5f) + .05f)
            {
                EmitPorchPost(w, Math.Clamp(px1 - .22f, minX, maxX), postY);
            }
            else
            {
                EmitPorchPost(w, Math.Clamp(px0 + .22f, minX, maxX), postY);
            }
        }

        // Pass 2 — FacadeGrammar across every exposed wall stretch.
        foreach (MassFace mf in plan.Faces)
        {
            if (far) EmitFacadeFar(w, body, spec, mf);
            else EmitFacadeGrammar(w, body, spec, mf, plan, storeys);
        }

        // Pass 3 — RoofGrammar across every roofable deck.
        foreach (MassRoofDeck deck in plan.Roofs)
        {
            EmitRoofGrammar(w, body, deck, far);
        }

        // Pass 3B — Sculpted tower mid-height mechanical louver band & crowned lantern on tall PodiumTower shafts.
        if (!far && spec.Plan == PlanForm.PodiumTower)
        {
            foreach (MassVolume vol in plan.Volumes)
            {
                if (vol.Role != MassRole.TowerShaft) continue;
                MassRect r = vol.Footprint;
                // Mid-height dark anodized louver/mechanical band breaks tall vertical shafts cleanly.
                if (vol.Storeys >= 10)
                {
                    int bandStorey = vol.Storeys / 2;
                    float bz0 = vol.BaseZ + (bandStorey * Storey);
                    float bz1 = bz0 + (Storey * .85f);
                    w.Box(new Vector3(r.X0 - .22f, r.Y0 - .22f, bz0 - .14f), new Vector3(r.X1 + .22f, r.Y1 + .22f, bz0 + .06f), "trim");
                    w.Box(new Vector3(r.X0 + .12f, r.Y0 + .12f, bz0 + .06f), new Vector3(r.X1 - .12f, r.Y1 - .12f, bz1 - .06f), "metal");
                    w.Box(new Vector3(r.X0 - .22f, r.Y0 - .22f, bz1 - .06f), new Vector3(r.X1 + .22f, r.Y1 + .22f, bz1 + .14f), "trim");
                }

                // Stepped glazed crown lantern framing the top mechanical penthouse.
                if (r.Width >= 8f && r.Depth >= 8f)
                {
                    float inset = MathF.Min(2.2f, MathF.Min(r.Width, r.Depth) * .18f);
                    float top = vol.TopZ;
                    w.Box(new Vector3(r.X0 + inset, r.Y0 + inset, top), new Vector3(r.X1 - inset, r.Y1 - inset, top + 2.6f), "metal");
                    w.Box(new Vector3(r.X0 + inset - .18f, r.Y0 + inset - .18f, top + 2.55f),
                        new Vector3(r.X1 - inset + .18f, r.Y1 - inset + .18f, top + 2.85f), "trim");
                }
            }
        }

        // Pass 4 — CornerGrammar on exposed street corners (Near only).
        if (!far)
        {
            foreach (MassCorner c in plan.Corners)
            {
                EmitCornerGrammar(w, c);
            }

            // Pass 5 — Unified MassPlan socket emission.
            EmitComposedSockets(mesh, plan, spec, storeys, body.BayMetres > 1.5f ? body.BayMetres : 3.2f);
        }

        return mesh;
    }

    // -------------------------------------------------------------------------
    // Stage 2A — FacadeGrammar (with automatic >24 m articulation)
    // -------------------------------------------------------------------------

    private static void EmitFacadeFar(Writer w, FamilyBody body, ComposedBody spec, MassFace mf)
    {
        float h = mf.TopZ - mf.BaseZ;
        var face = new Face(new Vector3(mf.Origin.X, mf.Origin.Y, mf.BaseZ), mf.Along, mf.Outward);
        w.Quad("wall",
            face.Point(mf.From, 0f), face.Point(mf.To, 0f),
            face.Point(mf.To, h), face.Point(mf.From, h));
        if (mf.Role == FaceRole.Party || mf.Length < 2f) return;

        // Simplified glazed bands for clean far-band skyline continuity.
        float inset = .45f;
        for (int s = 0; s < mf.Storeys; s++)
        {
            float v0 = (s * Storey) + (s == 0 && mf.BaseStorey == 0 && (spec.GroundShops || spec.Facade == FacadeStyle.ShopfrontBase) ? .35f : .85f);
            float v1 = (s * Storey) + (s == 0 && mf.BaseStorey == 0 && (spec.GroundShops || spec.Facade == FacadeStyle.ShopfrontBase) ? 2.85f : 2.35f);
            if (v1 > h - .15f) continue;
            w.Quad("glass",
                face.Point(mf.From + inset, v0, -.02f), face.Point(mf.To - inset, v0, -.02f),
                face.Point(mf.To - inset, v1, -.02f), face.Point(mf.From + inset, v1, -.02f));
        }
    }

    private static void EmitPorchPost(Writer w, float x, float y)
    {
        w.Box(new Vector3(x - .13f, y - .13f, 0f), new Vector3(x + .13f, y + .13f, .42f), "plinth");
        w.Box(new Vector3(x - .09f, y - .09f, .42f), new Vector3(x + .09f, y + .09f, Storey), "trim");
    }

    private static void EmitFacadeGrammar(Writer w, FamilyBody body, ComposedBody spec, MassFace mf, MassPlan plan, int totalStoreys)
    {
        float height = mf.TopZ - mf.BaseZ;
        var face = new Face(new Vector3(mf.Origin.X, mf.Origin.Y, mf.BaseZ), mf.Along, mf.Outward);

        if (mf.Role == FaceRole.Party)
        {
            w.Facade(face, mf.To, height, [], from: mf.From, to: mf.To);
            return;
        }

        bool allowDoor = !(spec.Plan == PlanForm.RecessedPorch
            && mf.BaseStorey == 0
            && MathF.Abs(mf.Origin.Y - plan.Bounds.Y0) < .05f
            && plan.Bounds.Width >= 6f && plan.Bounds.Depth >= 7f);

        // Automatic >24 m articulation: divide long street / side-street facades into balanced architectural bays
        // separated by recessed vertical shadow slots and flanking piers so no facade reads as a monolithic slab.
        float threshold = spec.ArticulationMetres > 8f ? spec.ArticulationMetres : 24f;
        if (mf.Role is FaceRole.Street or FaceRole.SideStreet && mf.Length > threshold)
        {
            int modules = Math.Max(2, (int)MathF.Ceiling(mf.Length / MathF.Min(threshold, 20f)));
            float slotW = .65f;
            float usable = mf.Length - ((modules - 1) * slotW);
            float segW = usable / modules;
            float cursor = mf.From;
            for (int m = 0; m < modules; m++)
            {
                float segEnd = m == modules - 1 ? mf.To : cursor + segW;
                EmitFacadeSegment(w, body, spec, face, mf, cursor, segEnd, height, totalStoreys, allowDoor);
                if (m + 1 < modules)
                {
                    float s0 = segEnd;
                    float s1 = segEnd + slotW;
                    // Recessed vertical shadow joint with crisp flanking trim pilasters.
                    w.Slab(face, s0, s1, 0f, height, .22f, .42f, "reveal");
                    w.Quad("wall-end", face.Point(s0, 0f, 0f), face.Point(s0, 0f, .22f), face.Point(s0, height, .22f), face.Point(s0, height, 0f));
                    w.Quad("wall-end", face.Point(s1, 0f, .22f), face.Point(s1, 0f, 0f), face.Point(s1, height, 0f), face.Point(s1, height, .22f));
                    w.Slab(face, s0 - .18f, s0, PlinthHeight, height, -.08f, .02f, "wall-end");
                    w.Slab(face, s1, s1 + .18f, PlinthHeight, height, -.08f, .02f, "wall-end");
                    cursor = s1;
                }
            }

            return;
        }

        EmitFacadeSegment(w, body, spec, face, mf, mf.From, mf.To, height, totalStoreys, allowDoor);
    }

    private static void EmitFacadeSegment(Writer w, FamilyBody body, ComposedBody spec, Face face, MassFace mf,
        float from, float to, float height, int totalStoreys, bool allowDoor)
    {
        float span = to - from;
        if (span < .2f) return;

        bool isStreet = mf.Role == FaceRole.Street;
        bool isSide = mf.Role == FaceRole.SideStreet;
        bool isBlankable = mf.Role == FaceRole.Return && span < 2.2f;
        if (isBlankable)
        {
            w.Facade(face, to, height, [], from: from, to: to);
            return;
        }

        float bayTarget = body.BayMetres > 1.5f ? body.BayMetres : 3.2f;
        int bays = Math.Max(1, (int)MathF.Round(span / bayTarget));
        float bay = span / bays;
        bool hasGround = mf.BaseStorey == 0;
        bool shopsOnGround = hasGround && (isStreet || isSide) && (spec.GroundShops || spec.Facade == FacadeStyle.ShopfrontBase);
        bool emitInlineBalconies = !spec.Industrial && !(!spec.GroundShops && spec.Facade != FacadeStyle.ShopfrontBase && totalStoreys <= 3);

        switch (spec.Facade)
        {
            case FacadeStyle.RibbonBand:
                EmitRibbonFacade(w, face, from, to, height, mf.Storeys, bays, bay, isStreet, shopsOnGround, hasGround, spec.Balconies && emitInlineBalconies, mf.BaseStorey, spec.HasCladdingSplit, allowDoor, spec.Industrial);
                break;
            case FacadeStyle.GridFrame:
                EmitGridFrameFacade(w, face, from, to, height, mf.Storeys, bays, bay, isStreet, shopsOnGround, hasGround, spec.Balconies && emitInlineBalconies, mf.BaseStorey, spec.HasCladdingSplit, allowDoor, spec.Industrial);
                break;
            case FacadeStyle.TimberBatten:
                EmitTimberBattenFacade(w, face, from, to, height, mf.Storeys, bays, bay, isStreet, isSide, shopsOnGround, hasGround, mf.Mirrored, spec.Balconies, emitInlineBalconies, spec.Rhythm, spec.HasCladdingSplit, mf.BaseStorey, allowDoor, spec.Industrial);
                break;
            case FacadeStyle.ArticulatedBrick:
                EmitArticulatedBrickFacade(w, face, from, to, height, mf.Storeys, bays, bay, isStreet, isSide, shopsOnGround, hasGround, mf.Mirrored, spec.Balconies, emitInlineBalconies, spec.Rhythm, spec.HasCladdingSplit, mf.BaseStorey, allowDoor, spec.Industrial);
                break;
            case FacadeStyle.ShopfrontBase:
            case FacadeStyle.PunchedBay:
            default:
                EmitPunchedFacade(w, face, from, to, height, mf.Storeys, bays, bay, isStreet, isSide, shopsOnGround, hasGround, mf.Mirrored, spec.Balconies, emitInlineBalconies, spec.Rhythm, spec.HasCladdingSplit, mf.BaseStorey, allowDoor, spec.Industrial);
                break;
        }
    }

    private static void EmitPunchedFacade(Writer w, Face face, float from, float to, float height,
        int storeys, int bays, float bay, bool isStreet, bool isSide, bool shopsOnGround, bool hasGround, bool mirrored,
        bool balconies, bool emitInlineBalconies, FacadeRhythm rhythm = FacadeRhythm.Symmetric,
        bool claddingSplit = false, int baseStorey = 0, bool allowDoor = true, bool industrial = false)
    {
        var openings = new List<Opening>(bays * storeys);
        int doorBay = rhythm switch
        {
            FacadeRhythm.AsymmetricLeft => 0,
            FacadeRhythm.AsymmetricRight => bays - 1,
            FacadeRhythm.WideGlazing => bays >= 3 ? 0 : (bays == 2 && mirrored ? 1 : 0),
            _ => bays >= 3 ? bays / 2 : (bays == 2 && mirrored ? 1 : 0),
        };

        for (int s = 0; s < storeys; s++)
        {
            float baseV = s * Storey;
            bool ground = s == 0 && hasGround;
            for (int b = 0; b < bays; b++)
            {
                float u0 = from + (b * bay);
                float mid = u0 + (bay * .5f);
                if (ground && shopsOnGround)
                {
                    if (isStreet && allowDoor && bays >= 2 && b == doorBay)
                    {
                        float dw = MathF.Min(1.35f, bay * .50f);
                        openings.Add(new Opening(mid - (dw * .5f), PlinthHeight, dw, 2.40f, OpeningKind.Door));
                    }
                    else if (isStreet && allowDoor && bays == 1 && bay >= 3.2f)
                    {
                        float dw = 1.10f;
                        openings.Add(new Opening(u0 + .28f, PlinthHeight, dw, 2.40f, OpeningKind.Door));
                        openings.Add(new Opening(u0 + .28f + dw + .22f, .38f, bay - dw - .78f, 2.45f, OpeningKind.Shop));
                    }
                    else
                    {
                        float sw = MathF.Max(1.2f, bay - .48f);
                        openings.Add(new Opening(mid - (sw * .5f), .38f, sw, 2.45f, OpeningKind.Shop));
                    }
                }
                else if (ground && isStreet && allowDoor && b == doorBay)
                {
                    float dw = MathF.Min(1.25f, bay * .45f);
                    openings.Add(new Opening(mid - (dw * .5f), PlinthHeight, dw, 2.35f, OpeningKind.Door));
                }
                else if (ground && industrial && isStreet && b != doorBay && bays >= 2 && bay >= 2.8f && (b % 2 == 0 || bays <= 3))
                {
                    float rw = MathF.Min(bay - .65f, 3.8f);
                    openings.Add(new Opening(mid - (rw * .5f), .08f, rw, 2.88f, OpeningKind.Roller));
                }
                else if (isStreet || isSide || bays >= 2 || b % 2 == 0)
                {
                    bool wideGlass = rhythm == FacadeRhythm.WideGlazing && isStreet;
                    float ww = industrial
                        ? MathF.Min(bay - .65f, 2.6f)
                        : wideGlass
                            ? (ground ? MathF.Min(bay - .46f, 2.35f) : MathF.Min(bay - .68f, 1.95f))
                            : MathF.Min(bay - .95f, 1.55f);
                    if (ww < .65f) continue;
                    bool isBalcony = !industrial && balconies && !ground && isStreet && ((bays >= 3 && (b == 1 || b == bays - 2)) || (bays == 2 && bay >= 2.8f && b != doorBay));
                    float sill = isBalcony ? .12f : (industrial && !ground ? 1.05f : wideGlass && ground ? .48f : .82f);
                    float wh = isBalcony ? 2.38f : (industrial && !ground ? 1.42f : wideGlass && ground ? 2.08f : 1.78f);
                    openings.Add(new Opening(mid - (ww * .5f), baseV + sill, ww, wh, OpeningKind.Window));
                    if (isBalcony && emitInlineBalconies)
                    {
                        EmitBalcony(w, face, mid - (ww * .62f), mid + (ww * .62f), baseV, 1.05f);
                    }
                }
            }
        }

        EmitStoreyFacade(w, face, from, to, height, storeys, openings, compact: storeys >= 6, baseStorey, claddingSplit);
        if (shopsOnGround) EmitShopFascia(w, face, from, to);

        // Subtle stone string course above ground floor on multi-storey buildings.
        if (hasGround && storeys >= 2 && (isStreet || isSide))
        {
            w.Slab(face, from, to, Storey - .18f, Storey, -.08f, .02f, "trim");
        }
    }

    private static void EmitRibbonFacade(Writer w, Face face, float from, float to, float height,
        int storeys, int bays, float bay, bool isStreet, bool shopsOnGround, bool hasGround, bool balconies,
        int baseStorey = 0, bool claddingSplit = false, bool allowDoor = true, bool industrial = false)
    {
        var openings = new List<Opening>(storeys * 2);
        float margin = MathF.Min(.55f, (to - from) * .08f);
        float rw = (to - from) - (2f * margin);
        for (int s = 0; s < storeys; s++)
        {
            float baseV = s * Storey;
            bool ground = s == 0 && hasGround;
            if (ground && shopsOnGround)
            {
                int doorBay = bays / 2;
                for (int b = 0; b < bays; b++)
                {
                    float bayStart = from + (b * bay);
                    if (isStreet && allowDoor && bays >= 2 && b == doorBay)
                    {
                        float dw = MathF.Min(1.45f, bay * .50f);
                        openings.Add(new Opening(bayStart + ((bay - dw) * .5f), PlinthHeight, dw, 2.45f, OpeningKind.Door));
                    }
                    else if (isStreet && allowDoor && bays == 1 && bay >= 3.2f)
                    {
                        float dw = 1.10f;
                        openings.Add(new Opening(bayStart + .24f, PlinthHeight, dw, 2.45f, OpeningKind.Door));
                        openings.Add(new Opening(bayStart + .24f + dw + .20f, .35f, bay - dw - .68f, 2.50f, OpeningKind.Shop));
                    }
                    else
                    {
                        float u0 = bayStart + .22f;
                        float sw = MathF.Max(1.0f, bay - .44f);
                        openings.Add(new Opening(u0, .35f, sw, 2.50f, OpeningKind.Shop));
                    }
                }
            }
            else if (ground && industrial && isStreet && bays >= 2)
            {
                int doorBay = bays / 2;
                for (int b = 0; b < bays; b++)
                {
                    float u0 = from + (b * bay);
                    float mid = u0 + (bay * .5f);
                    if (b == doorBay)
                    {
                        float dw = MathF.Min(1.4f, bay * .45f);
                        openings.Add(new Opening(mid - (dw * .5f), PlinthHeight, dw, 2.40f, OpeningKind.Door));
                    }
                    else if (bay >= 2.8f && (b == 0 || b == bays - 1 || b % 2 == 0))
                    {
                        float bw = MathF.Min(bay - .65f, 3.8f);
                        openings.Add(new Opening(mid - (bw * .5f), .08f, bw, 2.88f, OpeningKind.Roller));
                    }
                }
            }
            else if (ground && isStreet)
            {
                float mid = .5f * (from + to);
                openings.Add(new Opening(mid - .75f, PlinthHeight, 1.5f, 2.40f, OpeningKind.Door));
                if (mid - 1.3f > from + margin)
                {
                    openings.Add(new Opening(from + margin, .95f, (mid - 1.15f) - (from + margin), 1.65f, OpeningKind.Window));
                }

                if (to - margin > mid + 1.3f)
                {
                    openings.Add(new Opening(mid + 1.15f, .95f, (to - margin) - (mid + 1.15f), 1.65f, OpeningKind.Window));
                }
            }
            else if (rw > 1.2f)
            {
                openings.Add(new Opening(from + margin, baseV + .95f, rw, 1.48f, OpeningKind.Window));
            }
        }

        EmitStoreyFacade(w, face, from, to, height, storeys, openings, compact: storeys >= 6, baseStorey, claddingSplit);
        if (shopsOnGround) EmitShopFascia(w, face, from, to);

        // Crisp projecting horizontal spandrel/eyebrow bands at every floor line (iconic mid-century ribbon rhythm).
        for (int s = 1; s <= storeys; s++)
        {
            float bandZ = s * Storey;
            w.Slab(face, from, to, bandZ - .22f, bandZ + .04f, -.14f, .02f, "trim");
            if (balconies && isStreet && s < storeys && (to - from) >= 10f && s % 2 == 1 && s <= 8)
            {
                float b0 = from + ((to - from) * .25f);
                float b1 = to - ((to - from) * .25f);
                EmitBalcony(w, face, b0, b1, bandZ, 1.15f);
            }
        }
    }

    private static void EmitGridFrameFacade(Writer w, Face face, float from, float to, float height,
        int storeys, int bays, float bay, bool isStreet, bool shopsOnGround, bool hasGround, bool balconies,
        int baseStorey = 0, bool claddingSplit = false, bool allowDoor = true, bool industrial = false)
    {
        var openings = new List<Opening>(bays * storeys);
        int doorBay = bays / 2;
        bool tall = storeys >= 6;
        for (int s = 0; s < storeys; s++)
        {
            float baseV = s * Storey;
            bool ground = s == 0 && hasGround;
            for (int b = 0; b < bays; b++)
            {
                float u0 = from + (b * bay);
                float pad = MathF.Min(.34f, bay * .14f);
                float ow = MathF.Max(.8f, bay - (2f * pad));
                if (ground && shopsOnGround)
                {
                    if (isStreet && allowDoor && bays >= 2 && b == doorBay)
                    {
                        float dw = MathF.Min(1.55f, ow);
                        openings.Add(new Opening(u0 + ((bay - dw) * .5f), PlinthHeight, dw, 2.45f, OpeningKind.Door));
                    }
                    else if (isStreet && allowDoor && bays == 1 && bay >= 3.2f)
                    {
                        float dw = 1.10f;
                        openings.Add(new Opening(u0 + pad, PlinthHeight, dw, 2.45f, OpeningKind.Door));
                        openings.Add(new Opening(u0 + pad + dw + .20f, .32f, MathF.Max(.8f, ow - dw - .20f), 2.55f, OpeningKind.Shop));
                    }
                    else
                    {
                        openings.Add(new Opening(u0 + pad, .32f, ow, 2.55f, OpeningKind.Shop));
                    }
                }
                else if (ground && isStreet && allowDoor && b == doorBay)
                {
                    float dw = MathF.Min(1.6f, ow);
                    openings.Add(new Opening(u0 + ((bay - dw) * .5f), PlinthHeight, dw, 2.45f, OpeningKind.Door));
                }
                else if (ground && industrial && isStreet && bays >= 2 && ow >= 2.2f && (b % 2 == 0 || bays <= 3))
                {
                    openings.Add(new Opening(u0 + pad, .08f, MathF.Min(ow, 3.8f), 2.88f, OpeningKind.Roller));
                }
                else
                {
                    // Floor-to-ceiling contemporary glazing inside the structural grid.
                    float sill = industrial && !ground ? 1.05f : .38f;
                    float wh = industrial && !ground ? 1.48f : 2.28f;
                    openings.Add(new Opening(u0 + pad, baseV + sill, ow, wh, OpeningKind.Window));
                    if (!industrial && balconies && !ground && isStreet && (!tall || (s % 2 == 0 && s <= 12)) && (b + s) % 3 == 0 && ow >= 1.5f)
                    {
                        EmitBalcony(w, face, u0 + pad, u0 + pad + ow, baseV, 1.05f);
                    }
                }
            }
        }

        EmitStoreyFacade(w, face, from, to, height, storeys, openings, compact: tall, baseStorey, claddingSplit);
        if (shopsOnGround) EmitShopFascia(w, face, from, to);

        // Projecting structural grid: crisp vertical piers + horizontal slab-edge fins.
        for (int b = 0; b <= bays; b++)
        {
            float u = from + (b * bay);
            float u0 = MathF.Max(from, u - .16f);
            float u1 = MathF.Min(to, u + .16f);
            w.Slab(face, u0, u1, PlinthHeight, height, -.20f, .02f, "wall-end");
        }

        for (int s = 1; s <= storeys; s++)
        {
            float z = s * Storey;
            w.Slab(face, from, to, z - .22f, z + .02f, -.22f, .02f, "trim");
        }
    }

    /// <summary>
    /// Storey-band facade emitter: builds walls one storey at a time (spandrel + header + piers) in
    /// O(bays * storeys) quads rather than the Cartesian O(bays * storeys^2) grid used for 2-storey houses,
    /// keeping 10-storey perimeter rings and 30-storey towers under ~15k vertices.
    /// </summary>
    private static void EmitStoreyFacade(Writer w, Face face, float from, float to, float height, int storeys,
        List<Opening> openings, bool compact, int baseStorey = 0, bool claddingSplit = false)
    {
        if (openings.Count == 0)
        {
            for (int s = 0; s < storeys; s++)
            {
                float vLow = s * Storey;
                float vHigh = s == storeys - 1 ? height : (s + 1) * Storey;
                string wallPart = claddingSplit && (s + baseStorey) >= 1 ? "wall-end" : "wall";
                w.Quad(wallPart, face.Point(from, vLow), face.Point(to, vLow), face.Point(to, vHigh), face.Point(from, vHigh));
            }

            return;
        }

        var row = new List<Opening>(16);
        for (int s = 0; s < storeys; s++)
        {
            float vLow = s * Storey;
            float vHigh = s == storeys - 1 ? height : (s + 1) * Storey;
            string wallPart = claddingSplit && (s + baseStorey) >= 1 ? "wall-end" : "wall";
            row.Clear();
            for (int i = 0; i < openings.Count; i++)
            {
                Opening o = openings[i];
                if (o.V >= vLow - 1e-3f && o.V < vHigh - 1e-3f) row.Add(o);
            }

            if (row.Count == 0)
            {
                w.Quad(wallPart, face.Point(from, vLow), face.Point(to, vLow), face.Point(to, vHigh), face.Point(from, vHigh));
                continue;
            }

            row.Sort((a, b) => a.U.CompareTo(b.U));

            // Check if all openings in this storey share the same sill and lintel for optimal continuous bands.
            bool uniform = true;
            float uV0 = row[0].V, uV1 = row[0].V + row[0].H;
            for (int i = 1; i < row.Count; i++)
            {
                if (MathF.Abs(row[i].V - uV0) > 1e-3f || MathF.Abs((row[i].V + row[i].H) - uV1) > 1e-3f)
                {
                    uniform = false;
                    break;
                }
            }

            if (uniform)
            {
                if (uV0 > vLow + 1e-3f)
                {
                    w.Quad(wallPart, face.Point(from, vLow), face.Point(to, vLow), face.Point(to, uV0), face.Point(from, uV0));
                }

                if (uV1 < vHigh - 1e-3f)
                {
                    w.Quad(wallPart, face.Point(from, uV1), face.Point(to, uV1), face.Point(to, vHigh), face.Point(from, vHigh));
                }

                float cursor = from;
                foreach (Opening o in row)
                {
                    if (o.U > cursor + 1e-3f)
                    {
                        w.Quad(wallPart, face.Point(cursor, uV0), face.Point(o.U, uV0), face.Point(o.U, uV1), face.Point(cursor, uV1));
                    }

                    cursor = MathF.Max(cursor, o.U + o.W);
                }

                if (to > cursor + 1e-3f)
                {
                    w.Quad(wallPart, face.Point(cursor, uV0), face.Point(to, uV0), face.Point(to, uV1), face.Point(cursor, uV1));
                }
            }
            else
            {
                float cursor = from;
                foreach (Opening o in row)
                {
                    if (o.U > cursor + 1e-3f)
                    {
                        w.Quad(wallPart, face.Point(cursor, vLow), face.Point(o.U, vLow), face.Point(o.U, vHigh), face.Point(cursor, vHigh));
                    }

                    float o1 = o.U + o.W;
                    if (o.V > vLow + 1e-3f)
                    {
                        w.Quad(wallPart, face.Point(o.U, vLow), face.Point(o1, vLow), face.Point(o1, o.V), face.Point(o.U, o.V));
                    }

                    if (o.V + o.H < vHigh - 1e-3f)
                    {
                        w.Quad(wallPart, face.Point(o.U, o.V + o.H), face.Point(o1, o.V + o.H), face.Point(o1, vHigh), face.Point(o.U, vHigh));
                    }

                    cursor = MathF.Max(cursor, o1);
                }

                if (to > cursor + 1e-3f)
                {
                    w.Quad(wallPart, face.Point(cursor, vLow), face.Point(to, vLow), face.Point(to, vHigh), face.Point(cursor, vHigh));
                }
            }

            // Emit recessed panes / doors (skipping redundant 3D sill/mullion boxes on tall compact upper storeys).
            foreach (Opening o in row)
            {
                if (o.Kind == OpeningKind.Door) w.StreetDoor(face, o.U, o.U + o.W, o.V);
                bool solid = o.Kind is OpeningKind.Door or OpeningKind.Roller;
                float depth = Reveal + (solid ? .05f : 0f);
                (float, float)[] c = [(o.U, o.V), (o.U + o.W, o.V), (o.U + o.W, o.V + o.H), (o.U, o.V + o.H)];
                for (int k = 0; k < 4; k++)
                {
                    (float p, float q) = c[k];
                    (float r, float sv) = c[(k + 1) % 4];
                    w.Quad("trim", face.Point(p, q), face.Point(r, sv), face.Point(r, sv, depth), face.Point(p, q, depth));
                }

                w.Quad(solid ? "door" : "glass",
                    face.Point(o.U, o.V, depth), face.Point(o.U + o.W, o.V, depth),
                    face.Point(o.U + o.W, o.V + o.H, depth), face.Point(o.U, o.V + o.H, depth));

                if (!compact && o.Kind == OpeningKind.Window)
                {
                    w.Slab(face, o.U - .06f, o.U + o.W + .06f, o.V - .07f, o.V, -.06f, .02f, "trim");
                }

                if (!compact && o.Kind == OpeningKind.Roller)
                {
                    for (int rib = 1; rib <= 3; rib++)
                    {
                        float rv = o.V + (o.H * rib / 4f);
                        w.Slab(face, o.U + .04f, o.U + o.W - .04f, rv - .03f, rv + .03f, depth - .05f, depth, "metal");
                    }
                }

                if (!compact && o.Kind is OpeningKind.Shop or OpeningKind.Window && o.W > 1.8f)
                {
                    int mCount = Math.Min(4, (int)MathF.Round(o.W / 1.8f) - 1);
                    for (int m = 1; m <= mCount; m++)
                    {
                        float at = o.U + (o.W * m / (mCount + 1));
                        w.Slab(face, at - .035f, at + .035f, o.V, o.V + o.H, depth - .07f, depth, "frame");
                    }
                }
            }
        }
    }

    private static void EmitTimberBattenFacade(Writer w, Face face, float from, float to, float height,
        int storeys, int bays, float bay, bool isStreet, bool isSide, bool shopsOnGround, bool hasGround, bool mirrored,
        bool balconies, bool emitInlineBalconies, FacadeRhythm rhythm = FacadeRhythm.Symmetric,
        bool claddingSplit = false, int baseStorey = 0, bool allowDoor = true, bool industrial = false)
    {
        // Warm residential punched openings dressed with crisp vertical batten fins between bays.
        EmitPunchedFacade(w, face, from, to, height, storeys, bays, bay, isStreet, isSide, shopsOnGround, hasGround, mirrored,
            balconies, emitInlineBalconies, rhythm, claddingSplit, baseStorey, allowDoor, industrial);

        float startZ = shopsOnGround ? Storey : PlinthHeight;
        for (int b = 0; b <= bays; b++)
        {
            float u = from + (b * bay);
            float u0 = MathF.Max(from, u - .09f);
            float u1 = MathF.Min(to, u + .09f);
            w.Slab(face, u0, u1, startZ, height, -.14f, .02f, "door");
            // Secondary paired batten beside each main pier on wider bays.
            if (b < bays && bay >= 3.0f)
            {
                float sub = u + .26f;
                if (sub + .06f < from + ((b + 1) * bay))
                {
                    w.Slab(face, sub - .04f, sub + .04f, startZ, height, -.11f, .02f, "door");
                }
            }
        }
    }

    private static void EmitArticulatedBrickFacade(Writer w, Face face, float from, float to, float height,
        int storeys, int bays, float bay, bool isStreet, bool isSide, bool shopsOnGround, bool hasGround, bool mirrored,
        bool balconies, bool emitInlineBalconies, FacadeRhythm rhythm = FacadeRhythm.Symmetric,
        bool claddingSplit = false, int baseStorey = 0, bool allowDoor = true, bool industrial = false)
    {
        EmitPunchedFacade(w, face, from, to, height, storeys, bays, bay, isStreet, isSide, shopsOnGround, hasGround, mirrored,
            balconies, emitInlineBalconies, rhythm, claddingSplit, baseStorey, allowDoor, industrial);

        // Rhythmic projecting brick piers every 2 bays + corbelled belt courses.
        int step = bays >= 4 ? 2 : 1;
        for (int b = 0; b <= bays; b += step)
        {
            float u = from + (b * bay);
            float u0 = MathF.Max(from, u - .18f);
            float u1 = MathF.Min(to, u + .18f);
            w.Slab(face, u0, u1, PlinthHeight, height, -.12f, .02f, "wall-end");
        }

        for (int s = 1; s < storeys; s++)
        {
            float z = s * Storey;
            w.Slab(face, from, to, z - .14f, z + .04f, -.10f, .02f, "trim");
        }

        // Top eaves cornice band.
        w.Slab(face, from, to, height - .28f, height, -.18f, .02f, "trim");
    }

    private static void EmitShopFascia(Writer w, Face face, float from, float to)
    {
        w.Slab(face, from, to, 2.88f, 3.24f, -.14f, .02f, "trim");
        w.Slab(face, from, to, 2.82f, 2.88f, -.24f, .02f, "metal");
    }

    private static void EmitBalcony(Writer w, Face face, float u0, float u1, float floorZ, float depth)
    {
        // Floor slab + glass guardrail + slender top handrail.
        w.Slab(face, u0, u1, floorZ - .14f, floorZ + .04f, -depth, .04f, "trim");
        w.Slab(face, u0, u1, floorZ + .04f, floorZ + 1.02f, -depth, -depth + .06f, "glass");
        w.Slab(face, u0, u0 + .06f, floorZ + .04f, floorZ + 1.02f, -depth, .02f, "glass");
        w.Slab(face, u1 - .06f, u1, floorZ + .04f, floorZ + 1.02f, -depth, .02f, "glass");
        w.Slab(face, u0 - .02f, u1 + .02f, floorZ + 1.02f, floorZ + 1.08f, -depth - .02f, -depth + .06f, "metal");
    }

    // -------------------------------------------------------------------------
    // Stage 2B — RoofGrammar (12 composable roof forms)
    // -------------------------------------------------------------------------

    internal static bool TryComposedRoofSlopeZ(MassRoofDeck deck, float x, float y, out float surfaceZ, out float ridgeY, out float rise)
    {
        MassRect r = deck.Footprint;
        float x0 = r.X0, x1 = r.X1, y0 = r.Y0, y1 = r.Y1, cy = r.CenterY, width = r.Width, depth = r.Depth, z = deck.EavesZ;
        bool leftAtt = deck.Attached.HasFlag(AttachedSides.Left);
        bool rightAtt = deck.Attached.HasFlag(AttachedSides.Right);
        float pitch = deck.PitchDegrees > 0f ? deck.PitchDegrees : 28f;
        switch (deck.Roof)
        {
            case ComposedRoof.SideGable:
                {
                    ridgeY = cy;
                    rise = MathF.Min((depth * .5f) * MathF.Tan(pitch * MathF.PI / 180f), 4.8f);
                    float t = 1f - MathF.Min(1f, MathF.Abs(y - cy) / MathF.Max(depth * .5f, .5f));
                    surfaceZ = z + (rise * t) + .22f;
                    return true;
                }

            case ComposedRoof.HalfHip:
                {
                    ridgeY = cy;
                    rise = MathF.Min((depth * .5f) * MathF.Tan(pitch * MathF.PI / 180f), 4.8f);
                    float gLeft = leftAtt ? x0 : x0 - .28f;
                    float gRight = rightAtt ? x1 : x1 + .28f;
                    float zHip = z + (rise * (1f - .36f));
                    float hipInset = MathF.Min((gRight - gLeft) * .20f, (cy - y0) * .5f);
                    float rx0 = leftAtt ? gLeft : gLeft + hipInset;
                    float rx1 = rightAtt ? gRight : gRight - hipInset;
                    if (rx1 < rx0) rx0 = rx1 = .5f * (rx0 + rx1);
                    float zY = z + (rise * (1f - MathF.Min(1f, MathF.Abs(y - cy) / MathF.Max(depth * .5f, .5f))));
                    float zL = !leftAtt && rx0 > gLeft + .02f && x < rx0
                        ? zHip + ((z + rise - zHip) * Math.Clamp((x - gLeft) / MathF.Max(rx0 - gLeft, .05f), 0f, 1f))
                        : float.PositiveInfinity;
                    float zR = !rightAtt && gRight > rx1 + .02f && x > rx1
                        ? zHip + ((z + rise - zHip) * Math.Clamp((gRight - x) / MathF.Max(gRight - rx1, .05f), 0f, 1f))
                        : float.PositiveInfinity;
                    surfaceZ = MathF.Min(zY, MathF.Min(zL, zR));
                    return true;
                }

            case ComposedRoof.Gambrel:
                {
                    ridgeY = cy;
                    float hd = depth * .5f;
                    rise = MathF.Min(hd * MathF.Tan(Math.Clamp(pitch + 8f, 28f, 44f) * MathF.PI / 180f), 4.8f);
                    float ky0 = y0 + (hd * .44f);
                    float ky1 = y1 - (hd * .44f);
                    float zKnuckle = z + (rise * .68f);
                    float zRidge = z + rise;
                    if (y < ky0) surfaceZ = z + ((zKnuckle - z) * Math.Clamp((y - y0) / MathF.Max(ky0 - y0, .3f), 0f, 1f));
                    else if (y <= cy) surfaceZ = zKnuckle + ((zRidge - zKnuckle) * Math.Clamp((y - ky0) / MathF.Max(cy - ky0, .3f), 0f, 1f));
                    else if (y <= ky1) surfaceZ = zRidge + ((zKnuckle - zRidge) * Math.Clamp((y - cy) / MathF.Max(ky1 - cy, .3f), 0f, 1f));
                    else surfaceZ = zKnuckle + ((z - zKnuckle) * Math.Clamp((y - ky1) / MathF.Max(y1 - ky1, .3f), 0f, 1f));
                    surfaceZ += .20f;
                    return true;
                }

            case ComposedRoof.Saltbox:
                {
                    ridgeY = y0 + (depth * .36f);
                    float fRun = MathF.Max(.5f, ridgeY - y0);
                    float bRun = MathF.Max(.5f, y1 - ridgeY);
                    rise = MathF.Min(fRun * MathF.Tan(Math.Clamp(pitch + 4f, 22f, 42f) * MathF.PI / 180f), 4.6f);
                    float t = y <= ridgeY
                        ? 1f - MathF.Min(1f, (ridgeY - y) / fRun)
                        : 1f - MathF.Min(1f, (y - ridgeY) / bRun);
                    surfaceZ = z + (rise * t) + .22f;
                    return true;
                }

            case ComposedRoof.Hipped:
                {
                    ridgeY = cy;
                    float halfSpan = MathF.Min(width, depth) * .5f;
                    rise = MathF.Min(halfSpan * MathF.Tan(pitch * MathF.PI / 180f), 4.6f);
                    float ax0 = x0 - (leftAtt ? 0f : .38f);
                    float ax1 = x1 + (rightAtt ? 0f : .38f);
                    float ay0 = y0 - .38f;
                    float ay1 = y1 + .38f;
                    float hipX = MathF.Min((ax1 - ax0) * .32f, (ay1 - ay0) * .5f);
                    float rx0 = leftAtt ? ax0 : ax0 + hipX;
                    float rx1 = rightAtt ? ax1 : ax1 - hipX;
                    if (rx1 < rx0) rx0 = rx1 = .5f * (ax0 + ax1);
                    float zY = z + (rise * (1f - MathF.Min(1f, MathF.Abs(y - cy) / MathF.Max((ay1 - ay0) * .5f, .5f))));
                    float zL = rx0 > ax0 + .05f && x < rx0
                        ? z + (rise * Math.Clamp((x - ax0) / MathF.Max(rx0 - ax0, .05f), 0f, 1f))
                        : float.PositiveInfinity;
                    float zR = ax1 > rx1 + .05f && x > rx1
                        ? z + (rise * Math.Clamp((ax1 - x) / MathF.Max(ax1 - rx1, .05f), 0f, 1f))
                        : float.PositiveInfinity;
                    surfaceZ = MathF.Min(zY, MathF.Min(zL, zR));
                    return true;
                }

            case ComposedRoof.FrontGable:
                {
                    ridgeY = cy;
                    rise = MathF.Min((width * .5f) * MathF.Tan(pitch * MathF.PI / 180f), 4.8f);
                    float ridgeX = deck.PairHalf > 0 ? x1 : deck.PairHalf < 0 ? x0 : r.CenterX;
                    float t = x <= ridgeX
                        ? 1f - MathF.Min(1f, (ridgeX - x) / MathF.Max(ridgeX - x0, .5f))
                        : 1f - MathF.Min(1f, (x - ridgeX) / MathF.Max(x1 - ridgeX, .5f));
                    surfaceZ = z + (rise * t) + .22f;
                    return true;
                }

            default:
                surfaceZ = z;
                ridgeY = cy;
                rise = 0f;
                return false;
        }
    }

    private static void EmitRoofGrammar(Writer w, FamilyBody body, MassRoofDeck deck, bool far)
    {
        MassRect r = deck.Footprint;
        float x0 = r.X0, x1 = r.X1, y0 = r.Y0, y1 = r.Y1;
        float cx = r.CenterX, cy = r.CenterY;
        float width = r.Width, depth = r.Depth;
        float z = deck.EavesZ;
        bool leftAtt = deck.Attached.HasFlag(AttachedSides.Left);
        bool rightAtt = deck.Attached.HasFlag(AttachedSides.Right);
        float pitch = deck.PitchDegrees > 0f ? deck.PitchDegrees : 28f;

        switch (deck.Roof)
        {
            case ComposedRoof.FlatParapet:
                {
                    float parH = body.ParapetMetres > 0f ? body.ParapetMetres : .65f;
                    w.Box(new Vector3(x0 + .08f, y0 + .08f, z - .18f), new Vector3(x1 - .08f, y1 - .08f, z + .04f), "membrane");
                    w.Box(new Vector3(x0, y0, z), new Vector3(x1, y0 + .24f, z + parH), "wall");
                    w.Box(new Vector3(x0, y1 - .24f, z), new Vector3(x1, y1, z + (parH * .75f)), "wall");
                    w.Box(new Vector3(x0, y0 + .24f, z), new Vector3(x0 + .24f, y1 - .24f, z + (parH * .8f)), "wall");
                    w.Box(new Vector3(x1 - .24f, y0 + .24f, z), new Vector3(x1, y1 - .24f, z + (parH * .8f)), "wall");
                    if (!far)
                    {
                        float cLeft = leftAtt ? x0 : x0 - .04f;
                        float cRight = rightAtt ? x1 : x1 + .04f;
                        w.Box(new Vector3(cLeft, y0 - .05f, z + parH), new Vector3(cRight, y0 + .29f, z + parH + .08f), "trim");
                        w.Box(new Vector3(cLeft, y1 - .29f, z + (parH * .75f)), new Vector3(cRight, y1 + .05f, z + (parH * .75f) + .07f), "trim");
                    }

                    break;
                }

            case ComposedRoof.SideGable:
                {
                    // Ridge parallel to street (along X), positioned over [x0, x1] x [y0, y1].
                    float rise = MathF.Min((depth * .5f) * MathF.Tan(pitch * MathF.PI / 180f), 4.8f);
                    float eaves = .35f;
                    float gLeft = leftAtt ? x0 : x0 - .28f;
                    float gRight = rightAtt ? x1 : x1 + .28f;
                    float thick = .22f;

                    // Gable end triangles at x0 and x1.
                    w.Polygon("wall", [new(x0, y1, z), new(x0, y0, z), new(x0, cy, z + rise)]);
                    w.Polygon("wall", [new(x1, y0, z), new(x1, y1, z), new(x1, cy, z + rise)]);

                    // Twin pitched roof slabs extruded along X from gLeft to gRight.
                    float drop = eaves * (rise / MathF.Max(depth * .5f, .5f));
                    Span<Vector2> roofProfile =
                    [
                        new(y0 - eaves, z - drop),
                    new(cy, z + rise),
                    new(y1 + eaves, z - drop),
                    new(y1 + eaves, z - drop + thick),
                    new(cy, z + rise + thick),
                    new(y0 - eaves, z - drop + thick),
                ];
                    // Split into two convex quads so Prism stays strictly convex.
                    w.Prism([new(y0 - eaves, z - drop), new(cy, z + rise), new(cy, z + rise + thick), new(y0 - eaves, z - drop + thick)], gLeft, gRight, "roof");
                    w.Prism([new(cy, z + rise), new(y1 + eaves, z - drop), new(y1 + eaves, z - drop + thick), new(cy, z + rise + thick)], gLeft, gRight, "roof");

                    // Party wall upstands if attached.
                    if (leftAtt) w.Prism([new(y0, z), new(cy, z + rise + .35f), new(y1, z)], x0, x0 + .16f, "wall-end");
                    if (rightAtt) w.Prism([new(y0, z), new(cy, z + rise + .35f), new(y1, z)], x1 - .16f, x1, "wall-end");

                    if (!far)
                    {
                        w.Box(new Vector3(gLeft, cy - .10f, z + rise + thick - .02f), new Vector3(gRight, cy + .10f, z + rise + thick + .09f), "trim");
                        w.Box(new Vector3(gLeft, y0 - eaves - .05f, z - drop - .04f), new Vector3(gRight, y0 - eaves + .04f, z - drop + thick), "trim");
                        w.Box(new Vector3(gLeft, y1 + eaves - .04f, z - drop - .04f), new Vector3(gRight, y1 + eaves + .05f, z - drop + thick), "trim");
                    }

                    break;
                }

            case ComposedRoof.FrontGable:
                {
                    // Ridge perpendicular to street (along Y), supporting single or paired gables.
                    float rise = MathF.Min((width * .5f) * MathF.Tan(pitch * MathF.PI / 180f), 4.8f);
                    float ridgeX = deck.PairHalf > 0 ? x1 : deck.PairHalf < 0 ? x0 : cx;
                    float eavesL = leftAtt ? 0f : .28f;
                    float eavesR = rightAtt ? 0f : .28f;
                    float yFront = y0 - .32f;
                    float yBack = y1 + .32f;
                    float thick = .22f;

                    // Front & back gable wall triangles.
                    w.Polygon("wall", [new(x0, y0, z), new(x1, y0, z), new(ridgeX, y0, z + rise)]);
                    w.Polygon("wall", [new(x1, y1, z), new(x0, y1, z), new(ridgeX, y1, z + rise)]);

                    // Left slope (x0 - eavesL up to ridgeX) & right slope (ridgeX down to x1 + eavesR).
                    float dropL = eavesL * (rise / MathF.Max(ridgeX - x0, .5f));
                    float dropR = eavesR * (rise / MathF.Max(x1 - ridgeX, .5f));
                    if (ridgeX > x0 + .1f)
                    {
                        EmitSlopeAlongY(w, x0 - eavesL, z - dropL, ridgeX, z + rise, yFront, yBack, thick, "roof");
                    }

                    if (x1 > ridgeX + .1f)
                    {
                        EmitSlopeAlongY(w, ridgeX, z + rise, x1 + eavesR, z - dropR, yFront, yBack, thick, "roof");
                    }

                    if (!far)
                    {
                        float rcx0 = MathF.Max(leftAtt ? x0 : float.NegativeInfinity, ridgeX - .10f);
                        float rcx1 = MathF.Min(rightAtt ? x1 : float.PositiveInfinity, ridgeX + .10f);
                        if (rcx1 > rcx0 + .02f)
                        {
                            w.Box(new Vector3(rcx0, yFront, z + rise + thick - .02f), new Vector3(rcx1, yBack, z + rise + thick + .09f), "trim");
                        }

                        if (!leftAtt && ridgeX > x0 + .1f)
                        {
                            w.Box(new Vector3(x0 - eavesL - .05f, yFront, z - dropL - .04f), new Vector3(x0 - eavesL + .04f, yBack, z - dropL + thick), "trim");
                        }

                        if (!rightAtt && x1 > ridgeX + .1f)
                        {
                            w.Box(new Vector3(x1 + eavesR - .04f, yFront, z - dropR - .04f), new Vector3(x1 + eavesR + .05f, yBack, z - dropR + thick), "trim");
                        }
                    }

                    break;
                }

            case ComposedRoof.Hipped:
                {
                    float halfSpan = MathF.Min(width, depth) * .5f;
                    float rise = MathF.Min(halfSpan * MathF.Tan(pitch * MathF.PI / 180f), 4.6f);
                    float eL = leftAtt ? 0f : .38f;
                    float eR = rightAtt ? 0f : .38f;
                    float eFB = .38f;
                    float ax0 = x0 - eL, ax1 = x1 + eR, ay0 = y0 - eFB, ay1 = y1 + eFB;
                    float hipX = MathF.Min((ax1 - ax0) * .32f, (ay1 - ay0) * .5f);
                    float rx0 = leftAtt ? ax0 : ax0 + hipX;
                    float rx1 = rightAtt ? ax1 : ax1 - hipX;
                    if (rx1 < rx0) rx0 = rx1 = .5f * (ax0 + ax1);

                    Vector3 fl = new(ax0, ay0, z), fr = new(ax1, ay0, z), br = new(ax1, ay1, z), bl = new(ax0, ay1, z);
                    Vector3 rl = new(rx0, cy, z + rise), rr = new(rx1, cy, z + rise);

                    // Four outward-facing hip slopes + underside soffit.
                    w.Polygon("roof", [fl, fr, rr, rl]);
                    w.Polygon("roof", [br, bl, rl, rr]);
                    if (rx0 > ax0 + .05f) w.Polygon("roof", [bl, fl, rl]);
                    else w.Polygon("wall", [bl, fl, rl]);
                    if (ax1 > rx1 + .05f) w.Polygon("roof", [fr, br, rr]);
                    else w.Polygon("wall", [fr, br, rr]);
                    w.Polygon("trim", [fl, bl, br, fr]);

                    if (!far)
                    {
                        if (rx1 > rx0 + .1f)
                        {
                            w.Box(new Vector3(rx0, cy - .10f, z + rise - .02f), new Vector3(rx1, cy + .10f, z + rise + .09f), "trim");
                        }

                        w.Box(new Vector3(ax0, ay0 - .05f, z - .04f), new Vector3(ax1, ay0 + .04f, z + .10f), "trim");
                        w.Box(new Vector3(ax0, ay1 - .04f, z - .04f), new Vector3(ax1, ay1 + .05f, z + .10f), "trim");
                    }

                    break;
                }

            case ComposedRoof.HalfHip:
                {
                    float rise = MathF.Min((depth * .5f) * MathF.Tan(pitch * MathF.PI / 180f), 4.8f);
                    float eaves = .35f;
                    float gLeft = leftAtt ? x0 : x0 - .28f;
                    float gRight = rightAtt ? x1 : x1 + .28f;
                    float ay0 = y0 - eaves, ay1 = y1 + eaves;
                    float drop = eaves * (rise / MathF.Max(depth * .5f, .5f));
                    float zEaves = z - drop;
                    float clipFrac = .36f;
                    float zHip = z + (rise * (1f - clipFrac));
                    float hay0 = cy - ((cy - y0) * clipFrac);
                    float hay1 = cy + ((y1 - cy) * clipFrac);
                    float hipInset = MathF.Min((gRight - gLeft) * .20f, (cy - y0) * .5f);
                    float rx0 = leftAtt ? gLeft : gLeft + hipInset;
                    float rx1 = rightAtt ? gRight : gRight - hipInset;
                    if (rx1 < rx0) rx0 = rx1 = .5f * (rx0 + rx1);

                    // Strictly convex coplanar front and back roof slopes.
                    var frontPts = new List<Vector3>(6) { new(gLeft, ay0, zEaves), new(gRight, ay0, zEaves) };
                    if (!rightAtt && rx1 < gRight - .02f) frontPts.Add(new(gRight, hay0, zHip));
                    frontPts.Add(new(rx1, cy, z + rise));
                    if (rx0 < rx1 - .01f) frontPts.Add(new(rx0, cy, z + rise));
                    if (!leftAtt && rx0 > gLeft + .02f) frontPts.Add(new(gLeft, hay0, zHip));
                    w.Polygon("roof", frontPts.ToArray());

                    var backPts = new List<Vector3>(6) { new(gRight, ay1, zEaves), new(gLeft, ay1, zEaves) };
                    if (!leftAtt && rx0 > gLeft + .02f) backPts.Add(new(gLeft, hay1, zHip));
                    backPts.Add(new(rx0, cy, z + rise));
                    if (rx1 > rx0 + .01f) backPts.Add(new(rx1, cy, z + rise));
                    if (!rightAtt && rx1 < gRight - .02f) backPts.Add(new(gRight, hay1, zHip));
                    w.Polygon("roof", backPts.ToArray());

                    if (!leftAtt && rx0 > gLeft + .02f)
                    {
                        w.Polygon("roof", [new(gLeft, hay1, zHip), new(gLeft, hay0, zHip), new(rx0, cy, z + rise)]);
                        float t = (x0 - gLeft) / MathF.Max(rx0 - gLeft, .05f);
                        float zWallTop = zHip + ((z + rise - zHip) * t);
                        float wy0 = hay0 + ((cy - hay0) * t);
                        float wy1 = hay1 - ((hay1 - cy) * t);
                        w.Polygon("wall", [new(x0, y1, z), new(x0, y0, z), new(x0, wy0, zWallTop), new(x0, wy1, zWallTop)]);
                    }
                    else
                    {
                        w.Polygon("wall", [new(x0, y1, z), new(x0, y0, z), new(x0, cy, z + rise)]);
                    }

                    if (!rightAtt && gRight > rx1 + .02f)
                    {
                        w.Polygon("roof", [new(gRight, hay0, zHip), new(gRight, hay1, zHip), new(rx1, cy, z + rise)]);
                        float t = (gRight - x1) / MathF.Max(gRight - rx1, .05f);
                        float zWallTop = zHip + ((z + rise - zHip) * t);
                        float wy0 = hay0 + ((cy - hay0) * t);
                        float wy1 = hay1 - ((hay1 - cy) * t);
                        w.Polygon("wall", [new(x1, y0, z), new(x1, y1, z), new(x1, wy1, zWallTop), new(x1, wy0, zWallTop)]);
                    }
                    else
                    {
                        w.Polygon("wall", [new(x1, y0, z), new(x1, y1, z), new(x1, cy, z + rise)]);
                    }

                    w.Polygon("trim", [new(gLeft, ay0, zEaves), new(gLeft, ay1, zEaves), new(gRight, ay1, zEaves), new(gRight, ay0, zEaves)]);

                    if (leftAtt) w.Prism([new(y0, z), new(cy, z + rise + .30f), new(y1, z)], x0, x0 + .16f, "wall-end");
                    if (rightAtt) w.Prism([new(y0, z), new(cy, z + rise + .30f), new(y1, z)], x1 - .16f, x1, "wall-end");

                    if (!far)
                    {
                        if (rx1 > rx0 + .1f)
                        {
                            w.Box(new Vector3(rx0, cy - .10f, z + rise - .02f), new Vector3(rx1, cy + .10f, z + rise + .09f), "trim");
                        }

                        w.Box(new Vector3(gLeft, ay0 - .05f, zEaves - .04f), new Vector3(gRight, ay0 + .04f, zEaves + .10f), "trim");
                        w.Box(new Vector3(gLeft, ay1 - .04f, zEaves - .04f), new Vector3(gRight, ay1 + .05f, zEaves + .10f), "trim");
                    }

                    break;
                }

            case ComposedRoof.Gambrel:
                {
                    float hd = depth * .5f;
                    float ky0 = y0 + (hd * .44f);
                    float ky1 = y1 - (hd * .44f);
                    float totalRise = MathF.Min(hd * MathF.Tan(Math.Clamp(pitch + 8f, 28f, 44f) * MathF.PI / 180f), 4.8f);
                    float zKnuckle = z + (totalRise * .68f);
                    float zRidge = z + totalRise;
                    float eaves = .30f;
                    float drop = eaves * ((zKnuckle - z) / MathF.Max(ky0 - y0, .3f));
                    float zEaves = z - drop;
                    float ay0 = y0 - eaves, ay1 = y1 + eaves;
                    float gLeft = leftAtt ? x0 : x0 - .26f;
                    float gRight = rightAtt ? x1 : x1 + .26f;
                    float thick = .20f;

                    w.Polygon("wall", [new(x0, y1, z), new(x0, y0, z), new(x0, ky0, zKnuckle), new(x0, ky1, zKnuckle)]);
                    w.Polygon("wall", [new(x0, ky1, zKnuckle), new(x0, ky0, zKnuckle), new(x0, cy, zRidge)]);
                    w.Polygon("wall", [new(x1, y0, z), new(x1, y1, z), new(x1, ky1, zKnuckle), new(x1, ky0, zKnuckle)]);
                    w.Polygon("wall", [new(x1, ky0, zKnuckle), new(x1, ky1, zKnuckle), new(x1, cy, zRidge)]);

                    w.Prism([new(ay0, zEaves), new(ky0, zKnuckle), new(ky0, zKnuckle + thick), new(ay0, zEaves + thick)], gLeft, gRight, "roof");
                    w.Prism([new(ky0, zKnuckle), new(cy, zRidge), new(cy, zRidge + thick), new(ky0, zKnuckle + thick)], gLeft, gRight, "roof");
                    w.Prism([new(cy, zRidge), new(ky1, zKnuckle), new(ky1, zKnuckle + thick), new(cy, zRidge + thick)], gLeft, gRight, "roof");
                    w.Prism([new(ky1, zKnuckle), new(ay1, zEaves), new(ay1, zEaves + thick), new(ky1, zKnuckle + thick)], gLeft, gRight, "roof");

                    if (leftAtt)
                    {
                        w.Prism([new(y0, z), new(ky0, zKnuckle + .28f), new(ky1, zKnuckle + .28f), new(y1, z)], x0, x0 + .16f, "wall-end");
                        w.Prism([new(ky0, zKnuckle + .28f), new(cy, zRidge + .32f), new(ky1, zKnuckle + .28f)], x0, x0 + .16f, "wall-end");
                    }

                    if (rightAtt)
                    {
                        w.Prism([new(y0, z), new(ky0, zKnuckle + .28f), new(ky1, zKnuckle + .28f), new(y1, z)], x1 - .16f, x1, "wall-end");
                        w.Prism([new(ky0, zKnuckle + .28f), new(cy, zRidge + .32f), new(ky1, zKnuckle + .28f)], x1 - .16f, x1, "wall-end");
                    }

                    if (!far)
                    {
                        w.Box(new Vector3(gLeft, cy - .10f, zRidge + thick - .02f), new Vector3(gRight, cy + .10f, zRidge + thick + .09f), "trim");
                        w.Box(new Vector3(gLeft, ay0 - .05f, zEaves - .04f), new Vector3(gRight, ay0 + .04f, zEaves + thick), "trim");
                        w.Box(new Vector3(gLeft, ay1 - .04f, zEaves - .04f), new Vector3(gRight, ay1 + .05f, zEaves + thick), "trim");
                    }

                    break;
                }

            case ComposedRoof.Saltbox:
                {
                    float ry = y0 + (depth * .36f);
                    float fRun = MathF.Max(.5f, ry - y0);
                    float bRun = MathF.Max(.5f, y1 - ry);
                    float rise = MathF.Min(fRun * MathF.Tan(Math.Clamp(pitch + 4f, 22f, 42f) * MathF.PI / 180f), 4.6f);
                    float eaves = .32f;
                    float gLeft = leftAtt ? x0 : x0 - .28f;
                    float gRight = rightAtt ? x1 : x1 + .28f;
                    float thick = .22f;
                    float zFrontEaves = z - (eaves * (rise / fRun));
                    float zBackEaves = z - (eaves * (rise / bRun));

                    w.Polygon("wall", [new(x0, y1, z), new(x0, y0, z), new(x0, ry, z + rise)]);
                    w.Polygon("wall", [new(x1, y0, z), new(x1, y1, z), new(x1, ry, z + rise)]);

                    w.Prism([new(y0 - eaves, zFrontEaves), new(ry, z + rise), new(ry, z + rise + thick), new(y0 - eaves, zFrontEaves + thick)], gLeft, gRight, "roof");
                    w.Prism([new(ry, z + rise), new(y1 + eaves, zBackEaves), new(y1 + eaves, zBackEaves + thick), new(ry, z + rise + thick)], gLeft, gRight, "roof");

                    if (leftAtt) w.Prism([new(y0, z), new(ry, z + rise + .35f), new(y1, z)], x0, x0 + .16f, "wall-end");
                    if (rightAtt) w.Prism([new(y0, z), new(ry, z + rise + .35f), new(y1, z)], x1 - .16f, x1, "wall-end");

                    if (!far)
                    {
                        w.Box(new Vector3(gLeft, ry - .10f, z + rise + thick - .02f), new Vector3(gRight, ry + .10f, z + rise + thick + .09f), "trim");
                        w.Box(new Vector3(gLeft, y0 - eaves - .05f, zFrontEaves - .04f), new Vector3(gRight, y0 - eaves + .04f, zFrontEaves + thick), "trim");
                        w.Box(new Vector3(gLeft, y1 + eaves - .04f, zBackEaves - .04f), new Vector3(gRight, y1 + eaves + .05f, zBackEaves + thick), "trim");
                    }

                    break;
                }

            case ComposedRoof.Mansard:
                {
                    float inset = MathF.Min(1.05f, MathF.Min(width, depth) * .16f);
                    float topZ = z + Storey;
                    float mx0 = leftAtt ? x0 : x0 + inset;
                    float mx1 = rightAtt ? x1 : x1 - inset;
                    float my0 = y0 + inset;
                    float my1 = y1 - inset;

                    // Eaves cornice molding.
                    w.Box(new Vector3(leftAtt ? x0 : x0 - .12f, y0 - .18f, z - .24f),
                        new Vector3(rightAtt ? x1 : x1 + .12f, y1 + .12f, z + .04f), "trim");

                    // Four sloped mansard cheeks.
                    w.Polygon("roof", [new(x0, y0, z), new(x1, y0, z), new(mx1, my0, topZ), new(mx0, my0, topZ)]);
                    w.Polygon("roof", [new(x1, y1, z), new(x0, y1, z), new(mx0, my1, topZ), new(mx1, my1, topZ)]);
                    w.Polygon(leftAtt ? "wall" : "roof", [new(x0, y1, z), new(x0, y0, z), new(mx0, my0, topZ), new(mx0, my1, topZ)]);
                    w.Polygon(rightAtt ? "wall" : "roof", [new(x1, y0, z), new(x1, y1, z), new(mx1, my1, topZ), new(mx1, my0, topZ)]);

                    // Crown trim + flat top deck.
                    w.Box(new Vector3(mx0, my0, topZ - .06f), new Vector3(mx1, my1, topZ + .08f), "membrane");
                    w.Box(new Vector3(leftAtt ? mx0 : mx0 - .04f, my0 - .04f, topZ), new Vector3(rightAtt ? mx1 : mx1 + .04f, my0 + .16f, topZ + .22f), "trim");

                    // Rhythmic front dormers along the street mansard slope.
                    if (!far && width >= 4.2f)
                    {
                        int dormers = Math.Clamp((int)MathF.Round(width / 3.4f), 1, 8);
                        float step = width / dormers;
                        for (int d = 0; d < dormers; d++)
                        {
                            float dc = x0 + ((d + .5f) * step);
                            float dw = MathF.Min(1.35f, step * .48f);
                            float dyFront = y0 + (inset * .28f);
                            w.Box(new Vector3(dc - (dw * .5f), dyFront, z + .45f), new Vector3(dc + (dw * .5f), my0 + .15f, topZ - .35f), "wall");
                            w.Quad("glass",
                                new Vector3(dc - (dw * .38f), dyFront - .03f, z + .65f),
                                new Vector3(dc + (dw * .38f), dyFront - .03f, z + .65f),
                                new Vector3(dc + (dw * .38f), dyFront - .03f, topZ - .52f),
                                new Vector3(dc - (dw * .38f), dyFront - .03f, topZ - .52f));
                            w.Box(new Vector3(dc - (dw * .58f), dyFront - .12f, topZ - .35f), new Vector3(dc + (dw * .58f), my0 + .18f, topZ - .18f), "trim");
                        }
                    }

                    break;
                }

            case ComposedRoof.MonoPitch:
                {
                    // Contemporary shed roof rising toward the street (-Y) with a crisp glazed clerestory band!
                    float rise = MathF.Min(depth * MathF.Tan(MathF.Min(pitch, 20f) * MathF.PI / 180f), 2.6f);
                    rise = MathF.Max(rise, 1.1f);
                    float zFront = z + rise;
                    float zBack = z + .15f;
                    float thick = .24f;
                    float oL = leftAtt ? x0 : x0 - .30f;
                    float oR = rightAtt ? x1 : x1 + .30f;
                    float oF = y0 - .48f;
                    float oB = y1 + .30f;

                    // Front clerestory wall + continuous glazed strip under the high eaves!
                    w.Quad("wall", new(x0, y0, z), new(x1, y0, z), new(x1, y0, zFront), new(x0, y0, zFront));
                    if (!far && width >= 3.2f)
                    {
                        float cw0 = x0 + .45f, cw1 = x1 - .45f;
                        w.Quad("glass",
                            new(cw0, y0 - .03f, z + .24f), new(cw1, y0 - .03f, z + .24f),
                            new(cw1, y0 - .03f, zFront - .22f), new(cw0, y0 - .03f, zFront - .22f));
                    }

                    // Side wedge triangles closing the shed rise.
                    w.Polygon("wall", [new(x0, y1, z), new(x0, y0, z), new(x0, y0, zFront), new(x0, y1, zBack)]);
                    w.Polygon("wall", [new(x1, y0, z), new(x1, y1, z), new(x1, y1, zBack), new(x1, y0, zFront)]);
                    w.Quad("wall", new(x1, y1, z), new(x0, y1, z), new(x0, y1, zBack), new(x1, y1, zBack));

                    // Sloped overhanging roof slab.
                    float slope = (zFront - zBack) / MathF.Max(depth, 1f);
                    float zFOut = zFront + (slope * .48f);
                    float zBOut = zBack - (slope * .30f);
                    w.Prism([new(oF, zFOut), new(oB, zBOut), new(oB, zBOut + thick), new(oF, zFOut + thick)], oL, oR, "roof");
                    break;
                }

            case ComposedRoof.Butterfly:
                {
                    // Contemporary twin inward-sloping V-wings meeting at a central recessed valley gutter!
                    float rise = MathF.Min((depth * .5f) * MathF.Tan(MathF.Min(pitch, 20f) * MathF.PI / 180f), 2.2f);
                    rise = MathF.Max(rise, 1.0f);
                    float zValley = z + .20f;
                    float zEdge = z + rise;
                    float thick = .24f;
                    float oL = leftAtt ? x0 : x0 - .28f;
                    float oR = rightAtt ? x1 : x1 + .28f;
                    float oF = y0 - .45f;
                    float oB = y1 + .45f;

                    // Front & back high clerestory walls + glazed ribbon.
                    w.Quad("wall", new(x0, y0, z), new(x1, y0, z), new(x1, y0, zEdge), new(x0, y0, zEdge));
                    w.Quad("wall", new(x1, y1, z), new(x0, y1, z), new(x0, y1, zEdge), new(x1, y1, zEdge));
                    if (!far && width >= 3.2f)
                    {
                        w.Quad("glass",
                            new(x0 + .4f, y0 - .03f, z + .22f), new(x1 - .4f, y0 - .03f, z + .22f),
                            new(x1 - .4f, y0 - .03f, zEdge - .22f), new(x0 + .4f, y0 - .03f, zEdge - .22f));
                    }

                    // Side butterfly V-walls (split into 2 convex quads to avoid concave polygon issues).
                    w.Polygon("wall", [new(x0, cy, z), new(x0, y0, z), new(x0, y0, zEdge), new(x0, cy, zValley)]);
                    w.Polygon("wall", [new(x0, y1, z), new(x0, cy, z), new(x0, cy, zValley), new(x0, y1, zEdge)]);
                    w.Polygon("wall", [new(x1, y0, z), new(x1, cy, z), new(x1, cy, zValley), new(x1, y0, zEdge)]);
                    w.Polygon("wall", [new(x1, cy, z), new(x1, y1, z), new(x1, y1, zEdge), new(x1, cy, zValley)]);

                    // Front & back inward-sloping butterfly roof slabs + central valley gutter beam.
                    float slope = (zEdge - zValley) / MathF.Max(depth * .5f, 1f);
                    float zOut = zEdge + (slope * .45f);
                    w.Prism([new(oF, zOut), new(cy, zValley), new(cy, zValley + thick), new(oF, zOut + thick)], oL, oR, "roof");
                    w.Prism([new(cy, zValley), new(oB, zOut), new(oB, zOut + thick), new(cy, zValley + thick)], oL, oR, "roof");
                    w.Box(new Vector3(oL, cy - .22f, zValley + .04f), new Vector3(oR, cy + .22f, zValley + thick + .06f), "metal");
                    break;
                }

            case ComposedRoof.Sawtooth:
                {
                    // Multi-bay north-light sawtooth roof: crisp vertical glazed clerestories + angled metal slopes!
                    int teeth = Math.Clamp((int)MathF.Round(depth / 4.2f), 2, 5);
                    float toothD = depth / teeth;
                    float rise = MathF.Min(toothD * .44f, 2.0f);
                    float thick = .18f;
                    float oL = leftAtt ? x0 : x0 - .18f;
                    float oR = rightAtt ? x1 : x1 + .18f;

                    // Perimeter low parapet concealing gutter valleys cleanly.
                    w.Box(new Vector3(x0, y0, z), new Vector3(x1, y0 + .20f, z + .38f), "wall");
                    w.Box(new Vector3(x0, y1 - .20f, z), new Vector3(x1, y1, z + .38f), "wall");

                    for (int t = 0; t < teeth; t++)
                    {
                        float ty0 = y0 + (t * toothD);
                        float ty1 = ty0 + toothD;
                        // Vertical glazed front face of each sawtooth.
                        w.Quad("glass",
                            new(x0 + .22f, ty0, z + .25f), new(x1 - .22f, ty0, z + .25f),
                            new(x1 - .22f, ty0, z + rise), new(x0 + .22f, ty0, z + rise));
                        // Side triangular end walls of the tooth.
                        w.Polygon("wall", [new(x0, ty1, z), new(x0, ty0, z), new(x0, ty0, z + rise)]);
                        w.Polygon("wall", [new(x1, ty0, z), new(x1, ty1, z), new(x1, ty0, z + rise)]);
                        // Sloped back roof slab.
                        w.Prism([new(ty0 - .12f, z + rise), new(ty1, z + .08f), new(ty1, z + .08f + thick), new(ty0 - .12f, z + rise + thick)], oL, oR, "roof");
                    }

                    break;
                }

            case ComposedRoof.SetbackAttic:
                {
                    // Lower deck + perimeter glass terrace balustrade + recessed top-floor glazed penthouse pavilion!
                    float sbY = MathF.Min(2.2f, depth * .22f);
                    float sbX = leftAtt && rightAtt ? 0f : MathF.Min(1.6f, width * .16f);
                    float ax0 = leftAtt ? x0 : x0 + sbX;
                    float ax1 = rightAtt ? x1 : x1 - sbX;
                    float ay0 = y0 + sbY;
                    float ay1 = y1 - (sbY * .5f);
                    float topZ = z + Storey;

                    // Lower terrace deck + perimeter parapet + glass guardrail along street terrace.
                    w.Box(new Vector3(x0 + .08f, y0 + .08f, z - .18f), new Vector3(x1 - .08f, y1 - .08f, z + .04f), "membrane");
                    w.Box(new Vector3(x0, y0, z), new Vector3(x1, y0 + .22f, z + .45f), "wall");
                    if (!far)
                    {
                        w.Box(new Vector3(x0 + .12f, y0 + .06f, z + .45f), new Vector3(x1 - .12f, y0 + .14f, z + 1.08f), "glass");
                        w.Box(new Vector3(x0, y0 + .04f, z + 1.08f), new Vector3(x1, y0 + .16f, z + 1.15f), "metal");
                    }

                    // Recessed penthouse box with wrap-around panoramic glazing & slim flat coping.
                    if (ax1 - ax0 >= 3.2f && ay1 - ay0 >= 3.2f)
                    {
                        w.Box(new Vector3(ax0, ay0, z), new Vector3(ax1, ay1, topZ), "wall-end");
                        if (!far)
                        {
                            w.Quad("glass",
                                new(ax0 + .45f, ay0 - .03f, z + .38f), new(ax1 - .45f, ay0 - .03f, z + .38f),
                                new(ax1 - .45f, ay0 - .03f, topZ - .34f), new(ax0 + .45f, ay0 - .03f, topZ - .34f));
                            w.Quad("glass",
                                new(ax1 - .45f, ay1 + .03f, z + .38f), new(ax0 + .45f, ay1 + .03f, z + .38f),
                                new(ax0 + .45f, ay1 + .03f, topZ - .34f), new(ax1 - .45f, ay1 + .03f, topZ - .34f));
                        }

                        float trimX0 = leftAtt ? ax0 : ax0 - .18f;
                        float trimX1 = rightAtt ? ax1 : ax1 + .18f;
                        float trimY0 = ay0 - .22f;
                        float trimY1 = ay1 + .18f;
                        w.Box(new Vector3(trimX0, trimY0, topZ), new Vector3(trimX1, trimY1, topZ + .22f), "trim");
                        // Dark bitumen roof deck inset inside the thin perimeter coping fascia so penthouse tops never read as blank white slabs.
                        if (ax1 - ax0 >= 3.6f && ay1 - ay0 >= 3.6f)
                        {
                            w.Box(new Vector3(ax0 + .16f, ay0 + .16f, topZ + .14f), new Vector3(ax1 - .16f, ay1 - .16f, topZ + .25f), "membrane");
                        }
                    }

                    break;
                }
        }
    }

    /// <summary>Extrudes a roof slope running along Y from <paramref name="yFront"/> to <paramref name="yBack"/>.</summary>
    private static void EmitSlopeAlongY(Writer w, float x0, float z0, float x1, float z1,
        float yFront, float yBack, float thick, string part)
    {
        Vector3 a0 = new(x0, yFront, z0), b0 = new(x1, yFront, z1), b1 = new(x1, yFront, z1 + thick), a1 = new(x0, yFront, z0 + thick);
        Vector3 c0 = new(x0, yBack, z0), d0 = new(x1, yBack, z1), d1 = new(x1, yBack, z1 + thick), c1 = new(x0, yBack, z0 + thick);
        w.Quad(part, a1, b1, d1, c1); // top
        w.Quad(part, b0, a0, c0, d0); // bottom
        w.Quad(part, a0, b0, b1, a1); // front (-Y)
        w.Quad(part, d0, c0, c1, d1); // back (+Y)
        w.Quad(part, c0, a0, a1, c1); // left (-X)
        w.Quad(part, b0, d0, d1, b1); // right (+X)
    }

    // -------------------------------------------------------------------------
    // Stage 2C — CornerGrammar (5 composable street-corner articulations)
    // -------------------------------------------------------------------------

    private static void EmitCornerGrammar(Writer w, MassCorner c)
    {
        float signX = c.RightSide ? 1f : -1f;
        switch (c.Form)
        {
            case CornerForm.Square:
                {
                    // Crisp vertical corner quoin / pier highlight.
                    float x0 = c.RightSide ? c.X - .36f : c.X - .06f;
                    float x1 = c.RightSide ? c.X + .06f : c.X + .36f;
                    w.Box(new Vector3(x0, c.Y - .06f, c.BaseZ + PlinthHeight), new Vector3(x1, c.Y + .36f, c.TopZ), "wall-end");
                    break;
                }

            case CornerForm.Splay:
                {
                    // Solid 45-degree chamfered corner pier with recessed upper glazing & stone cornice cap.
                    float cut = 1.25f;
                    Vector2 pA = new(c.X - (signX * cut), c.Y - .14f);
                    Vector2 pB = new(c.X + (signX * .14f), c.Y + cut);
                    Vector2 inner = new(c.X - (signX * cut), c.Y + cut);
                    (Vector2 a, Vector2 b) = c.RightSide ? (pA, pB) : (pB, pA);
                    float top = c.TopZ + .35f;
                    // Solid triangular prism: front splay face + two return faces closing cleanly into the walls + top/bottom caps.
                    w.Polygon("wall-end", [new(a.X, a.Y, c.BaseZ), new(b.X, b.Y, c.BaseZ), new(b.X, b.Y, top), new(a.X, a.Y, top)]);
                    w.Polygon("wall-end", [new(b.X, b.Y, c.BaseZ), new(inner.X, inner.Y, c.BaseZ), new(inner.X, inner.Y, top), new(b.X, b.Y, top)]);
                    w.Polygon("wall-end", [new(inner.X, inner.Y, c.BaseZ), new(a.X, a.Y, c.BaseZ), new(a.X, a.Y, top), new(inner.X, inner.Y, top)]);
                    w.Polygon("trim", [new(a.X, a.Y, top), new(b.X, b.Y, top), new(inner.X, inner.Y, top)]);
                    w.Polygon("trim", [new(b.X, b.Y, c.BaseZ), new(a.X, a.Y, c.BaseZ), new(inner.X, inner.Y, c.BaseZ)]);
                    for (int s = 1; s < c.Storeys; s++)
                    {
                        float vz = c.BaseZ + (s * Storey);
                        Vector2 ga = Vector2.Lerp(a, b, .20f);
                        Vector2 gb = Vector2.Lerp(a, b, .80f);
                        Vector2 outDir = Vector2.Normalize(new Vector2(signX, -1f)) * .04f;
                        w.Quad("glass",
                            new(ga.X + outDir.X, ga.Y + outDir.Y, vz + .75f),
                            new(gb.X + outDir.X, gb.Y + outDir.Y, vz + .75f),
                            new(gb.X + outDir.X, gb.Y + outDir.Y, vz + 2.45f),
                            new(ga.X + outDir.X, ga.Y + outDir.Y, vz + 2.45f));
                    }

                    break;
                }

            case CornerForm.Rounded:
                {
                    // Streamlined 5-facet curved corner drum with wrap-around horizontal bands & glazing.
                    float rad = 1.55f;
                    Vector2 pivot = new(c.X - (signX * (rad * .58f)), c.Y + (rad * .58f));
                    int segs = 5;
                    float aStart = c.RightSide ? -MathF.PI * .5f : MathF.PI;
                    float aEnd = c.RightSide ? 0f : MathF.PI * 1.5f;
                    for (int i = 0; i < segs; i++)
                    {
                        float t0 = aStart + ((aEnd - aStart) * i / segs);
                        float t1 = aStart + ((aEnd - aStart) * (i + 1) / segs);
                        Vector2 p0 = pivot + new Vector2(MathF.Cos(t0) * rad, MathF.Sin(t0) * rad);
                        Vector2 p1 = pivot + new Vector2(MathF.Cos(t1) * rad, MathF.Sin(t1) * rad);
                        w.Quad("wall", new(p0.X, p0.Y, c.BaseZ), new(p1.X, p1.Y, c.BaseZ), new(p1.X, p1.Y, c.TopZ + .4f), new(p0.X, p0.Y, c.TopZ + .4f));
                        for (int s = 1; s < c.Storeys; s++)
                        {
                            float vz = c.BaseZ + (s * Storey);
                            Vector2 q0 = pivot + new Vector2(MathF.Cos(t0) * (rad + .05f), MathF.Sin(t0) * (rad + .05f));
                            Vector2 q1 = pivot + new Vector2(MathF.Cos(t1) * (rad + .05f), MathF.Sin(t1) * (rad + .05f));
                            w.Quad("glass", new(q0.X, q0.Y, vz + .85f), new(q1.X, q1.Y, vz + .85f), new(q1.X, q1.Y, vz + 2.25f), new(q0.X, q0.Y, vz + 2.25f));
                            Vector2 b0 = pivot + new Vector2(MathF.Cos(t0) * (rad + .14f), MathF.Sin(t0) * (rad + .14f));
                            Vector2 b1 = pivot + new Vector2(MathF.Cos(t1) * (rad + .14f), MathF.Sin(t1) * (rad + .14f));
                            w.Quad("trim", new(b0.X, b0.Y, vz - .16f), new(b1.X, b1.Y, vz - .16f), new(b1.X, b1.Y, vz + .04f), new(b0.X, b0.Y, vz + .04f));
                        }
                    }

                    // Cap top of drum.
                    var cap = new Vector3[segs + 2];
                    cap[0] = new(pivot.X, pivot.Y, c.TopZ + .4f);
                    for (int i = 0; i <= segs; i++)
                    {
                        float t = aStart + ((aEnd - aStart) * i / segs);
                        cap[i + 1] = new(pivot.X + (MathF.Cos(t) * rad), pivot.Y + (MathF.Sin(t) * rad), c.TopZ + .4f);
                    }

                    w.Polygon("trim", cap);
                    break;
                }

            case CornerForm.CantileverBalcony:
                {
                    // Contemporary stacked wrap-around corner balconies with crisp glass guardrails!
                    float reach = 2.4f;
                    float proj = .95f;
                    for (int s = 1; s < c.Storeys; s++)
                    {
                        float vz = c.BaseZ + (s * Storey);
                        float x0 = c.RightSide ? c.X - reach : c.X - proj;
                        float x1 = c.RightSide ? c.X + proj : c.X + reach;
                        float y0 = c.Y - proj;
                        float y1 = c.Y + reach;
                        w.Box(new Vector3(x0, y0, vz - .14f), new Vector3(x1, y1, vz + .04f), "trim");
                        // Glass parapet on both outer edges of the cantilevered corner.
                        w.Box(new Vector3(x0, y0, vz + .04f), new Vector3(x1, y0 + .07f, vz + 1.02f), "glass");
                        float sideX0 = c.RightSide ? x1 - .07f : x0;
                        float sideX1 = c.RightSide ? x1 : x0 + .07f;
                        w.Box(new Vector3(sideX0, y0, vz + .04f), new Vector3(sideX1, y1, vz + 1.02f), "glass");
                        w.Box(new Vector3(x0, y0 - .02f, vz + 1.02f), new Vector3(x1, y0 + .08f, vz + 1.08f), "metal");
                        w.Box(new Vector3(sideX0 - .02f, y0, vz + 1.02f), new Vector3(sideX1 + .02f, y1, vz + 1.08f), "metal");
                    }

                    break;
                }

            case CornerForm.Turret:
                {
                    // Octagonal projecting corner turret rising above the eaves under a faceted conical slate/zinc spire!
                    float rad = 1.45f;
                    Vector2 pivot = new(c.X - (signX * .35f), c.Y + .35f);
                    float turretBase = c.BaseZ + Storey;
                    float turretTop = c.TopZ + 1.85f;
                    float spireTop = turretTop + 2.65f;
                    int sides = 8;

                    // Corbelled stone support bracket under floor 1.
                    w.Box(new Vector3(pivot.X - rad * .75f, pivot.Y - rad * .75f, turretBase - .45f),
                        new Vector3(pivot.X + rad * .75f, pivot.Y + rad * .75f, turretBase), "trim");

                    for (int i = 0; i < sides; i++)
                    {
                        float a0 = (i * 2f * MathF.PI / sides) + (MathF.PI / sides);
                        float a1 = ((i + 1) * 2f * MathF.PI / sides) + (MathF.PI / sides);
                        Vector2 p0 = pivot + new Vector2(MathF.Cos(a0) * rad, MathF.Sin(a0) * rad);
                        Vector2 p1 = pivot + new Vector2(MathF.Cos(a1) * rad, MathF.Sin(a1) * rad);
                        w.Quad("wall-end", new(p0.X, p0.Y, turretBase), new(p1.X, p1.Y, turretBase), new(p1.X, p1.Y, turretTop), new(p0.X, p0.Y, turretTop));

                        // Crown window on upper turret drum.
                        Vector2 g0 = pivot + new Vector2(MathF.Cos(a0) * (rad + .04f), MathF.Sin(a0) * (rad + .04f));
                        Vector2 g1 = pivot + new Vector2(MathF.Cos(a1) * (rad + .04f), MathF.Sin(a1) * (rad + .04f));
                        Vector2 w0 = Vector2.Lerp(g0, g1, .2f);
                        Vector2 w1 = Vector2.Lerp(g0, g1, .8f);
                        w.Quad("glass", new(w0.X, w0.Y, turretTop - 1.45f), new(w1.X, w1.Y, turretTop - 1.45f),
                            new(w1.X, w1.Y, turretTop - .35f), new(w0.X, w0.Y, turretTop - .35f));

                        // Faceted conical roof triangle with slight eaves overhang.
                        Vector2 r0 = pivot + new Vector2(MathF.Cos(a0) * (rad + .22f), MathF.Sin(a0) * (rad + .22f));
                        Vector2 r1 = pivot + new Vector2(MathF.Cos(a1) * (rad + .22f), MathF.Sin(a1) * (rad + .22f));
                        w.Polygon("roof", [new(r0.X, r0.Y, turretTop), new(r1.X, r1.Y, turretTop), new(pivot.X, pivot.Y, spireTop)]);
                    }

                    // Finial spike.
                    w.Box(new Vector3(pivot.X - .06f, pivot.Y - .06f, spireTop - .1f),
                        new Vector3(pivot.X + .06f, pivot.Y + .06f, spireTop + .85f), "metal");
                    break;
                }
        }
    }
}
