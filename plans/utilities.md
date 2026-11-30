# Power, Water and Sewage delivery

## Outcome

A Building draws Power, Water and Sewage capacity from plants the player sites, and a shortfall
reaches the Citizens and Businesses inside it as a graded consequence they can explain. Siting a
plant is a spatial decision with a cost, an emission and a labour demand. The alternative is to
import at an Outside Connection for a price.

## Current behaviour (checked 11/30/2026 on `utilities-2`)

| Piece | Built | Where |
|---|---|---|
| Delivered Utility | A Utility Resource stating `link_per_crossing` is delivered. `storage` is `"none"` or `"reserve"`, required beside `link_per_crossing`; `loss_per_road_tile` loads | `RulesetLoader`, `Ruleset.IsDeliveredUtility`, `Ruleset.HasReserve` |
| District | Derived by watershed. Holds one Pool Bin per Good | `DistrictWatershed`, `World.FitDistrictPools` |
| District adjacency graph | Derived. Crossing counts per District pair, and road Tiles credited per District | `DistrictAdjacency.Compute` |
| Utility network row | One saved row per District per delivered Utility, holding the Pool, today's fraction and yesterday's supplied/asked/received/imported, import payment, and reserve draw and refill. Save format 30 | `UtilityFlowTable`, `World.FitUtilityFlows` |
| Daily settle | Road loss added to local demand, local production first, then integer max-flow across the links, then reserves (if `"reserve"`), then Outside Connection imports, then tower refill from leftover production. Runs at the head of the Day's first Tick | `World.SettleUtilityNetworks`, `Simulation.Step` |
| Reserve | A tower is a Building Bin of a `"reserve"` Utility, and a District's reserve is the sum of the towers standing in it. Reserves draw before paying to import, and imports never refill towers | `World.TransmitReserves`, `rulesets/watered.toml` |
| Import at an Outside Connection | A gate is a source attached to the District holding its Lot, worth `import_per_connection` a Day. Cheapest gate first, then the gate's Building id. Fills only what production, links and reserves left short | `World.Import`, `World.ListImportGates` |
| Import price and payment | A `[[hinterland]]` price on a delivered Utility; a gate charges the cheapest price on its own edge. The treasury pays at the settle and the money leaves the city | `Ruleset.ImportPrice`, `World.PayOutside`, `adr/0024` |
| Degraded firing | A pool Utility input caps the application count at `floor(count × delivered)`. It never blocks a Rule | `RuleEngine.Check` |
| Floor-area Readout | Built, Building-scoped | `Readouts.FloorArea` |
| Evidence | Each drawn Utility with today's delivered Ratio, yesterday's received/asked, gross imported units and import payment, billing paid/unpaid when tariffed, and for a reserve Utility the District's current level/capacity with yesterday's draw and refill | `BuildingEvidence.Utilities`, `Evidence.OfBuilding` |
| Shell | Building panel Utilities section with reserve, import and paid lines, the brownout clause in the condition line, attention for a shortfall and for import dependence, a Utilities Building wash, and the city budget's `Utility imports · out` and `utility tariffs · in` rows. A tower's own stock is in Stocks | `Main.Utilities.cs`, `Main.Information.cs`, `Main.Budget.cs`, `Main.Diagnosis.cs` |
| Headless | The evidence dump prints a per-Utility delivered/served/asked/paid/unpaid table, with four reserve columns where a Utility keeps one and imports beneath it | `EvidenceDump.Utilities` |
| Water Body Bin | One Utility Resource per body, filled by runoff, drained downstream | `WaterBodyTable`, `World.RunoffIntoWater`, `World.DrainWaterBodies` |
| Networked Service (`serves = "power"`, `"water"` or `"sewage"`) | Refused at load. These are Resources, not Needs | `RulesetLoader`, `adr/0032`, `adr/0103` |
| Tariff Policy | `[[policy]]` with `tool = "tariff"` and `utility`. `transfer.amount` is money per unit received, local to global, and Govern sets it. One per delivered Utility. Absent means no billing | `RulesetLoader`, `PolicyTool.Tariff`, `Ruleset.TariffOf` |
| Billing | When a Rule drawing a tariffed Utility fires, its Household or Business pays `units per application × fired applications × tariff` to the treasury. A brownout fires fewer applications and bills less. A short payer pays its balance and the rest is waived, never owed. A Business books the payment as expense. A premises Rule drawing a tariffed Utility is refused at load | `RuleEngine.Fire` |
| Billing evidence | One saved row per Building per delivered Utility, holding today's and yesterday's paid and unpaid. Rows retire with the Building | `UtilityBillTable`, `BuildingEvidence.Utilities` |
| Tariff treasury flow | `Tariff` income column, in the Budget panel as `utility tariffs · in` | `TreasuryFlows`, `Main.Budget.cs` |
| Base content | No. `powered.toml` and `watered.toml` are the only files declaring a Utility, and the shell's tool browser still lists "Utilities" as disabled | slice 7 |

