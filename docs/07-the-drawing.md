# 07 — The drawing

> Vocabulary used here is defined in [`CONTEXT.md`](../CONTEXT.md). Guiding-concept tags in `SMALL CAPS`
> refer to that file.

**What the city is supposed to look like, and how the picture gets made.** This document owns the
drawing's own pillars, the pipeline argument and the constraints that bind it. It holds **no status
and no queue** — [`plans/0049`](../plans/0049-visuals.md) owns what has shipped, and each plan
document owns its own findings.

---

## Why this document exists

[`plans/0045`](../plans/0045-amnesty.md)'s *Situation* names the hole in five words — ***no renderer,
no plan for one*** — and until 2026-09-01 the answer was a queue with an *Art style* section at the
bottom marked **undecided**. A queue is the wrong home for a design question: it is read when
somebody wants to know what to do next, and the question of what the city should look like is read
when somebody wants to know whether an answer is any good.

The prompt that produced this file was plainer than any of that:

> *I would LOVE for the city to actually LOOK like a city. Even if it's a bit stylized.*
> *This is a dollhouse; a building blocks game; people play because of the management but also to*
> *build something beautiful.*

That sentence is not an art direction. **It is a claim about why anybody plays**, and the four
pillars in [`00 §Pillars`](00-vision.md) do not contain it — see *The fifth pillar* below, which is
an open question this document records and does not settle.

---

## 1. The four pillars of the drawing

Modelled on [`00`](00-vision.md)'s, and subordinate to them. Where one of these collides with one of
`00`'s, `00` wins and the collision is a finding.

### 1.1 A city, not a diagram

The picture reads as a place before it reads as data. `EMERGENCE`

This is the one pillar stated as a **refusal**, and the refusal is what gives it teeth. The
diagrammatic pole — a clean abstract graph, beautifully executed, of the kind *Mini Metro* and *Mini
Motorways* live at — is a legitimate art direction that this project has declined. It is declined
because the thing being simulated is a **place people live in**, and a diagram of a place is a
picture of the model rather than of the city.

⚠ **The cost of this pillar is that it forbids the cheapest way out of every visual problem.** An
overlay, an icon and a coloured band are always available and always legible; the discipline is to
reach for them last.

### 1.2 The player's authorship is the ground and the street

What the player makes is what the drawing must reward. `PLAYER GOVERNS`

[`00 §Pillars`](00-vision.md) pillar 3 is emphatic: *you govern, you don't place*. **So the player
never chooses a building, and a beautiful city cannot be one the player assembled out of buildings.**
What the player does choose is the **street network** and the **zoning pattern** — and that is not a
consolation prize. It is what makes real cities beautiful and it is what people photograph.

🔴 **This inverts the obvious priority order.** Façade detail is on the half of the picture the
player did not author; kerbs, junctions, footways, planting, squares and the shape of a block are on
the half they did. ***The ground and the street are the least developed surfaces in the drawing and
the most directly earned by the player***, and that is the wrong way round.

### 1.3 The picture says what the simulation knows

Every mark either reports a fact the city holds, or is labelled as invention. `LEGIBLE CAUSE`

[`00 §Pillars`](00-vision.md) pillar 4 is *legible failure*, and the Evidence chain is its mechanism.
The drawing is the same pillar applied one level out: a shell is grey because
`BuildingTable.IsAbandoned` says so; a window is shuttered because `Occupants.Length` says so; a door
is on that wall because the Lot's `Side` says so.

⚠ **The converse obligation is the one that keeps this honest.** A Lot has no depth, a Building has
no roof and the city holds no eaves, so `PlotDepthMetres`, `RoofRiseLow` and `EavesMetres` are
**inventions** and each carries a remark saying so. ***A drawing that cannot tell you which of its
marks are load-bearing is a drawing that will be read as evidence by somebody debugging.***

⚠ **It never draws on a Tick.** The simulation's random stream is for decisions, and a shape nobody in
the city can perceive is not one. Appearance draws use their own shell-only `purpose_tag` values
(`AppearanceFamily`, `AppearancePaint`, `AppearanceHouse`) at `Ticks.Zero`, so they move no State Hash.

