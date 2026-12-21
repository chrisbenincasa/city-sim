# Combinatorial building generation and legacy migration

- **Branch:** `quality-pass-houses`
- **Scope:** `src/Borough.Appearance/`, `src/Borough.Godot/` (family body keys and detail sockets), `appearance/`, `art/building-details/`, and `scripts/art/`
- **Vocabulary:** Domain terms follow [`CONTEXT.md`](../CONTEXT.md). Drawing pillars and pipeline constraints follow [`docs/07-the-drawing.md`](../docs/07-the-drawing.md).
- **Decisions settled (2026-12-18):**
  - Round 1 in-place Narrow & Wide house upgrades committed as the starting checkpoint.
  - Default structural variant pool size: `variant_pool = 8` per family (multiplied by `INSTANCE_CUSTOM` palettes and per-building socket variation).
  - Author the new Blender architectural kit-of-parts (Phase 3) **before** migrating Narrow & Wide houses (Phase 4) so `MassPlan` and `FacadeGrammar` emit directly to the Blender modules without temporary C# stand-ins.

---

## Problem and goal

The building pipeline has two structural limits that work against [`docs/07-the-drawing.md` §2.1](../docs/07-the-drawing.md#21-variation-is-the-look) (*"Variation is the look"*):

1. **Hardcoded C# building geometry:** Only 7 of 162 families in [`appearance/test-street/preset.toml`](../appearance/test-street/preset.toml) use the composable `shape = "composed"` pipeline merged in PR #280. The remaining 155 families are drawn by 13 bespoke C# files (`FamilyBodyBuilder.House.cs`, `Detached.cs`, `Wide.cs`, `Apartment.cs`, `Shop.cs`, `Workshop.cs`, `Midrise.cs`, etc.).
2. **Rigid per-family structure:** Even `ComposedBody` in [`MassPlan.cs`](../src/Borough.Appearance/MassPlan.cs) currently accepts only a single fixed `(Plan, Roof, Facade, Corner)` tuple per family, and legacy builders hardcode fixed window and door layouts (`HouseFront`). Recoloring the same mesh does not stop streets from looking repetitive.

**Goal:** Shift building authoring from bespoke C# builders to **combinatorial TOML-driven `MassPlan` → Grammar recipes** paired with **Blender-authored architectural kit-of-parts**, so a single family generates dozens of structurally distinct buildings while **reducing** unique mesh and layer counts via `INSTANCE_CUSTOM` palette instancing.

---

## Global invariants

- **Zero simulation or State Hash movement:** All draws remain shell-only (`PurposeTag.Appearance*` at `Ticks.Zero`, no `Borough.Core` changes).
- **1M-Citizen instancing scaling ([`docs/07-the-drawing.md` §1.4](../docs/07-the-drawing.md#14-variety-by-instancing-never-by-unique-assets)):** Bound structural mesh variants per family via a compact `variant_pool` in `BodyKey`, while paint/material variation stays free in `INSTANCE_CUSTOM` + `PaletteTexture` and Blender kits stay strictly near-band (`NearOnly = true`, `<= 500 m`).
- **Street-scale preview gate:** Every phase ships a self-contained HTML before/after comparison page across street, corner, and game cameras before retiring any legacy builder.

---

## Architecture: three levers

### 1. Combinatorial TOML `ComposedBody` (pools and ranges)

Extend `[family.body]` (`shape = "composed"`) in [`StylePresetReader.cs`](../src/Borough.Appearance/StylePresetReader.cs), [`MassPlan.cs`](../src/Borough.Appearance/MassPlan.cs), and [`appearance.schema.json`](../appearance/appearance.schema.json) while keeping single-value keys 100% backwards-compatible:

```toml
[family.body]
library = "test-street/rowhouses"
shape = "composed"
plans = ["block", "recessed-porch", "bay-projection", "l-shape", "rear-outshot"]
roofs = ["side-gable", "front-gable", "hipped", "half-hip", "mono-pitch"]
facades = ["punched-bay", "timber-batten", "grid-frame"]
corners = ["square", "splay", "cantilever-balcony"]
rhythms = ["symmetric", "asymmetric-left", "asymmetric-right", "wide-glazing"]
pitch_degrees = [20, 42]       # quantized in 3-degree steps for mesh sharing
cladding_split = "optional"    # ground vs. upper material contrast
variant_pool = 8               # bounded structural variants per (family, size, storeys)
```

- **Why `variant_pool = 8` matters:** Legacy `HouseSeeds = 256` baked vertex colors into 256 meshes per size (`1,580 meshes / 1,580 layers` for 1,804 houses on `pictured.toml`). With `variant_pool = 8` + `INSTANCE_CUSTOM` palettes (`6–10` schemes) + mirror + per-building socket variation, one family produces 100+ visually distinct buildings from only 8 shared MultiMesh geometries — far more structural variety at a fraction of the GPU and mesh cost.
- **District coherence and neighbor anti-clumping:** `ComposedBody.Resolve(...)` biases pool weights softly by the coarse district hash (`[preset.coherence]`) while avoiding identical `(Plan, Roof)` on immediate neighbors along a block face.

### 2. Residential, mixed-use and wide-row `MassPlan` and grammars

Expand [`MassPlan.cs`](../src/Borough.Appearance/MassPlan.cs) and [`FamilyBodyBuilder.Grammar.cs`](../src/Borough.Appearance/FamilyBodyBuilder.Grammar.cs) so `shape = "composed"` can express everything the legacy builders draw and more:

- **New `PlanForm` primitives:**
  - `RecessedPorch` — inset entry loggia/porch with support posts on corner or center bays.
  - `RearOutshot` / `SideWing` — lower 1-storey rear or side extensions (within the ±20% low-rise floor allowance in [`docs/07-the-drawing.md`](../docs/07-the-drawing.md)).
  - `StaggeredRow` — subdivides wide dwelling Lots (`12–84 m`) into individual house modules with per-module front setbacks, paired/staggered gables, and downpipes.
  - `DeepOutrigger` — double-pile street front + flat/pitched rear outriggers on deep (`20–36 m`) Lots.
- **New `ComposedRoof` primitives:** `HalfHip`, `Gambrel`, `Saltbox` (with ridge caps, eaves gutters, and bargeboards baked cleanly into `RoofGrammar`).
- **Seed-driven `FacadeGrammar` rhythms:**
  - Vary door placement (left/center/right), ground-floor picture/bay windows vs. paired sashes, upper French doors + glazed Juliet balconies, shutters, lintels, string courses, and optional ground/upper cladding split.
  - Emit typed `BodySocket`s for every roof deck, entry door, window bay, chimney, and dormer slot.

### 3. Expanded Blender architectural kit-of-parts

Expand [`scripts/art/building-details.py`](../scripts/art/building-details.py) and `art/building-details/` beyond small rooftop props into hero architectural modules snapped onto `MassPlan` sockets (`NearOnly = true`, `<= 500 m`):

| Kit | Blender Modules (`.blend` + `.glb`) | Replaces / Enhances |
|---|---|---|
| **Entries & Porches** | `porch-gable`, `porch-veranda`, `porch-modern-box`, `stoop-steps` | Flat C# door recesses & slab canopies |
| **Roofs & Dormers** | `dormer-gable`, `dormer-shed`, `chimney-brick-stack`, `chimney-modern-flue` | Hand-coded C# chimney/dormer boxes |
| **Facade Projections** | `bay-window-canted`, `bay-window-box`, `balcony-juliet`, `balcony-cantilever` | Flat punched elevations on houses & apartments |

All new modules are authored in Blender first, verified by `BodyKitGuard.gd`, and instanced through shared MultiMeshes in [`Main.FamilySockets.cs`](../src/Borough.Godot/Main.FamilySockets.cs).

---

## Phased execution plan

| Phase | Scope | Status & Observed Results |
|---|---|---|
| **1 — Combinatorial `ComposedBody` engine** | Add pool/range fields to `ComposedBody` & `StylePresetReader`, `appearance.schema.json`, deterministic `Resolve(variantSeed)` with neighbor anti-clumping, compact `VariantIndex` (`variant_pool = 8` default) in `Main.FamilyBodies.BodyKey`. | **Complete (`77cca842`).** Pool/range parsing (`plans`, `roofs`, `facades`, `corners`, `rhythms`, `pitch_degrees`, `cladding_split`, `variant_pool`), deterministic `Resolve`, and bounded `BodyKey` variant indexing verified in `ComposedGrammarTests`. `StylePresetReader` enforces `plan` vs. `plans` mutual exclusion. |
| **2 — Residential & row `MassPlan` + grammar expansion** | Add `RecessedPorch`, `RearOutshot`, `StaggeredRow`, `DeepOutrigger`, `HalfHip`/`Gambrel`/`Saltbox`, fenestration `FacadeRhythm`, cladding splits, and residential socket emission. | **Complete (`77cca842`, extended in `e360a297`, `72ed00f1`).** Geometry invariants (bounds, outward winding, top-surface visibility, far-band parity) pass across all `Plan × Roof × Facade × Rhythm` combinations. `MassPlan.Compile` enforces `PlanForm.PerimeterRing` on hollow courtyard rings (`frontage >= 36 m && depth >= 36 m`, excluding `PodiumTower`), and `SetbackAttic` adds dark bitumen roof decks and penthouse rooftop sockets. |
| **3 — Blender architectural kit-of-parts** | Author porch, dormer, chimney, bay-window, and balcony `.blend`/`.glb` modules in `scripts/art/building-details.py`, wire into `BodySocketKind` & `Main.FamilySockets.cs`. | **Complete (`e7a44219`).** All 12 modules authored in Blender (`art/building-details/*.blend`, `modules.json`, Godot `.glb` + `.import`), wired through `BodySocketKind` and near-band MultiMesh instancing (`NearOnly = true`, `<= 500 m`), and verified with `BodyKitGuard.gd`. |
| **4 — Pilot migration: Narrow & Wide houses** | Convert Narrow (`house-detached-*`, `house-narrow-*`) and Wide (`house-*`) families in `appearance/test-street/preset.toml` to combinatorial `composed` families. | **Complete (`77cca842`).** 33 narrow and wide house families migrated to `shape = "composed"` (`variant_pool = 8`, `INSTANCE_CUSTOM` palettes in `palettes.toml`), preview-gated on `pictured.toml` and `gridded.toml` with higher structural variety, lower unique mesh/layer counts, and zero box fallbacks. |
| **5a — Attached & Detached Apartments** | Migrate `corridor-apartments*`, `two-unit-apartments*`, `walkup-apartments*`, and `detached-*` families in `test-street/preset.toml`. | **Complete (`b2f38d40`).** All 48 apartment families migrated with 6 declarative `[[group]]` rules in `palettes.toml`, apartment-scale entry sockets, and 4–5 storey pitched roof chimney sockets; preview-gated on `apartments.toml`, `platted.toml`, and `gridded.toml` with zero box fallbacks. |
| **5b — Shop Houses, Detached Shops & Workshops** | Migrate `shop-house-*`, `detached-shop-*`, and `workshop-*` families in `test-street/preset.toml`. | **Complete (`e360a297`).** 21 commercial/industrial families migrated with `DrawsShops` ground-floor frontage support and industrial/commercial rooftop sockets; preview-gated with zero box fallbacks. |
| **5c — Midrise, Panel Slabs, Commercial & Civic Sockets** | Migrate `prewar-apartments*`, `perimeter-*`, `panel-slab*`, `corner-shops-with-flats`, `office-warehouse`, and `workshop`; add civic roof sockets. | **Complete (`72ed00f1`).** 15 families migrated (`group = "midrise-band"` and `group = "midrise-slab"`), plus `ComposedFades` far-band parity and `EmitCivicSockets` on `school-ribbon` and `gate-interchange` (keeping `school-roof-play`, `school-board`, `gate-hall`, and `gate-station` roofs clear). Driven `--start-at 600` (10k Citizens, 0 errors/warnings/refusals): `apartments.toml` 992 bodies / 655 meshes / 8,840 sockets; `traded.toml` 1,176 bodies / 749 meshes / 4,215 sockets; `offices.toml` 845 bodies / 839 meshes / 9,416 sockets. |

---

## Remaining scope & observations

- **Current coverage in `appearance/test-street/preset.toml`:** 124 / 162 families are now `shape = "composed"` (7 existing + 117 migrated across Phases 4–5c). The 38 non-composed families are:
  - 15 `terrace` (`rowhouses*`: 6 traditional + 9 contemporary/mid-century period terraces)
  - 11 `house` (`house-mansion-*`: estate mansions with bespoke grounds/yards)
  - 6 civic `midrise` (`school-*`, `gate-*` landmarks in `Civic.cs`)
  - 4 `tower` (`tower-point`, `tower-stepped-point`, `tower-l`, `tower-h` in `Tower.cs`)
  - 2 `none` (`box`, `centre-strip`)
- **Legacy C# builders retained for now:** `House.cs`, `Detached.cs`, `Wide.cs`, `Apartment.cs`, `Shop.cs`, `DetachedShop.cs`, `Workshop.cs`, `Midrise.cs`, and `Perimeter.cs` remain intact because [`appearance/warm-stone/preset.toml`](../appearance/warm-stone/preset.toml) still references them (138 legacy families across `terrace`, `house`, `shop`, `midrise`, `workshop`, and `tower`). Retiring those builders (~5.4k LOC) waits on migrating or retiring `warm-stone`.
- **Untouched visual pass on remaining bespoke `test-street` builders & commercial shell drawers (Phase 6 candidate):**
  - `rowhouses*` (15 families, `Terrace.cs` / `TerracePeriod.cs`): decide whether to migrate into `ComposedBody` or run a visual + Blender-kit pass in place.
  - `house-mansion-*` (11 families, `Mansion.cs` + `Main.Mansions.cs`): upgrade facade/roof detail and attach Phase 3 Blender entry/porch, chimney, dormer, bay, and balcony kits.
  - `school-*` and `gate-*` (6 civic families, `Civic.cs`): Phase 5c only added rooftop sockets on `school-ribbon` and `gate-interchange`; all 6 still need a facade/entry/landmark detail pass.
  - `tower-*` (4 families, `Tower.cs`): Lane 6 upgraded finishes and `PodiumTree` plazas; crown, podium-entry, and facade-variation detail remains open.
  - Bespoke Godot commercial shell drawers (`Main.PadSites.cs`, `Main.Supermarkets.cs`, `Main.DepartmentStores.cs`, `Main.MarketHalls.cs`, `Main.Precincts.cs`, `Main.SalesYards.cs`): audit and upgrade materials, trim, and detail sockets at street scale.
- **Observations from Phase 5c street previews (optional follow-ups):**
  - On `traded.toml`, one deep solid `perimeter-gable-front` block (`36 × 57 m`) still renders a single wide grey gable when it rolls `front-gable`.
  - Migrating `perimeter-*` (previously 1 mesh per `(family, size, storeys)`) to `variant_pool = 8` increased `apartments.toml` unique meshes/layers from `448 → 655` (and far meshes `46 → 161`); lowering `variant_pool` to `4` on `midrise-band` is a direct lever if mesh count needs tightening.