- A Building can hold a Local Utility Bin, and a Rule can consume from it. Nothing fills that Bin
  from outside the Building unless the Utility is delivered and keeps a reserve.
- A Building kind may declare a Bin of a *delivered* Utility only where that Utility is
  `"reserve"`, and `storage = "fills"` is refused until Sewage arrives. An undelivered Utility's
  local Bin stays legal.
- A pool term naming a Utility that states no `link_per_crossing` is refused at load, so the
  silent zero `RuleEngine`'s `Marketless` branch used to produce can no longer happen.
- Delivery is structure rather than tuning on a hot reload (`RulesetChange.ResourceDelivery`), and
  so is the storage mode. A Utility that stops being delivered loses its networks and its District
  Pool rows (`World.RetireUndeliveredNetworks`) and its tower Bins keep their stock as plain local
  Bins; what a crossing carries and what a Tile loses stay numbers.
- `FromReserve` is not a part of `Received`. Road loss comes off what the network gathered before
  any consumer is served and nothing records whether a lost unit came out of a tower or off a
  plant, so no column says how much of what a consumer got had been stored.
- A tower is withdrawn from and deposited into through `World.Withdraw` and `World.Deposit`, so the
  Bin bound is asserted at the write and a Rule waiting on a tower wakes. `DistrictMarkets.Moved`
  is reached there and does nothing, because a market row belongs to a Business's stock and a tower
  Bin is a Building's, so a reserve Utility's District market totals stay zero.
- ⚠ `--evidence` refuses a Ruleset with no `[[zone_rule]]`, so `powered.toml` cannot be run through
  the runner. The dump's table is covered by calling `EvidenceDump.Utilities` from a test instead.
  A Ruleset that both declares a Utility and condemns something would close this.
- A Utility is importable only where a Hinterland prices it. A gate on an edge whose Hinterland
  states no price for the Utility imports nothing. Imported units travel the links like a plant's,
  so a District with no gate of its own is served over the network; one the links cannot carry a
  priced gate's units to stays short.
- An import is capped at what the treasury can pay at that gate's price, `floor(balance / price)`
  units. Nothing is owed later, so a short treasury imports part of the shortfall and an empty one
  imports none of it.
- Imported units are gross. A District served only by import buys its road loss as well, so its
  `Imported` exceeds what its consumers receive.

## Decided

- One abstraction for all three, separated by storage (`CONTEXT.md` → Utility, `adr/0031`).
  Power has none and fails within the period. Water drains a reserve first. Sewage fills and
  overflows.
- A reserve is held in Building Bins and never in the District Pool (10/20/2026). A District Pool
  is a market rather than a store (`adr/0139`), so a tower is an ordinary Building Bin of the
  Utility and a District's reserve is the sum of the towers standing in it. Siting a tower is
  therefore a spatial decision like siting a plant, and a tower lost to the bulldozer takes its
  stock with it.