### 1.4 Variety by instancing, never by unique assets

An appearance family costs a mesh; a building costs a transform. `FAST ITERATION`

One MultiMesh per kind of thing, with per-instance transform, colour and custom data. This is why
241 Buildings and 150 gables cost two draw calls, and it is the only reason ~120,000 of them, a 1M-Citizen city by
[`plans/0013`](../plans/0013-tick-budget.md), is arguable at all.

⚠ **This is a constraint and not a preference**, and it is the one that decides pipeline questions
before taste does. A hand-authored library is not refused because it looks worse — it looks better —
but because *the number of distinct things you can afford to author is small and the number of
buildings is not*. See §3.

---

## 2. What is settled about the look

Decided by the player on 2026-08-31, 09-01 and 10-17, and recorded rather than argued.

| | |
|---|---|
| **A high-level default camera** | *You can meet people; that is not the point of the game.* ⚠ **Amended by the screenshot goal** — see §5. The default stays high; what changed is that it may no longer be the *only* camera |
| **Kinds announce themselves heavily** | A school looks like a school. This is the requirement §3 exists to satisfy, and the one procedural generation cannot meet on its own |
| **Vibrant and colourful, not garish** | And the grade does more of that work than the palette does |
| **Light follows the clock** | A lit city at night is wanted, and the windows are lit from **occupancy** |
| **Not diagrammatic** | *This needs to look "city like", not just shallow, drab nothingness* — pillar 1.1 |
| **Variation, never repetition** | *Uniformity would be the death of the game, visually* — §2.1 |
| **Contemporary first, with some mid-century** | Decided 10/27/2026. Old forms are expected in a city but must not dominate the design language — §2.2 |

### 2.1 Variation is the look

Uniformity is the failure this drawing most has to avoid. One good design repeated along a street
reads as dull, and repeated across a city it reads as dead. §1.4 says how variety stays cheap; this
section says variety is required.

**Principles**

- Every form is a procedural base and never a finished building. A family declares ranges, and each
  Building draws its own values from them.
- Variation is the default. A repeated design needs a stated reason, such as an estate built in one era.
- Vary at every scale.

| Scale | What varies | Example |
|---|---|---|
| City | Which families appear, by Ruleset, pattern and era | Terraces in one district, villas in another |
| Street | Which form each Lot draws among the eligible families | A terrace, a front-gabled row and a villa on one block face |
| Building | Proportions, materials and the set of details | Roof pitch, module width, roof tile, wall material, window spacing |
| House within a Building | Paint, door side, bay windows, door canopy | Each house in a terrace painted on its own |

- More detail is better by default, and the detail suits the form's period (§2.2). A traditional
  house carries lintels, glazing bars, string courses and dormers. A contemporary one carries deep
  reveals, cladding joints, recessed entrances and balcony rails. Gutters, downpipes and front
  boundaries belong on every house. Cut a detail only when it costs legibility at the default camera
  or measured frame time.
- Variation stays inside a kind's identity. A house varies as a house, and a school still reads as
  a school.
- Coherence comes from a shared material palette and module. Families in one district draw from the
  same palette, so the variety reads as one town.
- Variation is deterministic. A Building's draws are seeded by its monotonic id and its facts, so it
  looks the same in every session and replay. They never draw on a Tick (§1.3).

**Judging a design**

- Judge a street of random draws and never a single render. A sample shows at least ten Buildings at
  real Lot sizes from the Ruleset in force.
- Look for the repeat at the default camera. Two identical neighbours mean the ranges are too narrow.
- Every visual choice goes to the player as rendered options first. An agent proposes forms, ranges,
  materials and details with samples, and does not choose among them alone.

### 2.2 Contemporary first

The game is set in one modern era (`00-vision.md`), and the player founds every city from empty
Ground. Most of what the city draws therefore reads as built in the present. Mid-century forms add
range, and traditional forms appear as character. Decided with the user on 10/27/2026, after the
shipped families drifted toward traditional forms.

**Periods**

