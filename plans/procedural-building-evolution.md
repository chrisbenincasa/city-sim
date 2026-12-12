# Procedural building visuals and generation engine — implementation plan

- **Pinned baseline:** `179ceee1` on `main` (2026-11-30)
- **Scope:** `src/Borough.Appearance/`, `src/Borough.Godot/` (building shaders, family body placement, detail sockets), `src/Borough.Headless/` (body `.glb` exporter), `appearance/`, `art/`, and `scripts/art/`
- **Vocabulary:** Domain terms follow [`CONTEXT.md`](../CONTEXT.md). Drawing pillars and pipeline constraints follow [`docs/07-the-drawing.md`](../docs/07-the-drawing.md).
- **Preview-first discipline:** Every visual and architectural change ships to a **self-contained HTML comparison page** (side-by-side picker, swipe/overlay compare, camera-distance and time-of-day toggles, recommended/rejected markings with one-line reasons, and a dated round log) before changing the live game's default rendering. Each lane runs in its own worktree and branch until its preview round is approved.

---

## Tracking table

| Lane | Focus | Status | Preview / Artifact Gate |
|---|---|---|---|
| **0** | Preview, `.glb` export & comparison page harness | **Complete (`5bc231d7`)** | Baseline self-contained HTML comparison page (`--export-body`, `preview-page.py`, `capture-preview.py`) |
| **1** | Decouple paint & live state from `BodyKey` (`INSTANCE_CUSTOM` palettes) | **Complete (`a2ec58f7`)** | Shared `32 × N` `PaletteTexture`, geometry-only `BodyKey`, live `(PaletteRow, Occupancy, Wear, KindAndHash)` packing |
| **2** | Visual atmosphere pass: `body-glass.gdshader`, occupancy night lighting, contact AO & weathering | **Complete (`4cd0a043`)** | User selected **Option B (`balanced`)** default across Noon, Golden Hour & Night (`PackGlassPaneCenters` UV2 pane packing) |
| **3** | Data-driven `StylePreset` (`[[palette]]`, `[[group]]`) & spatial district coherence | **Complete (`5719b2df`)** | User selected **Balanced** spatial coherence (`160 m, family 3.0, palette 4.0`) + kept **`appearance/warm-stone/`** (−34.5% preset LOC) |
| **4** | Hybrid attachment sockets & Blender detail kits (rooftops, facades, foliage, civic landmarks) | **Complete (`d7c92932`)** | 16 Blender 5.2.1 `.blend`/`.glb` kits (`art/building-details/`), 14 near-band socket MultiMeshes, multi-silhouette yard trees |
| **5** | Two-stage `MassPlan` → composable Grammar refactor (`FamilyBodyBuilder`) | **Complete (`cfc6f92b`)** | `MassPlan` IR (8 Plans) → `RoofGrammar` (9 Roofs) + `FacadeGrammar` (6 Styles + >24 m breaks) + `CornerGrammar` (5 Corners) + `appearance/composed-showcase/` |
| **6** | Targeted architectural polish (towers, mid-rise, narrow houses, shop houses) & far-distance harmony | **Complete (PR ready)** | Contemporary-first `test-street` rowhouses & mid-rises, sculpted warm bronze/terracotta towers + landscaped `PodiumTree` plazas, solid 3D `GabledOriel` verges, and >500 m roofline/albedo harmony |

---

## Global constraints & invariants

1. **Zero simulation or State Hash movement:** No changes to `Borough.Core` simulation tables, rules or tick logic. Every appearance draw stays shell-only with deterministic `PurposeTag` draws at `Ticks.Zero` (`docs/07-the-drawing.md §1.3`).
2. **MultiMesh instancing scaling (`docs/07-the-drawing.md §1.4`):** Every engine change preserves or improves draw-call and instance-count scaling toward the 1M-Citizen target. High-detail socket props stay strictly near-band (`NearOnly = true`, `<= 500 m`).
3. **Street-scale visual judgement (`docs/07-the-drawing.md §2.1`):** Judge every form, palette, shader and detail round on a street of at least 10–14 randomized Buildings at real Ruleset Lot sizes across near, game and aerial cameras — never a single hero render.
4. **Verification gates:**
   - Appearance/shell-only commits follow the narrow appearance test lane plus `dotnet build src/Borough.Godot` and `BodyKitGuard.gd`.
   - Any commit touching `Borough.Headless` (Lane 0 exporter) runs the full `scripts/test.sh` lane.
   - Markdown-only commits run `scripts/test.sh Corpus` and `git diff --check`.