- Delivery is Networked: nobody moves, and there is no Vehicle or congestion (`adr/0032`).
- Utilities ride the Road Graph. The player draws no network. Every Lot is connected by its
  frontage.
- Distribution pools within a District, flows along District adjacency, and imports at an
  Outside Connection for a price (`adr/0013`).
- A plant is a Building with footprint, Materials, emission, Land cost and labour.
- A deficit is a gradient. No Building simply stops.
- A Utility shortfall is a standing state, never a Need (`adr/0103`).
- Upkeep is automatic. There is no maintenance funding lever (`adr/0035`).
- Two Districts are adjacent when at least one road segment has an end in each (D1, 10/14/2026).
  A District across a river shares Utilities only once a bridge exists, and removing the last
  road between two Districts cuts their link. The graph is derived and rebuilds on road edits and
  District re-evaluation.
- A link between adjacent Districts carries a Ruleset amount per Day for each road segment that
  crosses their boundary (D2, 10/14/2026). A plant behind a thin link cannot serve a large
  District, so siting and roads both matter. Per-hop distance loss is rejected as unrealistic.
- Each network loses or gains in proportion to its road length, at a per-Utility Ruleset rate
  (10/14/2026). Power loses a small near-flat fraction, Water leaks, and Sewage gains from inflow
  and infiltration. A sprawling city therefore pays more for the same delivered amount.
- Plants have a rated output per Day, and Buildings draw against it.
- Demand is an input term on an ordinary Rule, and the content author picks its basis per Rule
  (10/14/2026). A home draws per occupant through `apply derived` on Occupancy. A shop or office
  premises Rule draws per floor area, which needs a floor-area Readout. A production Rule draws
  per application. Sewage is an output of the Rule that draws Water, at a fraction of it.
- A short District gives every drawing Rule the same delivered fraction (D3, 10/14/2026). At a
  daily settle this is what a rolling blackout averages to over a Day.
- A short Utility input caps a Rule's application count at the delivered fraction, and the
  firing succeeds at reduced output (D4, 10/14/2026). Goods keep their all-or-band semantics.
  Utility terms differ because nobody holds a stock of electricity. This covers derived counts,
  which otherwise apply in full or fail, so a home degrades smoothly. Each Building records its
  delivered fraction as a standing Readout for the explanation and housing choice. A brownout
  alone is not a Rule failure; whether a sustained one feeds decline is a later decision.
- The treasury owns plants and bills by meter (D5, 10/14/2026). A plant is a staffed Business
  funded by a `[[policy]]` transfer, as a school is. Each drawing Rule pays a per-unit tariff to
  the treasury for what it receives, so a brownout bills less. The payer follows the Rule's
  owner, a Business or a Household. The tariff is a player Policy lever. This is the municipal
  model, and it settles the money circulation row's recipient for utilities.
- The network settles once a Day from the previous Day (D6, 10/14/2026). Each District's supply
  is what its plants produced, and its demand is what its Rules asked for. One flow solve fixes
  every District's delivered fraction for the coming Day. Unused Power is lost at the settle. A
  new plant or a cut road therefore takes effect the next Day, and the readout shows the
  fraction as tomorrow's supply.
  - ⚠ A per-Tick settle, or a cadence between the two, would be more dynamic. Within-Day demand is
    lumpy because only the Rules firing in a Tick ask for anything, so a finer cadence needs
    demand smoothed over a window. Revisit if the one-Day lag reads as unresponsive in play.
- An imported Utility pays its import price only, and no haulage charge (D7, 10/20/2026). The
  price covers delivery to the city's edge. Inside the city, the treasury owns the network and
  already pays for distance through street upkeep and `loss_per_road_tile`. A haulage fee would
  have the treasury pay itself, or need a network owner Borough lacks. Good imports pay no
  haulage either (`adr/0135`). Revisit when the `adr/0133` haulage charge ships for Goods.
- Telecommunications is refused (`0074`). District heating is deferred. Gravity-fed sewage is
  deferred until plant siting proves to be decided by land price alone (`docs/deferred.md`).