| Period | Built | Markers |
|---|---|---|
| Contemporary | 2000 on | Flat roofs and parapets, plain steep gables with no eaves or bargeboards, standing-seam metal, timber or fiber-cement cladding, full-height glazing, deep reveals, recessed balconies, set-back top storeys |
| Mid-century | 1945–1980 | Low pitches, mono-pitch and butterfly roofs, thin fascias, horizontal window bands, tile hanging, panels, canopies, carports, staggered plans |
| Traditional | before 1945 | Pitched roofs with eaves and bargeboards, sashes with glazing bars, bays, dormers, chimneys, mansards, ornament |

**Principles**

- Every form names its period. A family's options page labels each candidate's period and shows the
  mix its band would draw.
- Provisional target, as a share of the Buildings that draw a family body on a shipped Ruleset:
  contemporary at least half, mid-century about a quarter, traditional at most a fifth.
- Each size band offers contemporary forms first. A band needs at least one contemporary and one
  mid-century form among its four or more (§2.1 and the variety bar).
- Traditional forms carry low weights, so they read as exceptions on a street rather than its rule.
- A period is a look and not a date. It is not tied to a Building's raised Day or the preset's era.
- A form drawn from a historic type is fine where it is reinterpreted with the contemporary markers.
  A gabled row with no eaves, flush windows and a metal roof is contemporary.

**Where it stands**

Shares of the Buildings that draw a family body, at 10,000 Citizens, 600 Ticks and seed 1, with a
founding run replayed to Day 45 by `FoundingPeriodProbe`:

| City | Contemporary | Mid-century | Traditional | Most traditional Buildings |
|---|---|---|---|---|
| Founding run | 65% | 32% | 3% | prewar apartment buildings |
| `gridded.toml` | 66% | 17% | 17% | wide houses, apartments |
| `pictured.toml` | 52% | 29% | 19% | narrow houses |
| `base/ruleset.toml` | 53% | 24% | 23% | prewar apartment buildings |
| `traded.toml` | 50% | 26% | 25% | narrow houses, rowhouses |
| `platted.toml` | 28% | 23% | 49% | prewar apartment buildings, apartments |

Rowhouses draw fifteen forms. Six are contemporary: the eaveless gable, roof terrace, sawtooth and box
front, and the parapet and mansard re-dressed as flat-front infill and a zinc top storey. Three are
mid-century: the cross wall, butterfly and tile-hung forms. Six are traditional. The families weigh
7, 6 and 3 by period, chosen by the user on 11/03/2026. On `traded.toml`, rowhouses draw 51%
contemporary, 22% mid-century and 27% traditional of 353 Buildings. `TerraceBodyTests` holds the
picker's rowhouse shares within 7 points of 52% and 22%.

Bringing the rest to this mix is the board row "Period mix in the shipped families".

---

## 3. How the picture gets made

### Building authoring procedure

**User-approved workflow: Blender first for new Building models and visual variants, including
rudimentary debugging models.** This takes precedence over descriptions below that treat runtime
C# massing as the authoring workflow. Existing zoning, parcel and simulation geometry work remains.

1. Block out recognizable Building silhouettes in Blender at explicit dimensions, with consistent
   scale, origins and entrance locations. Keep editable `.blend` sources alongside exported assets.
2. Start with simple complete models at supported sizes. Extract reusable wings, storefronts,
   warehouse bays, podiums and roofs as variation requires; avoid stretching a finished model to fit.
3. Export the assets for Godot to import, instance and assemble. Keep Building art iteration in
   Blender rather than growing a catalogue of hand-coded Godot/C# mesh constructions.
4. Check supported footprints and storeys against simulation geometry: floor area, open courtyards,
   Street access and parking capacity must agree with what is drawn. Everything drawn is authored
   in Blender, including ground uses such as car parks, stalls and parking decks. The simulation
   supplies positions and counts, and Godot places the authored modules there.
   A low-rise house may draw up to about 20% more or less floor than its Building holds, so a
   house can vary its plan: an L-plan, a rear outshot, a side wing into its garden, or a row of
   houses on a deep Lot that stops short of the back behind a double-pile front. A low-rise
   apartment Building has the same allowance, so a mansard, a set-back top storey, a forecourt or
   bay fronts may draw less floor than the Building holds. A shop house has it too, so a mansard
   or set-back top storey over its flats may draw less floor. Street access and parking still
   agree with the simulation.
   A mansion is the exception to that allowance. A `house-mansion-<style>` family is a large
   detached house behind deep grounds, so it may draw far less floor than its Building holds. The
   shell sets the house back from the Street by `yard_metres` (16–20 m in the test-street preset).
   Where that leaves less than `least_house_metres` (14 m) of house, it uses `shallow_yard_metres`
   (8–10 m) instead. The simulation footprint does not change. A mansion holding one Household
   draws a gated drive, a motor court and a garage; one holding several draws a parking court,
   a mailbox stand, a sign and side doors.
