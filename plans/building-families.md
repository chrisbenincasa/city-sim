# Building families

## Outcome

Every Building in a shipped Ruleset draws a family body that meets the
[variety bar](appearance-families.md#variety), and no kind or Lot shape falls back to a box.
This file tracks each family's state and the families still missing. The family format and the
picking rule live in [appearance-families.md](appearance-families.md).

## Families

"Meets the bar" means each size band draws at least four forms, a form being a roof shape plus a
plan, and neighbors across runs never share a form and pitch within 5 degrees.

| Group | Families | Lots | Forms | Variety | Periods | Where |
|---|---|---|---|---|---|---|
| Narrow detached houses | `house-detached-*`, `house-narrow-*` | 1–3 storeys, 8–11 m | 18, 17 under 10 m | Meets the bar | 10 / 4 / 4 | `founding-period-share` |
| Rowhouses | `rowhouses`, `rowhouses-*` | 2–3 storeys, 4–12 m, up to 16 m deep | 15, 14 at 12 m | Meets the bar | 6 / 3 / 6 | `rowhouse-periods` |
| Attached apartments | `corridor-`, `two-unit-`, `walkup-apartments*` | 3 storeys, 20–36 m | 8 per band | Meets the bar | 5 / 1 / 2 | #242 |
| Detached apartments | `detached-corridor*`, `detached-walkup*`, `detached-two-unit*` | 4–5 storeys, 16–64 m | 7–8 | Meets the bar | 5 / 1 / 2 | #242 |
| Shop houses | `shop-house-*` | 2–4 storeys, 4–24 m | 9 | Meets the bar; parades stand detached (#243) | 6 / 2 / 1 | #244 |
| Detached shops | `detached-shop-*` | 2–3 storeys, 16–60 m, 12–28 m deep | 7 | Meets the bar; one store per Building | 1 / 2 / 4 | main, #253 |
| Workshops | `workshop`, `workshop-*` | 2 storeys, 28–36 m | 6 | Meets the bar on a fixture preset only | 2 / 2 / 2 | #245 |
| Wide houses | `house-terrace`, `house-front-gables`, `house-villa`, twelve `house-<form>` | 1–3 storeys, 12–84 m, 8–36 m deep | 10–11 per band, 4 deep | Meets the bar | 3 / 5 / 7 | main, #247 |
| Perimeter forms | `perimeter-*` | Perimeter and back-to-back, 3–11 storeys, from 16 m; `gable-front` to 6 | 6 | Meets the bar on forms; 5% of neighbor pairs repeat (#272) | 0 / 2 / 4 | main, #255, `midrise-periods` |
| Schools | `school-roof-play`, `school-ribbon`, `school-board` | 2–6 storeys, 20–400 m | 3 | Not checked | 1 / 1 / 1 | `school-port` |
| Gates | `gate-interchange`, `gate-hall`, `gate-station`, kind port | 2–6 storeys, 20–400 m | 3 | Not checked | 1 / 1 / 1 | `school-port` |
| Prewar apartments | `prewar-apartments`, `prewar-apartments-balconies`, `prewar-apartments-shops` | 4–11 storeys | 3 families | Shares its bands with the perimeter forms at weight 1 to their 3; narrow 4-storey `base` lattice Lots draw only these 3 | 3 / 0 / 0 | main, `midrise-periods` |
| Mansions | eleven `house-mansion-<style>` | 2–3 storeys, 28–84 m, 16–36 m deep | 11 styles, 9 plans | Not checked | 7 / 1 / 3 | #262 |
| Towers | `tower-point`, `tower-stepped-point`, `tower-l`, `tower-h` | any | 4 families | Not checked | 0 / 4 / 0 | main |
| Panel slabs | `panel-slab`, `panel-slab-plain`, `panel-slab-balconies` | 12–24 storeys | 3 families | Not checked | 0 / 3 / 0 | main |
| Corner shop with flats | `corner-shops-with-flats` | 3 storeys, 20–28 m | 1 | Not checked | 1 / 0 / 0 | main |
| Office-warehouse | `office-warehouse` | 2 storeys, 32–40 m | 1 | Not checked | 0 / 0 / 1 | main |
| Centre strip | `centre-strip` | any shopfront | 1 | Not checked | 0 / 1 / 0 | main |

"Families" in the Forms column counts families, not checked forms, so the true form count can be lower.
A mansion is a large detached house set back behind deep grounds. The mid-rise brick families
that used the name are now prewar apartments. A mansion family's run shares a style, and each
Building draws its own plan from its own seed. In `gridded` at Tick 1, 166 of 928 Buildings draw a
mansion and 103 of them are contemporary. Every mansion there holds several Households, so the
single-family grounds do not yet draw in a shipped Ruleset.

Periods counts forms as traditional / mid-century / contemporary under
[the drawing's period mix](../docs/07-the-drawing.md#22-contemporary-first). The counts are a first
reading of names and renders, not a reviewed classification.
Rowhouses weigh 7, 6 and 3 by period and draw 51% contemporary, 22% mid-century and 27% traditional
of `traded`'s 353 rowhouses.

## Where each family draws

Headless `--appearance appearance/test-street`, seed 1, 10,000 Citizens, 600 Ticks, on
`wide-house-variety`. Each Ruleset populates its own lattice.

| Ruleset | Buildings | Box fallbacks | Families that draw |
|---|---|---|---|
| `base/ruleset.toml` | 1,629 | 658 dwellings, 4 ports, 1 shopfront | wide houses 801, office-warehouse 11 |
| `traded.toml` | 1,479 | 266 dwellings, 31 shopfronts | narrow houses, rowhouses, attached apartments, shop houses, prewar apartments, towers, centre strip |
| `gridded.toml` | 840 | 9 dwellings | wide houses 782, office-warehouse 19 |
| `pictured.toml` | 3,712 | 78 shopfronts | dwellings all drawn; centre strip 26 |
| `platted.toml` | 134 | none | detached apartments, wide houses, prewar apartments, panel slabs, office-warehouse |

The base game is founded by the player from empty Ground, so a populated lattice may not show
the Lots a player makes. `--appearance` builds that synthetic city and ignores `--log` (#248), so
`FoundingPeriodProbe` replays `rulesets/base/founding.borough` instead. The base Ruleset sets
`block_pattern = "perimeter"`, so every founding Lot is a Perimeter Lot at 3–4 storeys, with
footprints 16–60 m wide and 16–60 m deep. No detached family admits them. At Day 45 the run
stands 125 Buildings, and the city stops at 128:

| Kind | Buildings | Box fallbacks | Families that draw |
|---|---|---|---|
| dwelling | 102 | none | perimeter forms 97, prewar apartments 4, attached apartments 1 |
| shopfront | 21 | none | perimeter forms 21 |
| school | 1 | none | `school-roof-play` |
| port | 1 | none | `gate-hall` |

Every Building draws a family body. Of the 123 that are not civic, 80 draw a contemporary form, 39
a mid-century one and 4 a traditional one.

The base lattice's 4–12 m deep footprints come from its 16 m deep parcels, which a founding run
does not make. They need no family. The box counts above for `base/ruleset.toml` predate the
detached shops.

## Missing families

### Kinds with no family body

| Kind | Declared in | Draws as |
|---|---|---|
| clinic, hospital | `care`, `pictured`, `profile-services` | box |
| primary, secondary, college, university | `schooling` | box |
| office | `offices`, `pictured` | no family, not even box |
| plant, works, gate | `powered` | no family, not even box |

### Lot shapes with no family

| Lot shape | Box fallbacks | Candidate family |
|---|---|---|
| Detached dwelling, 2–3 storeys, 4–32 m wide and 4 m deep, or 4–8 m wide | base 658 | None; only the synthetic base lattice makes it |
| Detached dwelling, 2–3 storeys, 8 m wide, 20–28 m deep | gridded 9 | Deeper narrow houses |
| Perimeter dwelling, 3 storeys, 4–12 m wide, 20–24 m deep | traded 170 | Deeper rowhouses or rear wings |
| Perimeter dwelling, 3 storeys, 16–20 m wide | traded 96 | Wide houses at 3 storeys in a Perimeter block |
| Courtyard dwelling, 5–6 storeys, 36–120 m | traded 26 | Courtyard apartment block |
| Pad-site shopfront, 1 storey, 24 × 16 m | pictured 78, traded 24 | Standalone store, diner or filling station |
| Sales-yard shopfront, 1 storey, 24 × 40 m | traded 4 | Car lot or garden center |
| High-street shopfront, 3 storeys, 120 m | traded 2 | Department store |
| Precinct shopfront, 1 storey, 120 × 88 m | traded 1 | Shopping center |

## Next

1. Add pad-site stores, the largest shopfront gap on `traded` and `pictured`.
2. Draw the single-family mansion grounds in a shipped run. Every mansion holds several Households
   today; the board row "Single-family mansions" owns the Lot that holds one.
3. Check mansion variety against the bar. A mansion run shares a style, so neighbors repeat a
   style while their plans differ.
4. Set mansions further back from the Street. A 14 m least house depth reads at the right size,
   but the houses still stand fairly close to the frontage.