## Decisions needed

| # | Question | Candidates | Blocks |
|---|---|---|---|
| D8 | Does treatment discharge into a Water Body | Yes, joining the existing `[water] carries = "sewage"`; or a separate Bin | Sewage slice |
| D9 | Does a sustained brownout feed decline | No; or after a Ruleset duration below a Ruleset fraction | After slice 1 |

## Slices

1. **Power in one test world. Built on `utilities-1`, 10/20/2026.**
   - Ruleset keys: `storage`, `link_per_crossing` and `loss_per_road_tile` on a Utility Resource.
     Stating `link_per_crossing` is what makes the Utility delivered. The fixture is
     `rulesets/powered.toml` — a plant, a per-occupant dwelling draw and a greedy works draw.
   - The settle runs at the head of each Day's first Tick and fixes one fraction per District for
     the whole Day, so a cut road or a new plant reads from the next Day.
   - A short Utility degrades rather than blocks, which is why no field a stopped Rule fills can
     report a brownout. The explanation carries it in its own field.
   - A Utility an `on_fail` link draws counts as drawn. A link holds no Rule Instance of its own
     and runs against the head's, so the readers walk the chain from each Instance's head.
   - A District that has a consumer or a plant owes `loss_per_road_tile × road Tiles` before
     anybody in it is served, and local production covers that total before the links do. So the
     loss falls on an importing District as much as on a producing one.
   - Tests: `DistrictAdjacencyTests`, `UtilityRulesetLoadTests`, `PowerDeliveryTests`,
     `UtilityEvidenceTests`. Driven demonstration in `evidence/utilities-slice-1/`.
   - Gap found: a Lot built in code gets one Tile of ground, so the shell draws no massing for it
     and a wash over a hand-built fixture is invisible. The fixture states its ground.
   - **Known gaps accepted for slice 1.**
     - A District with neither demand nor production pays no road loss, so a pure relay forwards
       what crosses it for nothing.
     - `DistrictAdjacency` gives each pair touching one component of district-less road
       `min(n_A, n_B)` crossings, taken per pair. One District facing a 3-Segment boundary onto a
       component with two neighbors behind it therefore gets 2 + 2 crossings of outbound capacity
       over that 3-Segment boundary, which overstates it.
     - The max-flow picks one optimal split when total supply is short, with no fairness between
       Districts.
     - Dropping `link_per_crossing` on a hot reload closes the Utility's networks and Pool rows;
       restoring it opens new ones at nothing delivered. A Day's production does not survive the
       edit either way.
     - A Day's `produced` and `demanded` saturate at `UtilityFlowTable.Bound` — 10¹⁸, which a
       Ruleset only reaches by stating absurd amounts — rather than wrapping.