5. Use the rudimentary roster for gameplay debugging; iterate on detailed visual design in a
   separate session. A blockout is a foundation, not finished art.

**Tower families are an exception, and they are built in code.** A Tower covers its whole site and
rises to whatever storeys its Lot carries, so no exported mesh fits it. `scripts/art/tall-families.py`
is the Blender reference — it writes the four blockouts in `art/tall-families/` and the facade
parameters and layout reports in `art/tall-families/bodies.json` — and
`FamilyBodyBuilder.BuildTower` rebuilds the same geometry at the Lot's size. Change a spandrel
depth or a fin spacing in the script first, regenerate `bodies.json`, then follow it in the builder.
`src/Borough.Godot/assets/tall-families/library.glb` carries only the untextured swatches for the
parts the texture library does not dress.

Mid-rise families follow the same rule. `scripts/art/midrise-families.py` is the reference for the
prewar apartment building and the panel slab, and `FamilyBodyBuilder.BuildMidrise` rebuilds them
over a Building's whole footprint. A hollow footprint is built as the simulation's ring of four 16 m wings.
`art/midrise-families/bodies.json` records each reference site's faces per part and bounds, and
`MidriseBodyTests` holds the builder to them. A family varies its body with `module_metres`,
`street_openings`, `shops`, `attic` and `galleries`; add a setting to the script's `SETTINGS` and a
reference site that uses it before the builder follows. Each family's swatches export separately, as
`assets/midrise-families/prewar-apartments.glb` and `slab.glb`, because the shell matches a
material to a part by its name prefix.

The perimeter forms follow the same rule. `scripts/art/perimeter-forms.py` is the reference for the
four contemporary forms (`brick-loggia`, `timber-frame`, `white-render`, `gable-front`) and the two
mid-century forms (`ribbon`, `crosswall`). Its `export` job writes `art/perimeter-forms/bodies.json`
and `assets/midrise-families/perimeter.glb`, and `PerimeterBodyTests` holds the builder to each
reference site's corners per part, bounds and far cells.

The US mansion forms follow the same rule. `scripts/art/mansion-forms.py` is the reference for the
eleven styles' plan grammar: a main block, arms, an angled wing on a hub, a rear ell, a front
arcade and a garage, chosen by seed and fitted to the footprint. Each style caps the main block's
width by house depth and storey count. Lower set-back wings, a garage or a breezeway to one, and
side garden fill a wide Lot's remaining frontage. Its `export` job writes the plans of 792
reference sites to `art/mansion-forms/bodies.json`, and `MansionBodyTests` holds
`FamilyBodyBuilder.PlanMansion` to them. Its `sheet-<style>` jobs render each style's plans as
blockouts. The grounds' fountain, lamp, mailbox and car are modules in `scripts/art/front-yard.py`.

The civic forms follow it too. `scripts/art/civic-forms.py` is the reference for three School forms
(`roof-play` contemporary, `ribbon` mid-century, `board` traditional) and three Gate forms, which
draw the port kind as a transit station (`interchange` contemporary, `hall` mid-century, `station`
traditional). Its `export` job writes `art/civic-forms/bodies.json` and
`assets/midrise-families/civic.glb`, and `CivicBodyTests` holds the builder to them.

