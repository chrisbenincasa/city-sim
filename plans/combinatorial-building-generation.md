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

| Phase | Scope | Acceptance Gate |
|---|---|---|
| **1 — Combinatorial `ComposedBody` engine** | Add pool/range fields to `ComposedBody` & `StylePresetReader`, `appearance.schema.json`, deterministic `Resolve(variantSeed)` with neighbor anti-clumping, compact `VariantIndex` (`variant_pool = 8` default) in `Main.FamilyBodies.BodyKey`. | Unit tests in `ComposedGrammarTests` & `StylePresetEvolutionTests` confirm bounded `BodyKey` count, deterministic resolution, and neighbor variety; zero regression on existing 7 composed families. |
| **2 — Residential & row `MassPlan` + grammar expansion** | Add `RecessedPorch`, `RearOutshot`, `StaggeredRow`, `DeepOutrigger`, `HalfHip`/`Gambrel`/`Saltbox`, fenestration `FacadeRhythm`, cladding splits, and residential socket emission. | Geometry invariants (bounds, outward winding, top-surface visibility, far-band parity) pass across all new `Plan × Roof × Facade × Rhythm` combinations. |
| **3 — Blender architectural kit-of-parts** | Author porch, dormer, chimney, bay-window, and balcony `.blend`/`.glb` modules in `scripts/art/building-details.py`, wire into `BodySocketKind` & `Main.FamilySockets.cs`. | Blender option sheet + `BodyKitGuard.gd` + in-game street comparison page. |
| **4 — Pilot migration: Narrow & Wide houses** | Convert Narrow (`house-detached-*`, `house-narrow-*`) and Wide (`house-*`) families in `appearance/test-street/preset.toml` to combinatorial `composed` families. | HTML before/after comparison on `pictured.toml` & `gridded.toml` shows visibly higher structural variety, **lower** unique mesh/layer counts, contemporary-first period shares preserved, and zero box fallbacks. Retire `House.cs`, `Detached.cs`, `Wide.cs` once approved. |
| **5 — Migrate remaining groups & retire legacy builders** | Migrate in preview-gated waves: (5a) Attached & Detached Apartments (`Apartment.cs`), (5b) Shop Houses & Workshops (`Shop.cs`, `Workshop.cs`, `DetachedShop.cs`), (5c) Prewar Apartments & Panel Slabs (`Midrise.cs`) + Civic sockets (`Civic.cs`). | Each wave passes appearance test lane, period-share/variety-bar checks, and HTML street comparison before deleting its retired C# builder. |
