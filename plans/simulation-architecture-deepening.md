# Simulation engine architecture deepening — implementation plan

- **Pinned baseline:** `345bd359` on `main` (2026-11-30)
- **Scope:** `src/Borough.Core/` (~92.7k LOC) evaluated against the target scale (`1,000,000 Citizens`, `15.6 ms` Tick at 4× per `plans/0013-tick-budget.md` and `docs/05-technical-architecture.md`)
- **Vocabulary:** Domain terms follow [`CONTEXT.md`](../CONTEXT.md). Architectural terms follow *module, interface, implementation, depth, deep, shallow, seam, adapter, leverage, locality*.
- **Rollout discipline:** Every lane splits into **Phase A (State-Hash-neutral)** and **Phase B (deliberate re-baseline)**. Land all Phase A slices first so every structural and algorithmic win is verified against unchanged golden hashes (`ReplayTests`, `FactorioTests`, `DerivedRebuildAuditTests`, `RouteWorkerTests`), then execute Phase B slices with deliberate golden re-recording per `tests/Borough.Tests/Golden/README.md`.

---

## Tracking table

| Lane | Deepening | Strength | Status | Phase A (Hash-neutral) | Phase B (Re-baseline) |
|---|---|---|---|---|---|
| **1** | Per-Tick activity scheduling (Wheel & Active Roster) | Strong *(Top pick)* | **Phase 1A & 1B complete (merged #276, #284)** | **Done (0 golden hash diff):** Generalised `TwoLevelWheel` / `DayWheel` / `DerivedSlotSet` / `DerivedSlotBitset`; `TravellerWheel`, `LiveTravellers`, `EndedTrips`, `CommuteRoster` dirty-bucket `Order`; `Rows.Derived` back-links & `Pending*Retire`; `ShoppingActive` & `SellerTopologyVersion`; `CivicProgressWheel`, `CivicRoutineWheel`, `CivicActive`, `UnregisteredCivic`, `CivicOccupancy`, `Booked` travel-time cache, `CareHistory` FIFO; `AtWorkCitizens` active bitset | **Done (SaveFormat 31, goldens re-recorded, merged #284):** Split `WorkSchedule` → `Movement/ShiftSchedule` + `Rules/WorkAccrual`; event-driven per-Citizen wages (`ShiftAccruedAt` + `CountOnDutyTicks`) & per-Business `OnDutyLabourRate` (`ShiftEdgeWheel`, `LabourWakeWheel`, `LabourAccruedAt`, `BusinessTable.LabourRemainder`); removed `CommuteEngine` `AwayTime` scan & `AtWorkCitizens`; eager unlink/free in `World.RetireCitizen`/`RetireHousehold` |
| **2** | Budgeted, cached, parallel-ready Routing seam | Strong | **Phase 2A merged; 2B complete (`sim-deepen-lane-2b`)** | Single `Routing` module; `RoadGraph`-cached `UnitBound`; `maxCost` cutoff; mode-aware `Exact` `RouteCache`; single parallel batch pool (`Commute`, `Employment`, `Service` + sibling dedupe); lazy `RoutingPartition`/`TravelTimeMatrix`; geometric `CarParkResidency.Grow` | **Done (0 golden hash diff on shipped fixtures):** `TripFate.Stranded` on bulldozed Segments (`TryEnter`, `TryLeave`, `TryBeginLeg`, and same-Tick `StrandOnBulldozedCurrentHops`), closing the `TrafficIsConserved` hole |
| **3** | Bin Rule evaluation vs. settlement & parallel `Decide` | Strong | **Phase 3A complete (merged); Phase 3B ready** | Pre-`Decide` barrier; parallel `Decide` → `RulePlan` → fast `Settle` (per-Bin/market touched stamp); 5 internal term adapters; `ServiceAllowance` & non-empty seller indexing | Decouple `ShoppingEngine.IsReplenishment` off `EventWheel`; fix 3 `RuleEngine`/wake bugs; bounded market wake budgets (`adr/0139`) |
| **4** | Canonical money settlement & treasury flow accounting | Strong | **Phase 4A complete (merged); Phase 4B ready** | Single `MoneySettlement` module (sole `MoneySupply.Issued` writer); non-destructive per-channel flow counters; `BinTable.DrawCost` `MulDivFloor` + `Capacity` encapsulation | Unconditional L16 rent-arrears settlement on export/land-sale/demolition credits; `BinTable._cost` drawdown on spoilage & consumption |
| **5** | Narrow `World`, Land Market, Road Edit & staggered Day sweeps | Worth exploring | **Phase 5A complete (merged #283); Phase 5B ready** | `Landowner → Lots` intrusive list; `RebuildDerived` `O(1)` `Append`; unified `RoadEditor` (`ApplyConnect` + `World.Streets`); extract `LandMarket`, `UtilityNetwork`, `Hydrology`; delete `World.Land.cs` pass-throughs; `BlockPattern` descriptor table | `O(1)` log2-wealth land-buyer buckets + uniform draw (`adr/0178`); move `TimeCutOffBuildings` before `Commit`; move `BusinessTaxEngine` out of `Wake`; stagger independent Day sweeps off midnight |
| **6** | Spatial indices, `Evidence` alignment & `Ruleset` factoring | Worth exploring | **Done (hash-neutral)** | `CellSlotMap<T>`; `Frontage` `Segment → Lots` + explicit `LotResidency`; `DistrictWatershed` zero-alloc + `MapLayers` dirty-Chunk pollution; `Evidence.OfBuilding` Business Bin/pressure fixes + shared predicates; `Ruleset` `sealed record` + `ResourceDefinition[]` + `O(1)` lookups | *(None — 100% hash-neutral)* |

---

## Global constraints & invariants (apply to every lane)

1. **Zero Godot references** in `Borough.Core` (`adr/0002`).
2. **Integer / Q16.16 arithmetic only** (`BOR0201`–`BOR0207`), no `Dictionary`/`HashSet` enumeration (`BOR0301`), no `System.Random` (`BOR0302`), unique `PurposeTag` (`BOR0801`–`BOR0803`), no reference types in hot simulation state (`BOR0701`), all table fields declared via `Rows` (`BOR0901`).
3. **Every new `Rows.Derived` column** must be cleared and rebuilt deterministically inside `World.RebuildDerived()` and verified by `DerivedRebuildAuditTests` and `FactorioTests`.
4. **Order recoverability (`05 §3`):** A `Derived` list or wheel bucket may remain `Derived` only if its iteration order is recoverable from saved state (ascending slot order via `Append` on rebuild + lazy bucket sort on walk, matching `CommuteRoster` and `BuildingResidency`).
5. **Thread-count equivalence (`05 §4`):** Every parallel loop (`RouteWorkerCount` in Lane 2, parallel `Decide` in Lane 3) must produce bit-identical State Hashes for `threads=1` and `threads=8`.

---

## Lane 1 — Per-Tick activity scheduling (Wheel & Active Roster)

### Problem summary
Four Phase 4 modules bypassed `EventWheel` and scan all Citizens or Households every Tick:
- `CivicEngine.Step` (`Rules/CivicEngine.cs:81-117`): `Ensure` grows `CivicTable` to 1 row per Citizen; scans all rows every Tick; nests `O(C²)` `Occupied` (`:444`) and `O(W·B·C)` `FindBed` (`:368`); runs `WalkRouting.Cost` every Tick for every `Booked` Citizen (`:243`); wipes & rebuilds `_people` / `_families` `Dictionary` on any death.
- `ShoppingEngine.Step` (`Rules/ShoppingEngine.cs:54-88`): scans all `ShoppingTable` rows every Tick for `Stage != 0`; `Retire` (`:529`) clears and rebuilds `_byHousehold` `Dictionary` **per dead Household** (`O(D·H)`); `AnySeller` (`:261`) rebuilds a 66k-int 2D prefix-sum grid per Good every Tick.
- `CommuteEngine.Generate` (`Movement/CommuteEngine.cs:134-143`) and `WorkSchedule.Accrue` (`Movement/WorkSchedule.cs:150-188`): both scan all `Citizens.Rows.SlotCount` every Tick whenever `WorkSchedule.Runs(_world)` is true.
- `TripEngine.AdvanceTravellers` / `ReleaseEnded` (`Movement/TripEngine.cs:808, 910`): scan high-water `SlotCount` every Tick; `CommuteRoster.Order` (`Simulation.cs:551`) checks all 4,096 buckets every Tick.

### Phase 1A — State-Hash-neutral implementation spec

#### 1A.1 Generalised Wheel & Active Roster modules (`src/Borough.Core/Tables/` or `Rules/`)
Honours `adr/0056` (**one wheel per scheduled table**, two levels: `2,048` fine Tick buckets + `128` coarse Day buckets).

- **`TwoLevelWheel` (ref struct / lightweight helper over column spans):**
  - Parameterized over two `WheelBuckets` adapters:
    - **`SavedWheelBuckets`** wrapping `WheelBucketTable` (`EventWheel` and `LifeStageWheel` keep exact existing saved layout and State Hash).
    - **`DerivedWheelBuckets`** holding flat `int[size]` `_head`, `_tail`, and `bool[size]` `_unsorted` (sorted into ascending slot order lazily on drain using reusable scratch, matching `CommuteRoster`'s proven pattern).
  - Core operations: `Arm(slot, now, dueTick, nextCol)`, `Disarm(slot, bucket, nextCol)`, `Cascade(tick, dueCol, nextCol)`, `DrainDue(tick, nextCol, intoScratch)`.
  - `EventWheel` and `LifeStageWheel` become thin domain wrappers over `TwoLevelWheel` / `DayWheel` (preserving their existing public surfaces and `Invariant.RuleInstanceIsArmedOrWaiting`).
- **`DerivedSlotSet` (reusable `Derived` intrusive active list with ascending-slot drain):**
  - Flat `_head` / `_tail` + `_count` + `bool _unsorted` + intrusive `Rows.Derived<int>` `next` column (and `Rows.Derived<byte>` membership bit or `slot+1` sentinel so `Add`/`Remove` are idempotent `O(1)`/`O(k)` with zero double-linking).
  - For frequent `Remove` (like `CivicActive`, `ShoppingActive`, `TravellersLive`), use a **doubly-linked `Derived` intrusive list** (`prev` + `next` `Rows.Derived<int>` columns — `O(1)` add, `O(1)` remove, `O(1)` membership test `prev != 0 || head == slot + 1`, plus `DrainOrdered(scratch)` when ascending slot order is required!).
  - *Why doubly-linked?* `IndexList.Remove` is `O(length)` singly-linked; removing a finished Traveller or healed Citizen from an active list of 50,000 rows must be `O(1)`! Two `Derived` `int` columns cost 8 bytes/row, zero saved bytes, zero hash bytes, and guarantee `O(1)` unlink on every transition.

#### 1A.2 Eliminate engine-private `Dictionary` caches (`CivicEngine`, `ShoppingEngine`)
- **New `Rows.Derived` back-link columns:**
  - `CitizenTable.CivicRow = _rows.Derived<int>("civic_row")` (slot+1 encoded, `0` = none).
  - `HouseholdTable.FamilyCareRow = _rows.Derived<int>("family_care_row")` (slot+1 encoded).
  - `HouseholdTable.ShoppingRow = _rows.Derived<int>("shopping_row")` (slot+1 encoded).
- **Delete:** `CivicEngine._people`, `CivicEngine._families`, and `ShoppingEngine._byHousehold`.
- **`PendingRetire` staging (strictly hash-neutral in 1A):**
  - Add `DerivedSlotSet` `World.PendingCivicRetire`, `World.PendingFamilyCareRetire`, `World.PendingShoppingRetire` (linked via `Derived` columns on `CivicTable`, `FamilyCareTable`, `ShoppingTable`).
  - Inside `World.RetireCitizen(slot)`: if `Citizens.CivicRow[slot] != 0`, enqueue that `CivicTable` row onto `PendingCivicRetire` and clear `Citizens.CivicRow[slot] = 0`.
  - Inside `World.RetireHousehold(slot)`: if `Households.FamilyCareRow[slot] != 0`, enqueue onto `PendingFamilyCareRetire` and clear; if `Households.ShoppingRow[slot] != 0`, enqueue onto `PendingShoppingRetire` and clear.
  - At the exact Phase 4 points where `CivicEngine.Step`, `CivicEngine.CleanFamilies`, and `ShoppingEngine.Step` previously discovered dead handles, drain the corresponding `Pending*Retire` list in ascending slot order and free those rows (`O(departures)` instead of `O(population)` / `O(D·H)`!).
- **`World.RebuildDerived()`:** Clear all 3 back-link columns and 3 `Pending*Retire` lists, then walk `CivicTable`, `FamilyCareTable`, and `ShoppingTable` in ascending slot order, repopulating back-links for live resolving handles and queuing any already-severed rows into `Pending*Retire` (identical to live run!).

#### 1A.3 `CivicEngine` `O(due + active)` scheduling, occupancy counters & `Booked` cache
- **Two `Derived` structures on `CivicTable` (owned on `World`, rebuilt in `RebuildDerived`):**
  1. **`CivicProgressWheel` (`DerivedWheelBuckets`, fine 2,048 Tick buckets):** Every live `CivicTable` row whose `ProgressAt` is set sits in bucket `ProgressAt % 2048` (recurs every `Ticks.PerDay` = 2,048 Ticks → ~1/2048th of population per Tick!). When `RoutineAt > 0` and `Stage == None` and `IllnessSeverity == 0`, also track in a `Derived` two-level **`CivicRoutineWheel`** (2,048 fine + `CoarseDays` coarse — or overflow bucket if `RoutineDays >= CoarseDays`).
  2. **`CivicActive` (doubly-linked `Derived` list):** Membership predicate = `Stage != VisitStage.None || IllnessSeverity > 0 || (Rules.Runs && TreatedUntil > tick)` — i.e., every row that could possibly transition in `Continue`, trigger `MissWork`, or participate in `Schedule`. Maintained via a single helper `CivicEngine.SyncActive(row, citizen)` on every `Stage` / `IllnessSeverity` write.
- **Per-Tick `CivicEngine.Step(tick)` becomes:**
  1. On `tick % Rules.Interval == 0`, only `Ensure` **newly created** Citizens (track a `Derived` `UnregisteredCivic` list populated by `World.CreateCitizen`/`Bear`/`TryArrive` instead of scanning all 1M Citizens every `Rules.Interval` Ticks!).
  2. Drain `PendingCivicRetire` (ascending slot order) and free.
  3. Collect the union of `{ CivicProgressWheel.Due(tick), CivicRoutineWheel.Due(tick), CivicActive }` into a reusable scratch array, deduplicate via a per-Tick stamp (`int[] _visitedTick`), sort ascending by `row` slot, and run the exact existing `Progress` / `Continue` / `MissWork` body!
     - *Exact same slot order, exact same RNG draws, zero State Hash change!*
  4. `CivicEngine.Schedule(tick)` iterates **`CivicActive`** instead of `0..State.Rows.SlotCount`!
- **`Derived` facility occupancy counters (`BuildingTable` or `World.CivicOccupancy`):**
  - Maintain `int[] _consultationCount`, `_inpatientCount`, `_hospitalOutboundCount` (indexed by Building slot, updated whenever `CivicTable.Stage` or `Provider` changes, rebuilt in `World.RebuildDerived()`).
  - Replace `CivicEngine.Occupied(building, stage)` (`O(C)`) with an `O(1)` array read!
  - Track a `Derived` `HealthBuildings` list (Buildings where `ServedBy(kind) == Need.Health`) so `FindBed` iterates only health Buildings (`O(H_buildings)` instead of `O(all_buildings × C)`).
- **`Booked` travel-time cache (`Derived` columns on `CivicTable`):**
  - `BookedFrom` (`int` Building slot), `BookedProvider` (`int` Clinic slot), `BookedRoadVersion` (`uint`), `BookedCost` (`TravelTime`).
  - In `Continue` (`stage == VisitStage.Booked`), reuse `BookedCost` whenever `from == BookedFrom && clinic == BookedProvider && _world.Roads.Version == BookedRoadVersion`. Eliminates 99.9% of per-Tick A\* calls while preserving identical results!
- **`CareHistory` ring-buffer eviction:** Track oldest live slot / FIFO intrusive list on `CareHistoryTable` (`Derived`) so `Trace` evicts in `O(1)` instead of scanning `history.Rows.SlotCount`.

#### 1A.4 `ShoppingEngine` `O(active)` outing loop & dirty `AnySeller`
- **`ShoppingActive` (doubly-linked `Derived` list on `ShoppingTable`):**
  - Membership predicate = `Stage != 0`. Updated at every `Stage` write (entry at `Consider:149`, exit at `Continue:336, 403, 412`, `Retire`).
  - `ShoppingEngine.Step` drains `PendingShoppingRetire`, then collects only `ShoppingActive` rows into `_active`/`_order` and shuffles via `PurposeTag.ShoppingSettleOrder` — identical order, `O(active_outings)` instead of `O(Households)`!
- **Dirty invalidation for `AnySeller`:**
  - Add a `uint _sellerTopologyVersion` counter on `World` bumped whenever `FitBusiness`, `UnfitBusiness`, `Premise`, `Unpremise`, `DestroyBusiness`, `CreateBuilding`, or `Adopt` modifies Business stock Bins or locations.
  - `ShoppingEngine.AnySeller` rebuilds `_sellers[good]` only when `_sellersVersion[good] != _world.SellerTopologyVersion` instead of every Tick!

#### 1A.5 `TripEngine` arrival wheel, `EndedTrips` list, `CommuteRoster` & `AtWork` list
- **`TravellerWheel` (two-level `Derived` wheel on `TravellerTable.ArrivesAt`) + `LiveTravellers` (doubly-linked `Derived` list):**
  - `TravellerTable.Create` adds to `LiveTravellers` and arms into `TravellerWheel` at `ArrivesAt`.
  - `TripEngine.AdvanceTravellers(tick)` cascades at Day boundary, drains due Travellers (`ArrivesAt <= tick`) in **ascending slot order** (preserving exact VDF load order!), advances hops/legs, and either re-arms at the new `ArrivesAt` or removes from `LiveTravellers` and frees.
  - `VisibleAgents.In` iterates `LiveTravellers` instead of high-water `Travellers.Rows.SlotCount` (and checks AABB bounds before walking `RouteHopTable`!).
- **`EndedTrips` (`Derived` intrusive list on `TripTable`):**
  - `TripTable.Resolve(slot, fate)` appends `slot` to `EndedTrips`.
  - `TripEngine.ReleaseEnded()` drains `EndedTrips` in ascending slot order (or `PopFront` since `ReleaseEnded` only sums counters and frees rows — wait: **check `FreeHead`!** Freeing Trips/Legs/Hops in ascending slot order keeps `FreeHead` identical to the old loop! So sort `EndedTrips` ascending before freeing to stay 100% State-Hash-neutral!).
- **`CommuteRoster.Order` (`Simulation.cs:551`):**
  - Remove the unconditional 4,096-bucket loop; maintain a small dirty-bucket list or let `Departing()`/`Returning()` keep sorting lazily (verifying no test depends on eager post-Commit sort — if `DerivedRebuildAuditTests` checks `CommuteNext`, sort only dirty buckets in `O(dirty)`!).
- **`AtWorkCitizens` (doubly-linked `Derived` list on `CitizenTable`):**
  - Maintained whenever `CitizenTable.Activity` transitions to/from `CitizenActivity.AtWork` (and on `RetireCitizen`).
  - Phase 1A routes `CommuteEngine.Generate`'s `AwayTime` check (`:136`) and `WorkSchedule.Accrue` (`:162`) over `AtWorkCitizens` (ascending slot order) instead of scanning all 1M Citizens (cutting night-time / non-working scans immediately while staying 100% State-Hash-neutral until Phase 1B!).

#### 1A PR slices & verification
1. **Slice 1A-1:** Generalise `TwoLevelWheel` / `DerivedWheelBuckets` + `DerivedSlotSet` (`Tables/` / `Rules/`); refactor `EventWheel` and `LifeStageWheel` onto it. Test: `scripts/test.sh --filter 'Wheel|Coarse|LifeStage|DerivedRebuild'`.
2. **Slice 1A-2:** `TravellerWheel`, `LiveTravellers`, `EndedTrips`, `CommuteRoster` dirty-bucket sort. Test: `scripts/test.sh --filter 'Trip|Commute|VisibleAgents|Factorio|Replay'`.
3. **Slice 1A-3:** `Rows.Derived` back-links (`CivicRow`, `FamilyCareRow`, `ShoppingRow`) + `PendingRetire` + `ShoppingActive` + `AnySeller` dirty version. Delete `ShoppingEngine._byHousehold`. Test: `scripts/test.sh --filter 'Shopping|Factorio|Replay|DerivedRebuild'`.
4. **Slice 1A-4:** `CivicProgressWheel`, `CivicRoutineWheel`, `CivicActive`, `UnregisteredCivic`, `Derived` occupancy counters, `HealthBuildings`, `Booked` travel-time cache, `CareHistory` O(1) eviction. Delete `CivicEngine._people` / `_families`. Test: `scripts/test.sh --filter 'Civic|Care|School|Factorio|Replay|DerivedRebuild'`.
5. **Slice 1A-5:** `AtWorkCitizens` active list for `CommuteEngine` & `WorkSchedule` + full `scripts/test.sh` (asserting **zero golden hash movement**).

#### 1A measured A/B evidence (`179ceee1` vs `sim-deepen-lane-1a`)
Measured on Intel Core i5-10400 (12 threads), Ubuntu 26.04.1 LTS, .NET 10.0.12 Release build, `--profile --no-decide-guard --seed 0 --route-workers 8`, load average ~1.3 (non-isolated desktop machine; sequential A/B back-to-back):

| Workload | Baseline (`main`) Mean / P95 / Wall | Lane 1A Mean / P95 / Wall | Delta | State Hash |
|---|---|---|---|---|
| `profile-services.toml` (20k Citizens, `--profile-services`, 2048w + 2048t) | 26.64 ms / 27.76 ms / 73.71 s | **11.18 ms / 9.75 ms / 32.54 s** | **−58.0% mean, −64.9% P95, 2.27× wall** | `CA83627CDD989902` (identical) |
| `profile-services.toml` (40k Citizens, `--profile-services`, 2048w + 512t) | 82.89 ms / 62.48 ms / 94.61 s | **49.87 ms / 33.33 ms / 55.44 s** | **−39.8% mean, −46.6% P95, 1.71× wall** | `6710403740C067C8` (identical) |
| `stress-shopping.toml` (50k Citizens, 2048w + 2048t) | 5.33 ms / 10.84 ms / 19.87 s | **5.02 ms / 10.78 ms / 18.72 s** | **−5.8% mean, 1.06× wall** | `0DB819A9A5B3793E` (identical) |
| `stress-shopping.toml` (200k Citizens, 2048w + 512t) | 40.41 ms / 66.79 ms / 67.05 s | **33.08 ms / 56.65 ms / 53.40 s** | **−18.1% mean, −15.2% P95, 1.26× wall** | `D36D81DF8E859FB2` (identical) |

*Observation:* Initial benchmarks with doubly-linked active rosters showed a rush-hour P95 regression at 200k Citizens from re-sorting `AtWorkCitizens` / `LiveTravellers` / `ShoppingActive` when recycled slots entered out of order. Replacing those 5 active sets with two-level hierarchical bitsets (`DerivedSlotBitset`) eliminated all per-Tick active-roster sorting and produced strictly faster Mean, P95, and wall timings across every tested scale. Remaining P99 spikes on `profile-services` occur on every 32nd-Tick `CivicEngine.Schedule` pass (uncached/unbudgeted A* calls, targeted by Lane 2A).

### Phase 1B — Deliberate re-baseline (`WorkSchedule` & eager retirement) *(Complete on `sim-deepen-lane-1b`)*

#### 1B.1 Split `WorkSchedule` seam (`Movement/` vs `Rules/`)
- Kept shift-window/calendar queries (`Runs`, `OnDuty`, `AwayTime`, `DepartsToday`, plus `O(1)` `CountOnDutyTicks` and `TryNextShiftFlip`) in `Movement/ShiftSchedule.cs` beside `CommuteRoster`.
- Moved wage grading (`Graded`), labour grading (`LabourGraded`), and event-driven attendance accrual into `Rules/WorkAccrual.cs` beside `WageEngine`; deleted `Movement/WorkSchedule.cs`.

#### 1B.2 Event-driven per-Citizen wages + `Business.OnDutyLabourRate`
- **Per-Citizen wages (`O(transitions)`):**
  - Added `Saved` column `CitizenTable.ShiftAccruedAt` (`Ticks`, plus-one encoded; `0` when not accruing) and removed dead per-Citizen `CitizenTable.LabourRemainder`.
  - When a Citizen enters `AtWork` (and is `!TooIllToWork`), `ShiftAccruedAt` stamps the current accrual horizon.
  - Whenever a Citizen leaves `AtWork`, crosses `TooIllToWork`, changes `SkillTier`/`Experience`, hits payday (`WageEngine.Pay`), loses their employer (`DestroyBusiness`), or reloads Rules (`World.Adopt`), `WorkAccrual.FlushCitizenWage` settles exact on-duty ticks via `ShiftSchedule.CountOnDutyTicks` in `O(1)` overflow-safe arithmetic.
- **Per-Business on-duty labour (`O(transitions) + O(woken Rules)`):**
  - Added `Derived` `BusinessTable.OnDutyLabourRate`, `LabourWakeAt`, `LabourWakeNext`, `CitizenTable.LabourCountedRate`, `ShiftEdgeAt`, `ShiftEdgeNext`, and `BinTable.LabourOwner`; added `Saved` `BusinessTable.LabourAccruedAt` and `BusinessTable.LabourRemainder`.
  - Maintained `OnDutyLabourRate` across arrival/departure, `ShiftEdgeWheel` shift-start/shift-end transitions, illness threshold crossings, skill/experience changes, dismissal, retirement, premises changes, and hot reloads.
  - Flushed labour into the Business's labour Bin on due Rules in `RuleEngine.CollectDue` (pre-`Decide` barrier), on `LabourWakeWheel` expiry for sleeping Rules waiting on `Supply`, before `World.SpoilRow` shifts expiry buckets, and on every rate transition — deleting the per-Tick `O(AtWork)` scan and `World.AtWorkCitizens` completely.
- **Eliminated `CommuteEngine`'s `AwayTime` scan:**
  - Removed the per-Tick `AtWorkCitizens` `AwayTime` scan from `CommuteEngine.Generate`; `World.RecordTripFate` records late outbound arrivals (`!AwayTime`) which `CommuteEngine.ReturnLateArrivals` sends home immediately at the end of `Simulation.Move` on the same Tick.
- **Flipped `PendingRetire` → direct eager unlink/free:**
  - Inside `World.RetireCitizen` and `World.RetireHousehold`, directly unlink and free `CivicTable`, `FamilyCareTable`, `KnownClinics`, `ShoppingTable`, and `KnownShops` rows (preserving lost cargo via `World.LostShoppingCargo` → `ShoppingReading.Lost`); deleted `PendingCivicRetire`, `PendingFamilyCareRetire`, `PendingShoppingRetire`, `RetirePrev`/`RetireNext` columns, and `CivicEngine.CleanFamilies`.
- **Save format & golden update:** Bumped `SaveHeader.Current` (`30` → `31`), re-recorded `tests/Borough.Tests/Golden/world-hash.txt`, `session-trace.txt`, and `driving-session-trace.txt` per `tests/Borough.Tests/Golden/README.md`, verified `7,319 / 7,319` assertions (`scripts/test.sh`), `DerivedRebuildAuditTests` (80 derived columns), `FactorioTests`, `ReplayTests`, `RouteWorkerTests`, and `Borough.Godot` (0 warnings/0 errors).
- **Measured Release observation (non-isolated desktop, .NET 10.0.12, Ubuntu 26.04.1 LTS, 12-thread CPU, `--profile --no-decide-guard --seed 0 --route-workers 8`, cumulative Phase A + Lane 1B):**
  - `stress-shopping.toml` (50k Citizens, 2048w + 2048t): **1.75 ms mean / 3.50 ms P95** (invariants passed, hash `C24A024410AF2B66`).
  - `stress-shopping.toml` (200k Citizens, 2048w + 512t): **11.03 ms mean / 20.78 ms P95** (invariants passed, hash `FC8BAA9C0C1583DD`).

---

## Lane 2 — Budgeted, cached, parallel-ready Routing seam

### Problem summary
Seven callers (`CommuteEngine`, `EmploymentEngine`, `ShoppingEngine`, `CivicEngine`, `ServiceEngine`, `RuleEngine`, `TripEngine`) hold private `WalkScratch`es, duplicate bounding-box + route code, run unbounded flat A\* with no `CommuteBudget` cutoff, recompute `UnitBound` per scratch on every `RoadGraph.Version` bump, duplicate parallel batching (`RouteBatch` vs `EmploymentEngine`), and leave `RouteCache` (562 LOC), `TravelTimeMatrix` (244 LOC), and `RoutingPartition` (424 LOC, rebuilt on every road edit) unused. `TripEngine.Enter` returns `TravelTime.Zero` on bulldozed Segments instead of `TripFate.Stranded`, breaking `TrafficIsConserved`.

### Phase 2A — State-Hash-neutral implementation spec
1. **Cache `UnitBound` on `RoadGraph`:**
   - Compute `_footUnit` and `_carUnit` once inside `RoadGraph.RebuildDerived()` and expose `RoadGraph.HeuristicUnit(TravelMode)`.
   - Remove per-`WalkScratch` `_boundGraph`/`_boundVersion`/`UnitBound()` scans (`WalkScratch.Direction.cs:24-69`).
2. **Budget cutoff (`maxCost`) in `WalkRouting` / `WalkScratch`:**
   - Add `TravelTime maxCost = default` (`Impassable` = unbounded) to `WalkRouting.Cost` and `WalkScratch.Search`.
   - Break the A\* loop as soon as `_directed && priority > maxCost.Raw` (or `!_directed && cost + cheapestEntry > maxCost`), returning `TravelTime.Impassable`.
   - Callers checking `WithinBudget(cost)` (`EmploymentEngine`, `ShoppingEngine`, `CivicEngine`, `ServiceEngine`, `RuleEngine.Office`) pass `CommuteBudget` (or `ServiceReach`); `TripEngine.Start` passes `max(CommuteBudget, 32 min)` so its cost-histogram buckets remain identical!
   - Remove the duplicate `Connected(...)` check in `WalkRouting.Across` (`:225-231`).
3. **Make `RoutingPartition` & `TravelTimeMatrix` strictly lazy:**
   - Remove `Partition.Rebuild(...)` from `RoadGraph.RebuildDerived()`.
   - Track `_partitionVersion` on `RoadGraph`; rebuild `Partition` only when a caller reads `RoadGraph.Partition` (`EnsurePartition()`).
4. **Wire mode-aware, `Exact` `RouteCache` into a unified `Routing` module (`Movement/Router.cs`):**
   - Widen `RouteCache` key to `(originNodeId, destNodeId, TravelMode)` and store both `TravelTime Cost` and `Arc` indices (so both cost-only and `recordPath: true` queries hit!).
   - Under `RouteStaleness.Exact` (flush on `graph.Version` change), cache hits are bit-identical to fresh A\*.
   - **Thread-safe deterministic batching (`threads=1 == threads=8`):**
     - `Router` owns ONE shared `WalkScratch[]` worker pool (sized by `Simulation.RouteWorkerCount`, `1..8`) and ONE reusable `RouteBatch` buffer.
     - During `Parallel.For`, workers do **read-only** `RouteCache.TryLookup(...)` (zero writes to `_clock`/`_used`/stats); on miss, worker runs budget-capped A\* into its batch slot.
     - After `Parallel.For`, the serial coordinator inserts misses into `RouteCache` in deterministic batch order and folds `RouteWork` counters (fixing `RouteBatch` currently dropping `RouteWork`!).
   - Migrate `CommuteEngine`, `EmploymentEngine` (deleting its bespoke `_workerWalks`/`_prepared*` arrays!), and `ServiceEngine` (batching school/service queries AND deduplicating siblings at the same Home address!) onto `Router`.
   - Route `ShoppingEngine`, `CivicEngine`, `RuleEngine`, and `TripEngine` single queries through `Router.Cost(...)`.
5. **Fix `CarParkResidency.Grow` (`Parking/CarParkResidency.cs:152-168`):** Geometric doubling (`Math.Max(wanted, _head.Length * 2)`) instead of exact `Array.Resize`.

### Phase 2A — Outcome
State Hash unchanged; golden fixtures untouched. Departures from the spec above:

| Spec item | As built | Why |
|---|---|---|
| `TripEngine.Start` capped at `max(CommuteBudget, 32 min)` | Uncapped | Leg `travel_time` is Saved state. A cap turns `ExceededCommuteBudget` into `NoRouteFound`, which changes the hash. |
| Cache key `(originNodeId, destNodeId, TravelMode)` | Whole query: mode, both Addresses with sides, crossing cost | Address queries seed two endpoints each, so a node-pair key cannot return bit-identical answers. The node-pair `Find` API also gained the mode. |
| `RuleEngine` through `Router.Cost` | Private scratch kept; budget cutoff added | Lane 3A runs Rule `Decide` in parallel with a per-worker scratch. A shared serial `Router` would race there. |
| Callers listed | `SchoolingEngine` also routed through `Router` | It held the same private scratch and budget check. |

- Capped cache entries record "cost above this ceiling". A lower ceiling is refused from the entry; a higher one searches again.
- Batches prefetch into the cache. The engine's serial pass then reads the same answers, so worker count cannot reach simulation state.
- `ServiceEngine` siblings with the same home, mode and level copy the first sibling's candidate list.
- `Simulation.RouteWorkerCount` now sets the one `World.Router` worker count shared by every engine.

### Phase 2B — Deliberate re-baseline (`TripFate.Stranded`) *(Complete on `sim-deepen-lane-2b`)*
- Replaced `TripEngine.Enter`/`Leave`/`BeginLeg` silent dead-Segment skips with `TryEnter`/`TryLeave`/`TryBeginLeg` returning `false` when `!segments.Rows.TryResolve(hops.Segment[hopSlot], out int segment)` and stranding the Traveller via `StrandTraveller`: resolves the Trip as `TripFate.Stranded` (with zero-based `FailingLeg` ordinal), stages it onto `EndedTrips`, releases held parking (`ReleaseParking`), calls `_world.RecordTripFate(who, TripFate.Stranded)`, unregisters from `LiveTravellers`, and frees the `Traveller` row.
- Added version-gated same-Tick `StrandOnBulldozedCurrentHops` at the end of `AdvanceTravellers` (running only when `World.Roads.Version` changed) to disarm and strand any live vehicular Traveller whose current Segment was bulldozed while `ArrivesAt > tick`, keeping `WorldInvariants.TrafficIsConserved` exact on the edit Tick itself as well as every subsequent Tick.
- Added regression tests in `SegmentVolumeTests` (occupied-Segment bulldoze, upcoming-Segment bulldoze, opening-walk-to-bulldozed-drive-head bulldoze, and save/reload equivalence across a bulldoze) and wired `TripFate.Stranded` into `LastTripFateTests.Every_fate_the_engine_produces_reaches_the_citizen`.
- **Golden baselines:** Unchanged (neither `session.borough` nor `driving-session.borough` bulldozes a Segment under live vehicular traffic); no `SaveHeader.Current` bump required.
- *Future adapter note:* VDF-loaded congestion routing, Habit Route variants, and Sight diversion remain cleanly deferred behind `Router`'s seam.

---

## Lane 3 — Bin Rule evaluation vs. settlement & parallel `Decide`

### Problem summary
`RuleEngine` (2,939 LOC) holds ~30 mutable scratch arrays across 5 welded mechanisms, forces `Apply()` to re-run `Check()` from scratch on every firing (2× cost), blocks Phase 2 parallelisation, allows lazy `DistrictMarkets.Ensure()` writes inside read-only Phase 2 (evading `VerifyDecideWritesNothing`), leaks `ShoppingEngine.IsReplenishment` into `Evaluate`/`Apply`, and suffers from market wake storms (`RingMarket`, `WakeServiceMarkets`) and linear `ServiceAllowance` / seller scans.

### Phase 3A — State-Hash-neutral implementation spec *(Complete on `sim-deepen-lane-3a` — zero golden hash movement)*
1. **Pre-`Decide` Barrier (`Simulation.Wake` → `Simulation.Decide`):**
   - Call `_world.Markets.Ensure(_world)` and `_world.ServiceAllowancesIndex.Ensure(_world)` serially at the end of Phase 1 (`Wake`) before `Decide` opens.
   - Add debug/invariant assertion inside `DistrictMarkets.Ensure` throwing if `_stale` is ever true during `TickPhase.Decide` — permanently closing the `VerifyDecideWritesNothing` blind spot!
2. **Per-worker `RuleEvalScratch` & flat `RulePlan` buffer:**
   - Move the ~30 mutable scratch fields out of `RuleEngine` into a reusable `RuleEvalScratch` struct/class (one per worker, sized by `Simulation.DecideWorkerCount` or `RouteWorkerCount`).
   - Phase 2 (`Evaluate`) partitions `_due[0.._dueCount]` across workers deterministically (every worker reads frozen `World` tables + `Router` read-only cache, writes only its own slice of `RulePlan` entries + `RuleVerdict` + `PurposeTag.RuleSettleOrder` key).
   - Store variable-length plan payloads (touched Bins/deltas, trades, retained contracts, service units, utility draws/feeds, export) in flat per-worker arenas referenced by `(offset, count)` on each `RulePlan` — zero per-Rule heap allocation!
3. **Fast uncontested `Settle` (`Apply`) with touched-this-Tick stamps (strictly hash-neutral):**
   - Maintain generation-stamped `int[] _binMovedTick` (sized to `Bins.Rows.SlotCount`) and `int[] _marketMovedTick` (sized to `DistrictPools.Rows.SlotCount`) plus `_allowanceMovedTick` / `_hinterlandMovedTick`, stamped whenever Phase 3 mutates a Bin, market seller, allowance, or export budget.
   - When `Apply` reaches a succeeding `RulePlan`:
     - If **none** of the plan's touched Bins, market rows, allowances, or export Hinterlands were stamped this Tick, commit `Fire(plan, tick)` directly in **1× evaluation** (skipping re-`Check` completely — 100% identical to re-running `Check`!).
     - If any touched resource was stamped earlier in Phase 3, fall back to `Check(instance, rule, plan.Applications)` (and `Descend` on failure) — preserving `adr/0049` and bit-identical State Hash!
4. **Internal term adapters & `O(1)` indexing:**
   - Factor `RuleEngine`'s 5 term families into cohesive internal helpers (`BinTerms`, `MarketTrade`, `ServiceContracting`, `UtilityDelivery`, `ExportTrade`) operating on `RuleEvalScratch`.
   - Add `Derived` `ServiceAllowanceIndex` on `World` keyed by `(Business, ResourceId)` and intrusive list per `ResourceId` (replacing full-table scans in `World.FindAllowance` and `RuleEngine.Office`).
   - Add a `Derived` non-empty seller index + max-tracker on `DistrictMarkets` (eliminating `O(S)` empty-seller skips in `RuleEngine.Seller` and `Measure` rescans in `DistrictMarkets.Moved` when the sole largest seller drops).

### Phase 3B — Deliberate re-baseline (seam cleanup, 3 bug fixes & wake storms)
1. **Decouple `ShoppingEngine.IsReplenishment` off `RuleEngine`'s `EventWheel`:**
   - Stop arming Household replenishment Rules on `EventWheel` when `Shopping.Runs` (or skip creating/arming them in `FitOccupant` / `Adopt` when shopping owns replenishment); remove both `ShoppingEngine.IsReplenishment` calls from `RuleEngine.Evaluate` & `Apply`.
   - Fix `ShoppingEngine.Consider:101` to locate the actual `Scope.Pool` input term rather than hardcoding `Inputs(rule)[0]`.
2. **Fix 3 concrete defects:**
   - `RuleEngine.PoolDraw:2442`: compare `Largest < floor * term.Amount` (matching `Buy:1069` when `floor > 1`) and respect `PerFiring` for `PerDay` terms in `Requirement`.
   - `RuleEngine.BillUtility:1891`: guard `business == Rows.NoSlot` for premises-owned Rules (charge premises/treasury or refuse at load rather than `IndexOutOfRangeException`).
   - `World.WakeDerivedApply:10001`: skip Business-owned Rules (`RuleInstances.Business[instance] != default`) alongside Household-owned Rules.
3. **Bounded market wakes (`adr/0139` revisit):**
   - Track `Derived` `_claimedWakeBudget[poolRow]` on `DistrictMarkets` (incremented as `Drain(market)` wakes buyers, decremented as woken buyers settle or stop) so repeated seller deposits do not wake excess buyers against already-claimed stock.
   - Replace `World.WakeServiceMarkets`'s city-wide `WakeAll` with bounded budget-based wakes scoped to Districts within `ServiceReach` of the producing office.
- Re-measure `plans/0013` purchase A/B (`provisioned.toml` 10k/20k/40k/100k) to verify super-linear `n^1.2` scaling is eliminated; re-record golden baselines.

---

## Lane 4 — Canonical money settlement & treasury flow accounting

### Problem summary
`World.Transfer` is `private` and thin; 15 call sites across 10 modules manually wire `Withdraw` + `Deposit` + `MoneySupply.Issued` + `BusinessAccounts` + `Arrears.Settle*` + 9 scattered destructive `MoneyFlow` drains. Three income paths (`World.PayForExport`, `World.LandSale.PayConstruction`, demolition compensation) omit `Arrears.Settle*`, `WageEngine.Bankrupt` writes `MoneySupply.Issued` directly, `BinTable.DrawCost` risks `long` overflow, and spoilage/consumption leaks `_cost`.

### Phase 4A — State-Hash-neutral implementation spec

**Status:** implemented on branch `sim-deepen-lane-4a` with no golden file changes.
Differences from the spec below:

- `WriteOff(binSlot, channel, tick)` takes no amount. It retires the Bin's whole level and returns it.
- `TransferWithLevy` pays a wage and its withheld income tax in one Withdraw, as `WageEngine` did.
- `LeaveOutside(amount, channel, tick)` writes down the supply for a Bin Rule import. The Rule's own delta loop withdraws the buyer's money.
- Extra channels: `Import`, `ConstructionCharge`, `OwnerDraw`, `Rent`, `PolicyTransfer`, `Estate`, `BusinessFounding`, `Issuance`, `RazeWriteOff`.
- `RuleEngine` records its treasury deltas through `MoneySettlement.Record` and keeps its own Withdraw/Deposit loop, so Lane 3A's restructuring is untouched.
- `BinTable.Capacity` became `CapacityAt(slot)` plus `ClearCapacities()`. The analyzers reject a wrapper struct holding a column (BOR0701, BOR0901).
- A source scan in `MoneySettlementTests` fails if any other file in `Borough.Core` writes `MoneySupply.Issued`.
1. **Introduce `MoneySettlement` module (`src/Borough.Core/Entities/MoneySettlement.cs`):**
   - Keep `MoneyLedger` (`[ColdPath]`) as the read-only whole-world conservation snapshot.
   - Define `enum MoneyChannel : byte` covering all treasury/outside/internal channels (`IncomeTax`, `ProfitTax`, `PolicyToTreasury`, `RuleToTreasury`, `RentToTreasury`, `UtilityTariff`, `PolicyFromTreasury`, `RuleFromTreasury`, `Subsidy`, `PlacementSpend`, `UpkeepSpend`, `DemolitionCompensation`, `OpeningGrant`, `UtilityImport`, `ExportProceeds`, `LandSale`, `Wage`, `Trade`, `Tuition`, `Endowment`, `BankruptcyWriteOff`, `Arrival`, `Departure`).
   - Expose 4 canonical transactional entry points:
     - `Transfer(fromBin, toBin, amount, channel, tick, settleRecipient)` — atomic `Withdraw` + `Deposit` + treasury flow recording + optional `Arrears` settlement.
     - `PayOutside(fromBin, amount, channel, tick)` — `Withdraw` + `MoneySupply.Issued -= amount` + flow recording.
     - `ReceiveOutside(toBin, amount, channel, tick, settleRecipient)` — `Deposit` + `MoneySupply.Issued += amount` + flow recording + optional `Arrears` settlement.
     - `WriteOff(bin, amount, channel, tick)` — bankruptcy/departure write-down (sole writer of `MoneySupply.Issued` alongside `PayOutside`/`ReceiveOutside`, moving `WageEngine.Bankrupt:321` behind the seam!).
2. **Non-destructive per-channel flow accounting:**
   - Store fixed-size `long[(int)MoneyChannel.Count]` `_cumulative` + per-Tick `_tickSum` + `MoneyFlow[]` rolling window inside `MoneySettlement` (closed once per Tick in `CloseTick()`).
   - Provide a cursor struct (`TreasuryFlowCursor`) so `Census.Observe` and `Simulation.ReadTreasuryFlows(ref cursor)` each read exact interval deltas independently without destroying the other reader's data (keep `Simulation.DrainTreasuryFlows()` as a backwards-compatible wrapper over an internal cursor).
   - Delete the 9 scattered `MoneyFlow` fields across `Simulation`, `RuleEngine`, `PolicyEngine`, `WageEngine`, `BusinessTaxEngine`, `SubsidyEngine`, `ZoneRuleEngine`, and `RentAccounts`.
3. **Safe `BinTable` arithmetic & encapsulation:**
   - Fix `BinTable.DrawCost` (`BinTable.cs:325`) to use `IntegerMath.MulDivFloor(_cost[slot], quantity, level)`.
   - Make `BinTable.Capacity` read-only externally (`ReadOnlyColumn<long>` or `internal` setter via `SetCapacity`).
   - Route all 15 money call sites through `MoneySettlement` with `settleRecipient` matching current behaviour (0 golden hash diff in 4A).

### Phase 4B — Deliberate re-baseline (correctness fixes)
1. **Unconditional L16 rent-arrears settlement:** Remove the opt-out flag on `MoneySettlement.Transfer` / `ReceiveOutside` so **every** Household/Business credit (including `World.PayForExport`, `World.LandSale.PayConstruction` seller credits, and `World.PayDisplaced` demolition compensation) automatically invokes `RentAccounts.Settle*`.
2. **Bin cost-basis drawdown:** Call `Bins.DrawCost(bin, discarded)` inside `World.SpoilRow` (`World.cs:9393`) and when Bin Rules consume Business stock (zeroing residual `_cost` whenever a Bin empties to 0).
3. Add targeted regression tests for all 4 fixes and re-record golden baselines.

---

## Lane 5 — Narrow `World`, Land Market, Road Edit, and staggered Day sweeps

### Problem summary
`World` spans 12,303 LOC across 6 partial files, mixing table storage with 8 full simulation mechanisms. `World.LandSale` runs `O(Lots)` scans + `O(H log H)` Household sorts + `O(H)` `Array.Copy` shifts on every departing Landowner. `World.RebuildDerived` uses `O(L²)` `InsertOrdered` in ascending-slot loops. `Simulation.Step` puts `BusinessTaxEngine` inside Phase 1 (`Wake`), packs 19 serial passes + 13 midnight sweeps into Phase 6, duplicates road-edit rebuilds in `ApplyConnect`, and mutates saved state *after* Phase 7 (`Commit`) via `TimeCutOffBuildings`.

### Phase 5A — State-Hash-neutral implementation spec *(Complete on `sim-deepen-lane-5a` — zero golden hash movement)*

Detailed slice-by-slice breakdown, caller inventories, resolved decisions, and multi-session progress tracking live in [sim-deepen-lane-5a.md](sim-deepen-lane-5a.md).

**Outcome & departures:**
- All 6 slices landed on `sim-deepen-lane-5a` with zero golden baseline changes (`tests/Borough.Tests/Golden/*.json` untouched; `GoldenFixtures.cs` updated only to route fixture setup through `World.SetLotLandowner` and `Lots.ParcelBounds`).
- Rent pricing (`TenancyRent`, `HouseholdFloorOf`, `HouseholdFloorOnLot`, `HouseholdRent`, `ResidentRent`, `BusinessRent`) moved to `src/Borough.Core/Rules/RentPricing.cs` beside `RentEngine` and `RentAccounts`.
- `World.Land.cs` kept as a narrowed partial (~90 LOC) after deleting the 4 pure pass-throughs (`LotGround`, `LotPermissions`, `BlockGroundRectangle`, `Overlaps`).
- `RoadEditor.ApplyConnect` preserves `sealAttached: false` so lattice `Connect` hashes remain identical.

1. **`Derived` `Landowner → Lots` intrusive list:**
   - Add `HouseholdTable.OwnedLotHead`/`OwnedLotTail` (`Rows.Derived<int>`) and `LotTable.OwnerNext` (`Rows.Derived<int>`).
   - Maintain on `Lots.Landowner` assignment (land sale, creation, lot free, household departure); rebuild via `Append` in `World.RebuildDerived()`.
   - Replace `World.LandSale.SellOnDeparture`'s full `O(Lots)` scan with walking `OwnedLots(seller)`.
2. **Fix `World.RebuildDerived()` `O(L²)` rebuilds (`World.cs:5064-5264`):**
   - Replace `InsertOrdered(owner, slot)` with `Append(owner, slot)` in all 8 ascending-slot rebuild loops (identical resulting order, `O(N)` instead of `O(N²)`).
3. **Unify Road Edit module (`Space/RoadEditor.cs`):**
   - Extract one `RoadEditor` module owning both lattice (`ApplyConnect`) and freeform (`LayStreet`, `RemoveStreet`) edits plus the single canonical post-edit choreography (`Frontage.Split`/`Sever`/`AttachTo`/`Rebuild`, `MoveAddresses`, `SplitRouteHops`, `StreetSealing`, `CarParksOnSegments.Rebuild`, `LotSubdivider.Resubdivide`).
   - Delete duplicated rebuild logic from `Simulation.ApplyConnect` and `World.Streets.cs`.
4. **Extract cohesive domain modules out of `World`:**
   - Move `World.LandSale.cs` → `Rules/LandMarket.cs`, `World.Utilities.cs` → `Space/UtilityNetwork.cs`, Hydrology (`RunoffIntoWater`/`DrainWaterBodies`/`FitWaterBins`) → `Space/Hydrology.cs`, and Unit layout (`World.Units.cs`) → `Space/UnitLayout.cs` (replacing the 7-pattern `if/else if` chain with a `BlockPattern` descriptor table).
   - Delete shallow 1–3 line pass-throughs in `World.Land.cs` where callers can address `LandPermissions` directly.
   - Keep `World` narrow: table registry (`_tables`), `HashState`, `RebuildDerived`, and entity lifecycle (`Create*`/`Destroy*`/`Retire*`).

### Phase 5B — Deliberate re-baseline (`O(1)` Land Market & clean Phase cadence)
1. **`O(1)` log2-wealth Land Market buyer selection (`adr/0178`):**
   - Replace `LandMarket`'s `_landCapital[]` + `Array.Sort` + `Array.Copy` with a `Derived` **LogWealthBuckets** structure (64 buckets indexed by `BitOperations.Log2((ulong)available)` for `available > 0`, doubly-linked intrusive list per bucket on `HouseholdTable`, updated in `O(1)` whenever a Household balance moves via Lane 4's `MoneySettlement` or `Members.Length` changes!).
   - To draw a uniform random buyer able to pay `cost`: sum counts of all buckets strictly above `bucket(cost)` plus eligible count in `bucket(cost)` (or rejection-sample with fallback scan only in the single boundary bucket). Gives **exact uniform probability** per `adr/0178` in `O(1)` amortized time instead of `O(H log H)`!
2. **Enforce strict Phase contracts in `Simulation.Step`:**
   - Move `World.TimeCutOffBuildings(tick)` inside Phase 6 (`Growth`) ahead of Phase 7 (`Commit`) and `Invariants.RunStaggered` — assert zero saved-state mutations occur after `Commit`.
   - Extract explicit Business Day-book close at the head of Day transition (before Phase 1 `Wake`) so `BusinessTaxEngine` moves out of `Wake` into a clean fiscal step.
3. **Stagger causally independent midnight sweeps:**
   - Preserve exact causal order inside the Day-boundary fiscal chain (`Payroll → LifeStages → Schooling → Policies → Subsidies → Rent → Upkeep`, all at Day offset `0`).
   - Assign fixed non-overlapping intra-Day Tick offsets (constants in `Simulation` / `DaySchedule`) to causally independent daily sweeps:
     - `RegrowWoodland` (MapLayers)
     - `SellCityLots` (`LandMarket`)
     - `EmploymentEngine.Progress`
     - `TimeCutOffBuildings`
     - `RunoffIntoWater` + `DrainWaterBodies` (`Hydrology`)
     - `RepriceDistrictPools` (`DistrictMarkets`)
     - `ServiceEngine.Attend` (runs in Phase 4 — offset off midnight or ahead of morning bell)
   - Re-record golden baselines and verify midnight peak Tick time drops across 100k+ Citizen profiles.

---

## Lane 6 — Spatial indices, `Evidence` alignment, and `Ruleset` factoring

*(100% State-Hash-neutral — zero golden baseline movement across the entire lane.)*

### 6.1 Spatial indices & field updates
1. **Collapse 4 shallow `Cell→slot` residencies into `CellSlotMap<TTag>` (`Space/CellSlotMap.cs`):**
   - Replace `CellResidency`, `DistrictResidency`, `FloodResidency`, and `WaterResidency` with one generic `CellSlotMap<TTag>` holding `int[CellGrid.WorldCellCount]` (slot+1 encoded) + `_count`.
   - Enforce uniform `CellGrid.Contains` bounds checks, duplicate-guard `_count` increments, `O(1)` `Remove(east, north)` (eliminating `DistrictWatershed.Evict`'s full rebuild!), and `Rebuild`.
2. **Add `Segment → Lots` index on `Frontage` & make `LotResidency` explicitly maintained:**
   - Add `Derived` intrusive `Frontage.SegmentLots` (`_segHead`/`_segTail` per Segment + `LotTable.FrontageNext`), turning `Frontage.Split`, `Frontage.Sever`, and `Frontage.AttachTo` from `O(Lots)` into `O(lots_on_segment)`.
   - Maintain `LotResidency` explicitly on Lot create, free, and parcel update (like `BuildingResidency`), removing the mutating `Rebuild` inside `LotResidency.Near` so spatial queries are safe for parallel readers.
   - Route `LocalLayout.Evaluate` (also removing `Revalidate`'s double full-world scan), `LotSubdivider` (`Preview`, `PreviewCapacity`, `PatternOn`, `RecarveBlock`, `GatherFreeSides`), `Simulation` (`VacantLotOn`, `BuildingOn`, `GateOn`, `OccupiedBuildingIn` + passing `Refuse*` resolved outputs directly into `Apply*` so `ApplyInput` validates each command once instead of twice!), `HousingConstruction.Select` (`History`), and `Evidence.OfLots` through `LotResidency`.
3. **`DistrictWatershed` & `MapLayers` pollution dirty tracking:**
   - Reuse scratch arrays on `DistrictWatershed` and replace `Basins.Neighbours`'s `yield return` (`IEnumerable<int>`) with a `Span<int>` / struct enumerator (zero per-Cell allocations); replace `ComponentOf`'s `O(empty_trade_cells × Lots)` scan with `LotResidency`.
   - Replace `MapLayers._pollutionDirty` single bounding box with a dirty-Chunk bitmask (`ulong[]`, 1 bit per Chunk) so `DecayPollution` + `DiffusePollution` only convolve Chunks actually within kernel radius of emitting Chunks instead of the whole city's bounding box.

### 6.2 `Evidence` correctness & single-source predicates
1. **Fix `Evidence.OfBuilding` (`Evidence/Evidence.cs:416-573`):**
   - Add `Handle<Business> Business` alongside `Handle<Household> Tenant` on `BinEvidence` (also fixing duplicate `<param>` XML doc tags in `BuildingEvidence.cs:9-17`).
   - Walk `Businesses.BinHead` when assembling `BuildingEvidence.Bins` (matching `Waste` and `Rules`) and collapse the 4 redundant `BuildingBusinesses` walks into 1.
   - Guard `Evidence.cs:523-533` with `if (evidence.Tenant.IsNone && evidence.Business.IsNone)` so Business tenant rule starvation is reported as tenant pressure rather than Building condemnation `Pressure`.
2. **Eliminate duplicated simulation formulas:**
   - Extract shared internal predicates (`HousingConstruction.CanFinanceLot`, `RuleEngine.RuleTiming`) read by both the engines and `Evidence.NoConstructionCapital` / `Evidence.ReadRule`.

### 6.3 `Ruleset.cs` deepening (5,682 LOC)
1. **Convert `Ruleset` to a `sealed record`:** Replace manual 50-property copying in `WithLayers` with `this with { Layers = layers }` (deleting the entire class of dropped-property bugs).
2. **Split monolithic file:** Move the ~40 domain definition structs/enums out of `Ruleset.cs` into cohesive files alongside the newer sub-rulesets (`TerrainRuleset.cs`, `WaterRuleset.cs`, etc.).
3. **Cohesive `ResourceDefinition[]` & single-truth counts:**
   - Collapse the 9 parallel per-Resource arrays (`_resources`, `ResourceNeeds`, `ResourceReaches`, `ResourceStorage`, `ResourceLinks`, `ResourceLosses`, `ResourceImports`, `ResourceShelfLives`, `ResourceKeys`) into one `ResourceDefinition[]` indexed by `ResourceId`.
   - Derive `BusinessKindCount` and `LifeStageCount` directly from `BusinessKinds.Length` / `LifeStages.Length` (eliminating split-truth `init` counts).
4. **Precompute `O(1)` hot lookups & pure config:**
   - Precompute `TariffByResource[]`, `DeclaresSchoolLevels`, `CentralityVaries`, and `IsServiceTrade[]` once at `Ruleset` construction (eliminating hot-path linear scans in `RuleEngine.BillUtility`, `ServiceEngine.Collect`, `PlacementEngine.TryHouse`, `PlacementEngine.Found`).
   - Move `CentralityTaste`'s `Randomness.Draw` out of static `Ruleset` into `PlacementEngine`.
   - Fix `RulesetShape.Compare` so `LifeStageKeys` / `PolicyKeys` are included and `ResourceFamily` changes are not masked by `ResourceCount`.

---

## Execution & validation checklist

1. **Per-slice test gate:** Run focused `scripts/test.sh --filter '...'` during iteration and full `scripts/test.sh` before each commit.
2. **Phase A invariant:** Zero changes to any golden file in `tests/Borough.Tests/Golden/` across Lanes `1A`, `2A`, `3A`, `4A`, `5A`, and `6`.
3. **Phase B golden re-record:** Follow `tests/Borough.Tests/Golden/README.md` deliberately per Phase B PR; verify `scripts/test.sh --all` and headless 100k+ Citizen profiling (`scripts/profile-simulation.py`) at each milestone.
4. **Board integration:** When ready to execute, add the active lane(s) to [`plans/0000-board.md`](0000-board.md) with worktree ownership per [`PROCESS.md`](../PROCESS.md).