2. **Water with a reserve. Built on `utilities-2`, 10/20/2026.**
   - `[[resource]] storage` is a string: `"none"` or `"reserve"`. A `"reserve"` Utility's stock
     stands in Building Bins, so a tower is any Building kind declaring a Bin of it, and a
     District's reserve is the sum of the levels and capacities of the towers standing in it. The
     fixture is `rulesets/watered.toml` — a pump, a per-occupant dwelling draw and a tower kind.
   - The settle runs three max-flow passes on one residual, after local production has covered what
     it can: production surplus to deficits, then each District's own reserve to its own remaining
     deficit and a full reserve's leftover out over free link capacity, then the refill — own
     leftover production into own towers first, then surplus over the links into reserve space.
     Anything left is lost. Continuing on one residual never reduces an earlier pass's flow on a
     source or sink edge, so no pass takes back a delivery an earlier one made.
   - Water drawn from a reserve counts as received, and the delivered fraction is slice 1's
     formula unchanged.
   - Leakage applies to flow and stored water does not decay, so a District with no consumer and no
     plant asks the network for nothing. Its road loss rides on the refill it accepts instead, so
     what arrives pays `loss_per_road_tile × road Tiles` first and only the remainder enters its
     towers. A District whose towers are full or absent takes no refill and loses nothing, and a
     District with a consumer or a plant owes its road loss out of its need as slice 1 has it.
   - A drain takes from each tower in proportion to its level and a refill fills in proportion to
     its free space, through `IntegerMath.MulDivFloor` against an `Int128` basis total, with the
     remainder in ascending Bin slot order. `Invariant.UtilityReserveIsConserved` catches a split
     that fails to place what the settle decided to move.
   - Two saved columns carry the Day's two flows, `FromReserve` and `ToReserve`, and the save
     format is 28. No golden artifact moved, because no baseline Ruleset states
     `link_per_crossing` and `utility_flow` therefore holds no live row in one
     (`tests/Borough.Tests/Golden/README.md`).
   - Power is unchanged. `PowerDeliveryTests.The_powered_settle_is_what_slice_one_measured` pins
     `powered.toml`'s settle magnitudes to the figures measured before this slice.
   - Tests: `UtilityRulesetLoadTests`, `WaterReserveTests`, `UtilityEvidenceTests`,
     `PowerDeliveryTests`, `IntegerMathTests`. Driven demonstration in
     `evidence/utilities-slice-2/`.
   - Observed in the demonstration: a Building panel reports the *District's* reserve while a
     tower's Stocks section reports *that Building's* Bin, and neither says the first is a sum of
     the second. `watered.toml`'s tower ceiling is eight Days of a District that out-draws the
     pump, so no world it describes ever fills one; the driven run states a ceiling of its own
     beside its save. The shell can neither raise nor restore a pump, because the service tool
     refuses a kind declaring no `serves` and a Utility may not be served (`adr/0032`), so a
     demonstration's outage has to be a road rather than a plant.
   - **Known gaps accepted for slice 2.**
     - A new tower Bin opens empty. Changing `storage` between the two modes on a hot reload is
       `RulesetChange.ResourceDelivery` and therefore structure, but the networks survive it with
       the Day's production standing on them; only a Utility that stops being delivered loses its
       rows (`UtilityRulesetLoadTests.Storage_mode_reload_is_structural_and_adopts_without_retiring_delivery`).
     - A District's reserve level and capacity saturate at `UtilityFlowTable.Bound` — 10¹⁸, as
       `produced` and `demanded` already did — in the settle's own arithmetic and in the evidence.
       A Ruleset reaches it only by declaring absurd Bin ceilings.
     - A District with no consumer and no plant pays nothing on water that *leaves* its towers over
       a link, because only a refill it accepts is tolled. That is slice 1's accepted gap in the
       reserve's shape — a District that neither draws nor produces forwards what crosses it for
       nothing — and charging a transit or an export would be a new decision about what fraction of
       a road length a passing unit pays.
     - No column reports the toll a refill pays. `FromReserve` and `Received` do not carry it and
       `ToReserve` reports the net, so an idle District's road loss is visible only as water that
       arrived and did not land. No panel reads such a District either, because nothing there draws
       the Utility.
     - Reading a District's reserve for a Building's evidence walks every Bin slot in the world
       (`World.ReadUtilityReserve`), once per reserve Utility the Building draws. It is a click and
       not a frame — the overlay's `TryUtilityOfBuilding` does not read a reserve — and nothing
       indexes tower Bins per District beside the market index.
     - `evidence/utilities-slice-1/ridge.borough` is a format-27 save and `SaveHeader` refuses
       anything but the current format, so that README's reproduction command cannot open its own
       artifact until the save is regenerated by the writer the README names.
     - `Invariant.UtilityReserveIsConserved` has no test that watches it fire. The settle cannot
       reach it, because a District's drain and refill totals are bounded by the saturated sum of
       the same Bin figures the split then divides by exactly, and a total past that sum would throw
       `BinLevelIsWithinCapacity` inside `Deposit`/`Withdraw` first.
     - Every `WaterReserveTests` world holds two Districts, so the three passes over a relay
       topology — A–B–C with the middle District relaying and holding a tower — are untested. Slice
       1's `PowerDeliveryTests` shares the limit; slice 2 is what made the link residual carry three
       passes.
     - Where several Districts' reserves could cover one deficit the max-flow picks one optimal
       split, with no fairness between them. Slice 1's gap, unchanged.
     - Nothing says how much of what a consumer received had been stored, because the roads are
       paid out of the gathered total before any consumer is served.
     - `RulesetKeyNotes`' `[[resource]] storage` note describes a shape the loader now refuses. It
       reads as licence for an undelivered Utility to keep a tower Bin and it states only one
       direction of the coupling with `link_per_crossing`. It is the authored half of
       `docs/ruleset-reference.md` and of the schema description an editor completes from, so
       correcting it regenerates both artifacts.
     - `docs/adr/0048` carries slice 2's refusals in its count and not in its enumeration, and the
       enumeration still names the nonzero-`storage` refusal that the storage mode replaced.
       `RefusalCountTests` holds the number alone, which is why the stale list passes. The ADR's own
       text names this failure, so the list needs slice 2's four refusals and the dead clause struck.