**Surface textures come from the library in `src/Borough.Godot/assets/city/library/`.** It sits
inside the Godot project so the shell can load it. `textures.toml` lists each CC0 texture with its
tile size in metres, where that size comes from, whether a family paints it, and how strongly its
colour map is flattened. `uv run scripts/art/materials.py` fetches the maps, writes them beside the
list and records sources, transforms and hashes in `materials.json`.
Flattening divides out brightness variation below `detile_cycles` cycles per tile, which hides the
repeat of large stains. It cannot hide a repeated distinct mark. A painted texture is greyscale at
linear mean luminance 0.7, so the family's paint carries the hue. `research/textures/` holds the
slot inventory the textures were chosen against.

**Three pipelines, and the project's answer is the third.**

| | What it is | What it costs |
|---|---|---|
| **A — runtime procedural** | Dimensions come from the world, detail is computed in a shader. What ships today | Never wrong-sized, no art labour, scales to a million. **The ceiling on charm is real** |
| **B — offline procedural, hand touched up, shipped as a fixed library** | Generate variants under a grammar, correct them by hand, export a kit. *Cities: Skylines* and *Anno* | Needs the world's dimensions **quantised** to fit the meshes. ***And you can never author enough***, which is what a workshop is for |
| **C — a kit of parts, assembled procedurally** | Author *pieces* at a fixed module — a ground bay, an upper bay, a corner, a roof end, a dormer — and let the code lay them along whatever frontage the Lot has | The middle, and the recommendation |

✅ **C is B's instinct applied at the granularity that survives pillar 1.4.** The pieces are
hand-made and beautiful; the assembly is procedural. Nobody hand-models a 51 m façade and nobody
hand-places a hundred thousand buildings, so the only question is where the seam goes — and it goes
at the **module**, because that is the largest unit that repeats.

⚠ **A module is already ~3.5 m square and nobody chose that.** `StoreyMetres` is 3.5 and the wall
shader's bay is 3.6, so one authored piece is a panel that tiles in both directions.

### 3.1 The four tiers, by what procedural can and cannot say

| Tier | Made how | Covers |
|---|---|---|
| **Massing** | **Procedural, and it already works.** The wall shader is Müller's CGA shape in miniature — `split` on storeys, `repeat` on bays, `comp` where the door picks a face ([`references §6`](references.md)) | Walls, storeys, openings, doors, cornices, shopfronts |
| **Identity** | **A small authored kit.** No shader says *school*. Roughly 10–20 low-poly meshes, each its own MultiMesh, instanced and colour-jittered: spire, clock tower, chimney stack, water tower, sign, portico, car, bus, lamp, a second tree | §2's *kinds announce themselves*, which tier 1 cannot reach |
| **Declaration** | **A Style Preset names the kinds each Appearance Family draws; the Ruleset names no family and no mesh.** `Core` hands over a kind and the Building's facts, and the shell picks the family (`plans/appearance-families.md`) | Stops the next `serves = "health"` being a grey cube for ever, without putting file paths or drawing choices in content |
| **Overlays** | **A second render path, not a material.** The city drops to an unlit base and the layer owns all the colour | Pollution, land value, and every Map Layer after them |

### 3.2 The cost of the kit, and why it threatens nothing

🔴 **Instance count, and it does not scale.** Today 241 Buildings is ~400 instances in two draw
calls. Under a kit it is ~3,600 instances across ~15 meshes — and at ~120,000 Buildings, a 1M-Citizen city by
[`plans/0013`](../plans/0013-tick-budget.md), that is ~1.8M instances and ~144 MB of instance data.
That is affordable in the near band around the camera and not city-wide, so the kit stays near-band only.

### 3.3 Bodies at distance

- With family bodies enabled, mid-rise and tower families draw simplified meshes from the same
  Building dimensions, bay counts and storeys as their near bodies. Silhouettes and roofs survive.
  Low-rise families retain their chunk-switched massing boxes.
- Far windows use the facade cell table and bay/storey UVs. The shader averages opening and frame
  coverage over each pixel's footprint, so distant windows converge on their mean color without
  a texture. `ui far-windows grid` selects the debug grid; `shader` is the default.