---

## Lane 0 — Preview, `.glb` export & comparison page harness

**Outcome:** A zero-risk preview loop that exports procedural `FamilyBodyMesh` geometry straight to `.glb` for Blender look-dev and assembles self-contained interactive HTML comparison pages from matched Godot `--drive` captures.

### Implementation slices
1. **Slice 0.1 — Headless `.glb` exporter (`src/Borough.Headless/BodyExportDump.cs`, `Options.cs`, `Program.cs`):**
   - Add `--export-body FAMILY` (with `--appearance DIR`, `--out FILE.glb`, optional `--frontage`, `--depth`, `--storeys`, `--seed`, `--lineup N` to lay out `N` randomized seeds along a street).
   - Writes standard glTF 2.0 binary (`.glb`) from `FamilyBodyMesh` with CCW-rewound triangles (converting Godot's CW `ShellMesh` front-face winding), normals, `TEXCOORD_0`, `TEXCOORD_1`, vertex colors (where present) and named PBR materials per part.
   - Eliminates duplicating procedural C# geometry in Python solely to render Blender previews.
2. **Slice 0.2 — Self-contained HTML comparison page builder (`scripts/art/preview-page.py`):**
   - Reads a JSON manifest describing rounds, options, camera distances (`45 m`, `180 m`, `450 m`, `1,000 m`), lighting states (`noon`, `golden-hour`, `night`), optional baseline/after telemetry metrics, recommended/rejected flags with one-line reasons, and round changelog entries.
   - Embeds all images directly as base64 data URIs (or optimized WebP/JPEG/PNG) so the resulting `index.html` is a **single self-contained file** that opens anywhere with zero external dependencies.
   - Interactive controls: side-by-side A/B selector, draggable curtain-slider overlay comparison, distance & lighting tabs, zoom loupe, metrics diff table and dated round history.
3. **Slice 0.3 — Canonical preview capture scripts (`scripts/art/preview-captures/`):**
   - Standardized `--drive` scripts covering 4 reference scenes (`rowhouses`, `wide-contemporary`, `midrise-perimeter`, `downtown-towers`) plus a runner (`scripts/art/capture-preview.py`) that drives Godot, parses `draw` TSVs and `family_bodies` logs into telemetry JSON, and builds the baseline comparison HTML.

### Acceptance checks
- `BodyExportTests` validates exported `.glb` binary magic/version/JSON/BIN chunks, outward CCW triangle winding, finite bounds and multi-building `--lineup` placement for representative families (rowhouse, wide house, mansion, mid-rise, tower).
- `scripts/test.sh` passes (including `Corpus` tests for this plan and board entry).
- Baseline self-contained HTML preview page is built and reviewed before Lane 1 starts.

---

## Lane 1 — Per-instance palettes & `BodyKey` decoupling

**Outcome:** Paint schemes, occupancy, wear and per-building hash move out of `BodyKey` and baked vertex colors into `MultiMesh` `INSTANCE_CUSTOM` + a shared `PaletteTexture`, cutting unique `ArrayMesh` and `InstanceLayer` counts by an order of magnitude while unlocking zero-rebuild live visual state.

### Implementation slices
1. **Slice 1.1 — Geometry-only `BodyKey` (`src/Borough.Godot/Main.FamilyBodies.cs`):**
   - Remove `Paint` from `BodyKey`; quantize continuous pitch into clean buckets (3° steps) and split geometric plan seeds (compact pool of 4–8 layouts per form) from unbounded color/material seeds.
2. **Slice 1.2 — Material-slot encoding & `PaletteTexture` (`src/Borough.Appearance/`, `src/Borough.Godot/`):**
   - Encode a compact material-slot ID (`wall`, `wall-end`, `trim`, `roof`, `door`, `accent`, `panel`, `frame`) in vertex attributes and upload one 2D `PaletteTexture` (`rows = schemes`, `cols = material slots`) per Style Preset.
   - Pack `(PaintSchemeId, OccupancyShare, WearAndDerelict, BuildingHashAndKind)` into `INSTANCE_CUSTOM`.
3. **Slice 1.3 — Shader lookup & live refresh (`library-body.gdshader`, `body-kit.gdshader`, `far-shader.gdshader`):**
   - Resolve paint via `texelFetch(palette_tex, ...)` while preserving overlay washes and derelict tinting.
   - Update occupancy and derelict custom data incrementally without rebuilding meshes.

### Acceptance checks
- Daytime pixel-parity comparison page against Lane 0 baseline shows zero unintended visual drift.
- Telemetry table on `gridded.toml` (10k Citizens) and `platted.toml` (40k Citizens) reports mesh count, layer count, placement time and wash-switch time before and after.

---

## Lane 2 — Visual atmosphere: glass, occupancy night lighting, contact AO & weathering

**Outcome:** FamilyBodies gain luminous occupancy-driven night windows, crisp reflective/varied daytime glazing, ground-contact AO, eaves shadow darkening and live abandonment/wear response without adding geometry.

### Implementation slices
1. **Slice 2.1 — `body-glass.gdshader` & `far-shader.gdshader` night lighting:**
   - Port `buildings.gdshader`'s `night_phase` / `night_index` room schedule keyed on `INSTANCE_CUSTOM.g` (occupancy) and `INSTANCE_CUSTOM.a` (building kind + seed).
   - Differentiate lighting patterns by kind: warm scattered residential rooms, bright ground-floor shopfront displays when a Business occupies a Unit, banded office floors, and darkened rough panes on abandoned Buildings.
   - Add daytime Fresnel sky specular and subtle per-pane interior/blind variation.
2. **Slice 2.2 — Ground-contact AO, eaves AO & subtle weathering (`library-body.gdshader`, `body-kit.gdshader`):**
   - Object-space splash-zone darkening (`y = 0..0.6 m`), analytical vertex AO under eaves/cornices/loggias/reveals, subtle per-instance value/warmth jitter (`±4%`) and live maintenance/abandonment grime driven by `INSTANCE_CUSTOM.b`.

### Acceptance checks
- Self-contained comparison page offering 3–4 calibrated presets for glass reflectivity, night warmth/density and weathering strength across Noon, Golden Hour and Night at `45 m`, `180 m` and `450 m`.

---

## Lane 3 — Data-driven Style Presets, named palettes & spatial district coherence

**Outcome:** `appearance/test-street/preset.toml` drops duplicated paint/bay blocks via reusable `[[palette]]`, `[[facade_rule]]` and `[[roof_rule]]` declarations; hardcoded C# palettes move into TOML defaults; `FamilyPicker` replaces bespoke group/run enums with declarative `[[group]]` rules and deterministic spatial district coherence.

### Implementation slices
1. **Slice 3.1 — Reusable preset blocks (`StylePreset.cs`, `StylePresetReader.cs`, `appearance.schema.json`):**
   - Support named `[[palette]]`, `[[facade_rule]]` and `[[roof_rule]]` sections referenced by ID, plus TOML-overridable palettes/proportions for `House`, `Wide`, `Mansion`, `Perimeter` and `Tower`.
2. **Slice 3.2 — Declarative `[[group]]` runs & terrace paint anti-clumping (`FamilyPicker.cs`):**
   - Unify `FormGroup` and the five run-length properties (`Runs`, `Terraces`, `ApartmentRuns`, `ShopRuns`, `WorkshopRuns`) into declarative `[[group]]` rules.
   - Extend even/odd neighbor avoidance to per-house paint within terraces so adjacent rowhouses never share identical wall paint.
3. **Slice 3.3 — Deterministic spatial district coherence:**
   - Optional `[preset.coherence]` weight bias driven by a deterministic coarse world-coordinate / District hash (zero simulation state) so districts develop distinct palette and architectural identities.

### Acceptance checks
- `StylePresetTests`, `StylePresetSchemaTests` and headless `--appearance` coverage reports confirm zero fallback regressions.
- Comparison page shows global mixing vs. 3 spatial coherence strengths plus an alternate regional Style Preset proof-of-concept.

---

## Lane 4 — Hybrid attachment sockets & Blender detail kits

**Outcome:** `FamilyBodyBuilder` emits typed near-band attachment sockets (generalizing `FamilyDoor`), dressed by shared MultiMesh layers of Blender-authored `.glb` kits covering rooftops, façade details, upgraded foliage and civic landmark identity.

### Implementation slices
1. **Slice 4.1 — Socket engine (`FamilyBodyMesh`, `Main.FamilySockets.cs`):**
   - Generalize `Doors` into `BodySocket(Kind, LocalPos, Yaw, Span, Seed, UnitIndex)` covering `RoofMechanical`, `RoofVent`, `Chimney`, `Skylight`, `SolarPanel`, `RoofTerrace`, `EntryCanopy`, `ShopAwning`, `HangingSign`, `BalconyRail`, `ShutterPair`, `Downpipe`, `PodiumPlaza` and `CivicIdentity`.
   - All socket layers stay strictly near-band (`NearOnly = true`, `<= 500 m`); commercial awnings/signs/forecourts react to live Business occupancy.
2. **Slice 4.2 — Kit A: Rooftop life (`art/rooftop/`):** HVAC chillers, louvered plant screens, stair/elevator bulkheads, skylights, chimneys, prewar water tanks, contemporary terrace pergolas/planters.
3. **Slice 4.3 — Kit B: Architectural façade details (`art/facade-kit/`):** Entrance canopies/porticos, balcony rails, pitched/retractable awnings, hanging signs, window boxes, gutters/downpipes.
4. **Slice 4.4 — Kit C: Foliage & ground upgrade (`art/foliage/`):** 4 distinct tree silhouettes (broadleaf, columnar, conifer, street-canopy), shrub clusters and subtle open-ground meadow variation.
5. **Slice 4.5 — Kit D: Civic & landmark identity (`art/civic/`):** Authored identity modules paired with procedural wings for `school`, `port`, `clinic`/`hospital` and `office` to close the last founding-run box fallbacks in [`building-families.md`](building-families.md).

### Acceptance checks
- One Blender option sheet and one in-game comparison page per kit (`45 m`, `180 m`, `450 m`), plus `BodyKitGuard.gd` and near-band instance-count telemetry.

---

## Lane 5 — Composable two-stage `FamilyBodyBuilder` (`MassPlan` → Grammar)

**Outcome:** Decompose the 13 partial `FamilyBodyBuilder.*.cs` files into a two-stage pipeline (`MassPlan` volume graph → reusable `RoofGrammar`, `FacadeGrammar`, `CornerGrammar` and `SocketEmitter`) so new architectural forms compose cleanly without code duplication.

### Implementation slices
1. **Slice 5.1:** Introduce `MassPlan` / `MassVolume` IR and extract shared `RoofGrammar` (unifying gable, hip, mansard, sawtooth, butterfly, mono-pitch and parapet/attic across `Terrace`, `Apartment` and `Shop`).
2. **Slice 5.2:** Extract shared `FacadeGrammar` and `CornerGrammar` (unifying `Midrise`, `Perimeter`, `Apartment` and `Shop`, plus automatic >24 m façade articulation).
3. **Slice 5.3:** Align `House`, `Wide` and `Mansion` onto `MassPlan` and shared grammar passes.

### Acceptance checks
- Geometry parity tests (`bodies.json` + bounds/ray checks) confirm zero unintended regression on existing families.
- Combinatorial showcase comparison page displays 14-Building streets composed from new `Plan × Roof × Facade × Palette` recipes.

---

## Lane 6 — Targeted architectural polish & far-distance harmony

**Outcome:** Resolve the remaining per-family visual weak spots observed in the renders and bring every shipped Ruleset within [`docs/07-the-drawing.md`](../docs/07-the-drawing.md#22-contemporary-first)'s contemporary-first period targets.

### Scope
1. **Towers:** Sculpted contemporary variants (stepped terraces, cantilevered/tapered crowns, mid-height mechanical louver bands, warm terracotta/bronze/champagne palettes) and landscaped active podium plazas.
2. **Mid-rise slabs & prewar blocks:** Articulated façade breaks every 20–24 m, stronger ground-floor plinths/entrances and contemporary/mid-century mid-rise forms.
3. **Narrow houses & rowhouses:** Porches/stoops, recessed reveals, sills/lintels/shutters, dormers and contemporary/mid-century rowhouse forms (`traded.toml` period mix).
4. **Shop houses:** Fix thin verge/bargeboard geometry on `GabledOriel` and connect live Business occupancy to awnings, display lighting and forecourt furniture.
5. **Far-distance harmony (`> 500 m`):** Low-rise far-body rooflines, warmer/distinct far roof albedos against road grey, and tighter near/far tone parity across the 450–500 m dither band.

### Acceptance checks
- Per-group comparison pages across `45 m`, `180 m`, `450 m` and `1,000 m` (Noon, Golden Hour, Night) and updated period-share census in [`building-families.md`](building-families.md).