3. **Sewage.** Storage that fills, generated as an output of Water-drawing Rules. Inflow grows
   with road length. Overflow raises the pollution layer, which lowers Fertility. Resolve D8.
4. **Import at an Outside Connection. Built on `utilities-4`, 10/20/2026.**
   - Ruleset keys: `import_per_connection` on a delivered Utility `[[resource]]`, and a
     `[[hinterland]] prices` entry naming that Utility. The loader refuses either without the
     other, and refuses both on an undelivered Utility.
   - A second pass over the residual network the link solve leaves. Each gate is a source attached
     to the District holding its Lot, so imported units travel the links like a plant's. Gates are
     bought cheapest first, then by the gate's monotonic Building id — not its slot, which is
     recycled.
   - The treasury pays at the settle for what that settle bought, and the money leaves the city to
     the Outside (`adr/0024`). It is a treasury expense beside street upkeep, not a charge on the
     drawing Rules; slice 5's tariff is what recovers it.
   - Imports fill only the deficit the plants and the links left, so a plant's unit is never
     displaced by a bought one.
   - A Hinterland's price for a delivered Utility is a gate's import price and nothing else. The
     District Pool row for one opens at zero rather than at `ImportCeiling`, so `--market` prints
     no price for a market nobody buys in and the number stays out of the State Hash.
   - Saved state: `Imported` and `ImportPaid` per District per Utility. Save format 27 → 28. No
     golden moved, because the golden session runs `declining.toml` and only `powered.toml`
     declares a delivered Utility, so the two new columns hash over an empty table.
   - Tests: `PowerImportTests`, `UtilityRulesetLoadTests`, `UtilityEvidenceTests`,
     `CityBudgetTests`. Driven demonstration in `evidence/utilities-slice-4/`.
   - **Known gaps accepted for slice 4.**
     - A short treasury caps the import at `floor(balance / price)` units and an empty one imports
       nothing. There is no debt, so the District goes short instead, and nothing in the shell
       warns that the balance is what is rationing it.
     - Gates are augmented one at a time in price order rather than solved as a min-cost flow, and
       they share the links. A cheap gate's flow can saturate a link a dearer gate needed, so
       neither the cheapest bill nor the largest total import is guaranteed.
     - A Ruleset may price a Utility on an edge that holds no gate. Nothing refuses that and
       nothing ever charges the price.