- Near and far bodies share a complementary screen-space dither over 450–500 m by default.
  Each instance measures from the main camera, including in shadow passes. A depth-only bias keeps
  flush surfaces from fighting. Residency follows each Building's distance rather than a whole
  Chunk's switch, on both sides. A far batch stops drawing once every Building in it stands inside
  the ring's inner edge, and a near batch once every Building in it stands beyond the band, where
  the dither discards the near form whole. `ui far-fade off` restores the chunk switch for study.
- A Building wash and the abandonment overlay fade on the same side as the body they dress, so one
  Building never draws both of its bodies.
- A mid-rise or tower body is picked and named on the map by its own layer, by the body's box
  rather than its faces. Its massing box is gone, and a near body runs to 60,846 quads.
- Authored kit materials are rebuilt on the shell's shader for the fade. Startup checks warn by
  material and property when the rebuild cannot carry an authored setting. The drift guard needs
  Godot, so it is not in `scripts/test.sh`; run it from the repository root and read its last line:

  ```sh
  dotnet build src/Borough.Godot
  godot --headless --path src/Borough.Godot --script ../../tests/Borough.Tests/Appearance/BodyKitGuard.gd
  ```

### 3.4 The city at distance

- `DistanceLook()` in `Main.Sky.cs` ramps the light and grade on the orbit's eye distance.
  Between 450 m and 2,000 m, sky ambient falls to 0.6×, the sun rises to 1.25×, contrast rises to
  1.15 and saturation falls to 0.9. Between 250 m and 900 m, occlusion widens from 2.2 m to 12 m
  and strengthens from 1.6 to 2.4.
- `project.godot` fades occlusion out between 1,440 m and 2,400 m from the camera. Godot's default
  of 50–300 m drew no occlusion at the opening camera.
- At 12:30 the sun stands about 54° up, so cast shadows are short. Shadow range does not limit the
  far view.
- Pavement, kerb and paint draw only on served Segments. A Segment is served when a zoned or built
  Lot fronts it. A foot path is served when both of its Nodes meet a served Segment, and an
  unserved one draws in asphalt. A Street laid across empty country keeps its carriageway, so it
  stays visible without a pale grid.
- Zoning, unzoning, and a Building appearing or going repave when the served set changes.
- Measured on the gridded save: built-area local contrast +23% at 2 km and +24% at 3 km; contrast
  on the empty street ring −57% and −55%.

---

## 4. Reference games, and what each one is cited for

⚠ **Cited for a specific property and not recommended wholesale.** None of these has been re-checked
against a running copy; they are recorded so a later reader knows *which* property was wanted.

| | Cited for |
|---|---|
| **Manor Lords** | The closest shipped analogue: plots subdivided from a boundary, buildings *generated* on them, high camera. How it varies roof and material off plot geometry is the tier-1 question answered by somebody |
| **Anno 1800** | Kinds announcing themselves heavily at a high camera, with a night cycle. The nearest thing to §2's stated preference |
| **Dorfromantik**, **Islanders** | Flat-shaded low-poly done properly — the proof that a tight palette, one strong key and real shadows carry a whole look |
| **Townscaper** | Procedural massing with effectively no unique assets. The existence proof for tier 1 |
| **SimCity 4** | Reading a city at distance from silhouette and colour alone — pillar 1.1's problem, solved in sprites |
| **Cities: Skylines** | ⚠ **The pipeline counter-example and NOT a criticism of how it looks.** A hand-authored library is why it is beautiful *and* why it needs a workshop. **CS2's occupancy-driven window lighting is what §2's night line describes** |
| **Mini Metro**, **Mini Motorways** | The pole pillar 1.1 steers away from, named so the refusal is legible |

---

## 5. The fifth pillar, which is an open question and not a decision

🔴 **[`00 §Pillars`](00-vision.md) holds four and none of them is beauty.** Its *fantasy* section ends
*"That chain is the product. Everything else is in service of it."* The prompt at the top of this
document proposes a second product: **a city the player wants to photograph.**

**That is a vision-level change and not an art-style choice**, and several recorded decisions were
derived from the current four:

- [`plans/0049`](../plans/0049-visuals.md) justifies skipping façade detail with *you can meet people;
  that is not the point of the game*. If a player photographs the city from close and low, that
  premise no longer supports its conclusion.
- ~~The camera's pitch is `atan(1/√2)` and *never moves*~~ 🔴 **UNTRUE AS OF 2026-09-01** — it is
  bounded at 4° and 85° and carries a `tilt` verb ([`plans/0051`](../plans/0051-the-four-pillars-and-a-city-to-photograph.md)
  row 3). The observation that a fixed pitch is *correct framing for reading a city and wrong for
  composing a picture of one* stands; what has changed is that both are now available.
- ✅ **The four cheap pillars were built and the answer came back yes.** A moving sun, a free pitch, a
  lens and lit windows — four evenings, no meshes, no pipeline commitment — and the result is a
  photograph of a coastal town at sunset. ⚠ **The question this section asks is NOT thereby settled**:
  what was tested is whether the cheap half is worth doing, and it is. Whether *beauty* joins
  [`00 §Pillars`](00-vision.md) is still a vision-level decision nobody has taken.
- ⚠ **It does not collide with [`adr/0007`](adr/0007-stress-driven-simulation-detail.md)**, and it is
  worth saying so before somebody assumes it does: a camera is a **reading**, Fidelity is a property
  of place, and a free camera changes neither.

Revisit this vision question when choosing the next drawing capability; it is linked from
[the backlog](../plans/0000-board.md).

---

## 6. What the picture does not say yet

**Grouped by whether the mechanism exists**, because planning art for vocabulary is how a project
ends up with assets for a system nobody built.

### 6.1 Built, and the drawing is silent about it

| | |
|---|---|
| **The overlays** | ✅ **DRAWN as of [`plans/0049`](../plans/0049-visuals.md) row 7** — pollution, land value and Sealing, on the `o` key and the `overlay` drive verb. §3.1's *takes over rather than tints* as written: the city goes to an unlit silhouette and the ground carries the ramp. ⚠ **What is still missing is the REGION half** — `01 §5` wants an overlay to follow the camera and tint **Settlements** when the Cells are too small to see, and it tints Cells at every zoom |
| **Zone** | A Lot carries one and only vacant Lots show anything |
| **Kind identity** | `serves` and `[[business]]` both exist; a school, a shop and a house are one box. ⚠ **A Building is no longer ALWAYS one box** — [`plans/0053`](../plans/0053-the-block.md) step 4 draws a footprint the daylight bound hollows as **four wings round a courtyard**, off `BuildingPlan.Hollow`, which is the same call the capacity subtracts. ***That is form derived from the ground and not identity***: the ring says the plot is big, never that the building is a school |
| **The street** | ✅ **DRAWN, [`plans/0049`](../plans/0049-visuals.md) row 8, all four steps.** The three `RoadKind`s draw apart; a Segment carrying feet *and* cars draws a **footway** either side, off the mode mask rather than the kind, so an Arterial gets none and **Severance is on the ground**; the footway carries a **kerb** band, unbroken along the Segment; every carriageway carrying cars is painted with a yellow center line, dashed on a Street and double on an Arterial, white edge lines, and a white stop bar across each lane entering a junction; and each strip stops at the **junction** on a mitre against whatever actually meets the Segment there, so it runs through where nothing crosses, turns the corner, and dead-ends flush against an Arterial. Pavement, kerb and paint draw only on a Segment a zoned or built Lot fronts (§3.4). ⚠ **A crossing is a whole Street kept for feet and not a stripe over a road**, so it has been drawn since step 1 and there was never anything to invent — row 8's **F62**, closing **F58** and **F51**. ⚠ **The head of a dead end is a CAP and not a mitre**, so it is a second shape — a bar across the end closing the kerb's U inside the pavement's, at the **12** Street stubs `severance.toml`'s Arterials cut off and the **0** on `pictured.toml` |
| **Travellers** | Mode is drawn: a walker is a figure with torso, head and legs, and a driver is a car (`Main.Assets.cs` `WalkerMesh`, `CarMesh`), on separate layers. Nothing yet draws the Fidelity tier |
| **Car Park** | Capacity is a Building's floor over `[capacity] floor_tiles_per_parking_space` ([`plans/0053`](../plans/0053-the-block.md) step 3) and nothing is drawn. ⚠ **This row said *declared per kind* until then**, which was the retired `[[building]] parking` |
| **District** | `DistrictTable` has rows and no boundary is drawn |
| **Sealing** | Drawn per Cell as one of the three overlays (see *The overlays* above) and shown in the readout. Nothing draws it at the grain of a Building |
| **Needs** | Four, saved and hashed, read by a panel |
| **Night** | ✅ **DRAWN as of [`plans/0051`](../plans/0051-the-four-pillars-and-a-city-to-photograph.md)** — the sun is on the clock, and a window's own two hours decide when its lamp is lit. ⚠ **Left in this table rather than struck from it**, because what is drawn is a *dwelling* at night: nothing distinguishes a shop, a school or a street at that hour, and a city whose only night-time mark is a bedroom window is still silent about most of itself |
| **Evidence** | ***The pillar-4 mechanism is a UI element***, and arguably the most important graphical thing in the game |