5. **Billing. Built on `utilities-5`, 10/20/2026.**
   - The charge happens at firing, on what the Rule received, so a brownout bills less without a
     second rule. It never blocks: a Utility term still never stops a Rule.
   - A payer short of the bill pays its balance and the rest is waived and reported as unpaid.
     Blocking would contradict D4, and carrying it as debt would be an automatic overdraft.
   - The tariff recovers from the drawing Rules what slice 4's imports cost the treasury.
   - The tariff is a `[[policy]]` with `tool = "tariff"`, read at firing rather than swept. The
     player sets it with Govern; the Ruleset's amount is the default. Save format 29.
   - `rulesets/powered.toml` circulates money: the dwelling's Households and the works' Business
     pay the tariff, and the plant is a staffed `generation` Business funded by a `plant_funding`
     transfer on `school_funding`'s shape.
   - Tests: `UtilityTariffLoadTests`, `UtilityBillingTests`, `PowerTariffTests`. Driven
     demonstration in `evidence/utilities-slice-5/`.
   - **Known gaps accepted for slice 5.**
     - The Building panel's network line reports the settle that fixed today's fraction as
       "yesterday", so on the Day after a cut it reads `served 0` above a full bill for that Day.
     - No verb closes the Building panel, so a driven run cannot photograph the Budget panel's
       amounts with a Building selected.
6. **Critical loads.** A Ruleset flag on a Building kind serves it in full before the rest share
   the remainder, as real load shedding protects hospitals and pumping. Take this up once a
   critical kind draws a Utility. Water pumping that draws Power makes a power shortage cascade
   into a water shortage.
7. **Base content.** Add the three Utilities and their plants to `rulesets/base/`, and enable the
   shell's Utilities tool category.

## Acceptance for slice 1

Met on `utilities-1`. `PowerDeliveryTests` carries the first six lines, `FactorioTests` and the
Golden fixtures carry the equivalences, and `evidence/utilities-slice-1/` carries the last.

- A headless test world has two Districts joined by one road, one plant and consumers in both.
  Power reaches the far District through adjacency.
- Removing the joining road leaves the far District short from the next Day. Its consumers run at
  the delivered fraction, succeed rather than fail, and the explanation names Power.
- A per-occupant home Rule and a greedy production Rule both run at the delivered fraction.
- With link capacity below the far District's demand, adding a second crossing road raises its
  delivered fraction.
- Restoring the road, or placing a second plant there, restores full delivery the next Day.
- Unused Power does not carry over, and network loss grows with road length — in the District that
  generates the Power and in the one that imports it.
- Replay, save/reload and thread-count equivalence hold. `DerivedRebuildAuditTests` covers the
  Pool-to-network index and that a rebuild does not change the next settle's output; the adjacency
  graph's rebuild stability is held by
  `DistrictAdjacencyTests.Results_are_sorted_unique_and_unchanged_by_derived_rebuild`, since
  `Compute` rebuilds the graph whole at every settle and nothing else reads it.
- A driven demonstration shows the outage and the recovery in the shell.

## Acceptance for slice 2

Met on `utilities-2`. `WaterReserveTests` carries the settle lines, `UtilityRulesetLoadTests` the
loader's, `UtilityEvidenceTests` the readings, `PowerDeliveryTests` Power's equivalence, and
`evidence/utilities-slice-2/` carries the last.

- A Utility declaring `storage = "reserve"` carries stock between Days in the Bins of the towers
  standing in each District. One declaring `"none"` carries nothing, and `"fills"` is refused.
- A District whose supply is cut covers its whole need out of its own towers at full delivery and
  takes its demand and its road loss out of them each Day. The Day their level falls short of that
  need it delivers the fraction they cover, and the Day after it delivers nothing.
- Restoring the supply returns delivery to full and refills the towers at what the links leave.
- A tower's share of a drain and of a refill is proportional to its level and to its free space,
  and a District's reserve never exceeds the capacity of the Bins holding it.
- A District with no consumer and no plant draws nothing off a short network for its towers, pays
  its road loss out of the refill it takes, and loses nothing on a Day it takes none.
- A save taken mid-drain resumes identically, a rerun from the same seed reaches the same state,
  the thread count does not change it, and a reload that removes delivery leaves the towers holding
  their water. `powered.toml`'s settle magnitudes are what slice 1 measured.
- A driven demonstration shows the reserve filling, draining Day by Day through an outage, the
  brownout it postponed, and the refill after the repair.