### 6.2 Vocabulary only — do not buy art for these

Transit, Utility networks, Incident / Crime / Police, lane and junction geometry, terraforming.
Checked against `Borough.Core` on 2026-09-01: every hit for those names is an incidental substring,
not a type.

---

## 7. Terrain has no depth, and that closes the voxel question

🔴 **[`adr/0157`](adr/0157-height-does-not-ship-until-terraforming-does-because-terrain-without-a-price-is-a-wall.md)
— *height does not ship until terraforming does*.** The generator uses a height field while it works
and **stores none of it**: `TerrainCellTable` is one byte a Cell, `FloodCellTable` stores a **depth**
explicitly so that no height column has to ship, and `[water] sea_level_percent` is consumed by the
generator and discarded.

[`plans/0049`](../plans/0049-visuals.md) argued small-cube voxel's payoff is *terrain depth — a cut
shoreline, a cliff, strata, a floodplain with a real edge*. ***There is no depth to cut.***

⚠ **Under [`adr/0070`](adr/0070-an-unbuilt-mechanism-is-not-a-design-constraint.md) this is the
classification that counts.** Height is **refused** rather than unbuilt, and *refused is the one
classification that is evidence*. So voxel would be buying a feature the simulation has declined to
have — and if terraforming is ever argued, that argument reopens the renderer question anyway.

**The ground reads flat because it is flat in the model.** No renderer choice fixes that.

---

## 8. Lot geometry and frontage

`LotTable` owns the saved Lot extents. Changing those extents changes simulation state;
the renderer must use them when assembling authored assets. The former claim that frontage
width could be freely quantised in the shell is obsolete. [0053](../plans/0053-the-block.md)
records the geometry change; current authoring follows the procedure above.

## 9. What a screenshot actually costs

**Ranked by effect per unit of work**, and the ranking is the point: ***most of it is not the asset
pipeline.***

| | |
|---|---|
| **1. A low sun, and a clock that moves it** | One node. Golden hour does more for a frame than any mesh |
| **2. A camera that can get low** | The pitch is fixed at 35.26° today. The single largest limit on a photograph, and small work |
| **3. Depth of field, or tilt-shift** | A post-process. ***This is where "dollhouse" comes from***, more than geometry is |
| **4. Night, lit from occupancy** | Half-built already: the openings exist and carry the occupancy share |
| **5. The frame with no HUD** | Trivial, and `shoot` exists |
| **6. Then assets** | |

⚠ **Items 1–5 are what [`plans/0051`](../plans/0051-the-four-pillars-and-a-city-to-photograph.md)
takes on**, and none of them commits the project to a pipeline.

🔴 ✅ **ALL FIVE LANDED 2026-09-01, AND THE RANKING WAS WRONG IN ONE WAY WORTH RECORDING: THEY ARE
NOT SEPARABLE.** This table prices each row as an independent win, and each one alone is worth much
less than its line suggests — a low sun over a plan-view camera is a diagram with long shadows, a low
camera at noon is a wall of flat boxes, a lens over a HUD photographs the HUD. ***The effect is in
the combination***, so the honest reading of the table is not *do these in order* but **do all five
before judging any of them**. What survives intact is the headline: it took no meshes, no pipeline
decision and no asset budget, which is what item 6 is still waiting behind.
