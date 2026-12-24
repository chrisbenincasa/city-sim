# Lane 5A Execution Plan — Narrow `World`, Land Market, Road Edit & `O(N)` Rebuilds

Parent plan: [simulation-architecture-deepening.md](simulation-architecture-deepening.md) · Board: [0000-board.md](0000-board.md) · Vocabulary: [CONTEXT.md](../CONTEXT.md) · Workflow: [PROCESS.md](../PROCESS.md)

- **Branch / worktree:** `sim-deepen-lane-5a` (`.claude/worktrees/sim-deepen-lane-5a`) branched from `main` at `fca9b314` (post-PRs #275–#279: Lanes 1A, 2A, 3A, 4A, and 6 merged).
- **Hard invariant:** **100% State-Hash-neutral across every slice.** Zero edits under `tests/Borough.Tests/Golden/`, zero save-format version bumps, and bit-identical results across `ReplayTests`, `FactorioTests`, `DerivedRebuildAuditTests`, and `RouteWorkerTests`.
- **Module exposure convention:** Match `World.Router` ([World.Routing.cs](../src/Borough.Core/Entities/World.Routing.cs)), `World.Settlement`, and `World.Markets` — expose each extracted domain module as a property on `World` while narrowing `World` to table registry, `HashState`, `RebuildDerived`, and entity lifecycle (`Create*` / `Destroy*` / `Retire*`).
- **Analyzer constraints:** Integer / Q16.16 arithmetic only (`BOR0201`–`BOR0207`), no `Dictionary`/`HashSet` enumeration (`BOR0301`), no `System.Random` (`BOR0302`), no reference types in hot simulation tables (`BOR0701`), all table columns declared via `Rows` (`BOR0901`).

---

## Multi-Session Progress Tracker

Update this table at the end of each slice commit so the next session can resume without re-auditing `World`.

| Slice | Scope | Status | Commit | Targeted Gate |
|---|---|---|---|---|
| **5A-1** | `O(N)` `RebuildDerived` & residency rebuilds | `done` | `55b1203c` | `scripts/test.sh --filter 'DerivedRebuild\|Factorio\|Replay'` |
| **5A-2** | `Derived` `Landowner → Lots` intrusive list + canonical `SetLotLandowner` / `FreeLot` | `done` | `c435ae2b` | `scripts/test.sh --filter 'LandSale\|Rent\|LocalLayout\|DerivedRebuild\|Factorio\|Replay'` |
| **5A-3** | Extract `Rules/LandMarket.cs` (delete `World.LandSale.cs`) | `done` | `39a89921` | `scripts/test.sh --filter 'LandSale\|HousingConstruction\|LocalLayout\|ZoneRule\|Evidence\|Replay'` |
| **5A-4** | Extract `Space/Hydrology.cs` & `Space/UtilityNetwork.cs` (delete `World.Utilities.cs`) | `done` | `287f5e87` | `scripts/test.sh --filter 'Water\|Catchment\|Utility\|Power\|DerivedRebuild\|Factorio\|Replay'` |
| **5A-5** | Extract `Space/UnitLayout.cs` + `BlockPattern` descriptor table (delete `World.Units.cs`) | `done` | `8aa0b7aa` | `scripts/test.sh --filter 'Unit\|Commercial\|Rent\|Parking\|Placement\|Housing\|DerivedRebuild\|Factorio\|Replay'` |
| **5A-6** | Unify `Space/RoadEditor.cs` (delete `World.Streets.cs`) & prune `World.Land.cs` pass-throughs | `done` | *(this commit)* | `scripts/test.sh --filter 'Street\|Connect\|Freeform\|Road\|LandPermission\|LocalLayout\|Refusal\|Replay'`, then full `dotnet build && scripts/test.sh` |

**Per-session resume checklist:**
1. Work inside `.claude/worktrees/sim-deepen-lane-5a` on branch `sim-deepen-lane-5a` (never disturb other worktrees).
2. Check `git status -sb` and `git log --oneline -n 10` against the table above.
3. Implement the next `pending` slice, run its targeted gate, then run `scripts/test.sh` before committing.
4. Confirm `git diff tests/Borough.Tests/Golden/` is empty.
5. Update the progress table above in the slice commit (or final commit) and record any deliberate departure from this spec.

---

## Open Decisions to Resolve Before Relevant Slices

Record answers inline here once decided so later sessions follow them consistently:

1. **Rent pricing home (needed before Slice 5A-5):** `TenancyRent`, `HouseholdFloorOf`, `HouseholdFloorOnLot`, `HouseholdRent`, `ResidentRent`, and `BusinessRent` currently live at lines 14–184 of `src/Borough.Core/Entities/World.Units.cs` and are called from 7 files (`RentEngine`, `HousingNeed`, `PlacementEngine`, `HousingSearchEvidence`, `Evidence`, etc.).
   - *Options:* Move to a dedicated `src/Borough.Core/Rules/RentPricing.cs` beside `RentEngine`/`RentAccounts` *(recommended)*, move onto `World.UnitLayout`, or leave on `World`.
   - *Decision:* Move to `src/Borough.Core/Rules/RentPricing.cs` beside `RentEngine`/`RentAccounts`.
2. **Remaining `World.Land.cs` orchestration (needed before Slice 5A-6):** After removing the 4 pure pass-throughs (`LotGround`, `LotPermissions`, `BlockGroundRectangle`, `Overlaps`), ~90 LOC of real multi-subsystem orchestration remains (`Paint*` + `FinishPaint`/`RefreshPermissionSummaries`, `ConstructionPermission`, `TryZoneGround`).
   - *Options:* Keep the narrowed `World.Land.cs` partial *(recommended — avoids churning ~40 test call sites of `world.Paint*`)*, or extract to `src/Borough.Core/Space/Zoning.cs` (`World.Zoning`) and delete `World.Land.cs`.
   - *Decision:* Keep the narrowed `World.Land.cs` partial.
3. **PR granularity:**
   - *Options:* One PR (`sim-deepen-lane-5a`) with 6 slice commits (matching Lanes 1A–4A & 6), or split into separate PRs.
   - *Decision:* Single PR on `sim-deepen-lane-5a` with 6 slice commits.

---

## Slice 5A-1 — `O(N)` `RebuildDerived` & Residency Rebuilds

### Changes
1. **`World.RebuildDerived()` ([World.cs](../src/Borough.Core/Entities/World.cs)):** Replace `InsertOrdered` with `Append` in all 8 ascending-slot rebuild loops (lines ~5291–5492 at `fca9b314`):
   - `occupants.InsertOrdered(buildingSlot, slot)`
   - `members.InsertOrdered(householdSlot, slot)`
   - `workers.InsertOrdered(workplaceSlot, slot)`
   - `businesses.InsertOrdered(premisesSlot, slot)`
   - `contracts.InsertOrdered(buyerSlot, slot)`
   - `buildingBins.InsertOrdered(buildingSlot, slot)`
   - `treasuryBins.InsertOrdered(TreasuryTable.Slot, slot)`
   - `buildingRules.InsertOrdered(buildingSlot, slot)`
2. **Other ascending-slot `Rebuild` loops outside `World.cs`:**
   - [BuildingResidency.cs](../src/Borough.Core/Space/BuildingResidency.cs): `Rebuild` (`:165`) `list.InsertOrdered(cell, slot)` → `list.Append(cell, slot)` (keep live `Add` at `:185` as `InsertOrdered`).
   - [CarParkResidency.cs](../src/Borough.Core/Parking/CarParkResidency.cs): `Rebuild` (`:82`) `list.InsertOrdered(segment, slot)` → `list.Append(segment, slot)` (keep live `Add` at `:123` as `InsertOrdered`).
   - [HinterlandPopulationTable.cs](../src/Borough.Core/Entities/HinterlandPopulationTable.cs): `RebuildIndexes` (`:286`) `groups.InsertOrdered(...)` → `groups.Append(...)` (keep live insert at `:240` as `InsertOrdered`).
   - *(Already `Append`: `Frontage.Rebuild` and `World.RebuildUnits`.)*

### Invariants & Gate
- Every loop iterates `slot = 0 .. SlotCount - 1` after clearing heads/tails/nexts, so `Append` constructs the exact same ascending-slot list in `O(1)` per row.
- Run: `scripts/test.sh --filter 'DerivedRebuild|Factorio|Replay'`

---

## Slice 5A-2 — `Derived` `Landowner → Lots` Intrusive List & Canonical Lot Helpers

### Changes
1. **New `Rows.Derived` columns:**
   - [HouseholdTable.cs](../src/Borough.Core/Entities/HouseholdTable.cs): add `OwnedLotHead = _rows.Derived<int>("owned_lot_head")` and `OwnedLotTail = _rows.Derived<int>("owned_lot_tail")`.
   - [LotTable.cs](../src/Borough.Core/Entities/LotTable.cs): add `OwnerNext = _rows.Derived<int>("owner_next")`.
   - [World.cs](../src/Borough.Core/Entities/World.cs): expose `internal IndexList OwnedLots => new(Households.OwnedLotHead, Households.OwnedLotTail, Lots.OwnerNext);`.
2. **Canonical `World.SetLotLandowner(int lotSlot, Handle<Household> owner)`:**
   - If `Lots.LandownerOn(lotSlot)` resolves to `oldOwner`, call `OwnedLots.Remove(oldOwner, lotSlot)`.
   - Write `Lots.Landowner[lotSlot] = owner`.
   - If `Households.Rows.TryResolve(owner, out int newOwner)`, call `OwnedLots.InsertOrdered(newOwner, lotSlot)`.
   - Route all 3 production `Lots.Landowner[...]` writes through it:
     - `src/Borough.Core/Entities/World.LandSale.cs` (`FinanceConstruction`, `SellLot`)
     - `src/Borough.Core/Space/LocalLayoutCommit.cs` (assembled Lot creation)
   - Migrate direct test writes (`world.Lots.Landowner[...] = ...` across `RentCollectionTests`, `RentChainTests`, `RentSettlementTests`, `LandSaleTests`, etc.) to `world.SetLotLandowner(...)` so test fixtures keep derived lists consistent.
3. **Canonical `World.FreeLot(int lotSlot)`:**
   - Unlink frontage (`Frontage.Remove` when `Lots.FrontageOn(lotSlot) != Rows.NoSlot`), remove from `LotsInCells`, unlink from `OwnedLots` when `Lots.LandownerOn(lotSlot) != Rows.NoSlot`, and call `Lots.Rows.Free(Lots.Rows.At(lotSlot))`.
   - Route all 5 `Lots.Rows.Free` call sites through `FreeLot`:
     - `src/Borough.Core/Entities/World.cs` (`:9972`)
     - `src/Borough.Core/Simulation.cs` (`:1063`)
     - `src/Borough.Core/Entities/LotSubdivider.cs` (`:648`, `:661`)
     - `src/Borough.Core/Space/LocalLayoutCommit.cs` (`:48`)
4. **`World.RetireHousehold(Handle<Household> household)` ([World.cs](../src/Borough.Core/Entities/World.cs)):**
   - Drain `OwnedLots.PopFront(slot)` in a loop to clear derived links on any unsold Lots still pointing at the departing/dissolving Household.
   - **Critical hash guard:** Do **not** clear saved `Lots.Landowner[lot]` here — `LotTable.Landowner` is `Reference.Severable` and `LandownerOn` already resolves dead handles to `Rows.NoSlot`. Writing the saved column would move the State Hash.
5. **`World.RebuildDerived()`:**
   - Clear `Households.OwnedLotHead`, `Households.OwnedLotTail`, and `Lots.OwnerNext` in the top clear block.
   - Walk `Lots` (`0 .. Lots.Rows.SlotCount - 1`); for each live Lot where `Households.Rows.TryResolve(Lots.Landowner[slot], out int ownerSlot)`, call `ownedLots.Append(ownerSlot, slot)`.
6. **`SellOnDeparture(int seller, Ticks tick)` (`src/Borough.Core/Entities/World.LandSale.cs`):**
   - Replace the full `0 .. Lots.Rows.SlotCount` scan with walking `OwnedLots` of `seller`.
   - **Mutation-during-walk guard:** `SellLot` transfers sold Lots off `seller`'s list onto `buyer`'s list (mutating `Lots.OwnerNext[lot]`) while unsold Lots remain on `seller`'s list. Capture `int next = Lots.OwnerNext[lot] - 1;` **before** calling `SellLot(lot, seller, tick)`. Because `OwnedLots` is kept in ascending slot order, traversal order and RNG draws remain bit-identical.
7. **Audit & regression tests:**
   - Ensure `DerivedRebuildAuditTests` exercises a world where a Household owns ≥2 Lots so `owned_lot_head`, `owned_lot_tail`, and `owner_next` pass the non-zero coverage assertion.
   - Add a targeted test covering `SellOnDeparture` with mixed sold + unsold Lots and Household retirement, asserting `OwnedLots` matches `RebuildDerived()`.

### Gate
- Run: `scripts/test.sh --filter 'LandSale|Rent|LocalLayout|DerivedRebuild|Factorio|Replay'`

---

## Slice 5A-3 — Extract `Rules/LandMarket.cs`

### Changes
1. **Create `src/Borough.Core/Rules/LandMarket.cs`** holding the full implementation currently in `src/Borough.Core/Entities/World.LandSale.cs` (273 LOC):
   - Holds `World _world` + the 6 sweep/capital scratch fields (`_landCapital`, `_landCapitalCount`, `_landSaleSweep`, `_landCapitalReady`, `_maximumCapitalHousehold`, `_maximumCapitalReady`).
   - Exposes `LandPrice`, `LotPrice`, `ConstructionCharge`, `CanFinanceConstruction`, `FinanceConstruction`, `ConstructionBuyer`, `BeginSweep`, `EndSweep`, `MaximumCapitalHousehold`, `SellOnDeparture`, `SellCityLots`, `SellLot`, `PayConstruction`, `AssemblyOwner`.
   - Expose `public LandMarket LandMarket { get; }` on `World`.
2. **Delete `src/Borough.Core/Entities/World.LandSale.cs`.**
3. **Update all callers directly to `world.LandMarket.*`** (zero callers exist in `Borough.Godot` or `Borough.Headless`):
   - `src/Borough.Core/Rules/ZoneRuleEngine.cs` (`:229, 231, 896, 899`)
   - `src/Borough.Core/Rules/HousingConstruction.cs` (`:74, 176, 178, 199, 206`)
   - `src/Borough.Core/Space/LocalLayoutCommit.cs` (`:23, 32, 34`)
   - `src/Borough.Core/Simulation.cs` (`:1862`)
   - `src/Borough.Core/Evidence/Evidence.cs` (`:742`)
   - `src/Borough.Core/Entities/World.cs` (`:2513` `DemolitionPrice`, `:4320` `Depart`)
   - `tests/Borough.Tests/Entities/LandSaleTests.cs`

### Gate
- Run: `scripts/test.sh --filter 'LandSale|HousingConstruction|LocalLayout|ZoneRule|Evidence|Replay'`

---

## Slice 5A-4 — Extract `Space/Hydrology.cs` & `Space/UtilityNetwork.cs`

### Changes
1. **Create `src/Borough.Core/Space/Hydrology.cs`:**
   - Move `RunoffIntoWater`, `DrainWaterBodies`, `FitWaterBins`, `WaterCapacity`, `WaterCapacityOf`, and `_waterOutflow` out of [World.cs](../src/Borough.Core/Entities/World.cs) (`:6929–7130`) into `Hydrology` (holding `World _world`).
   - Expose `public Hydrology Hydrology { get; }` on `World`.
   - Update callers: `Simulation.cs` (`:1929–1930`), `World.cs` (`:1725` `FitWaterBins`, and `RebuildCapacities` calling `WaterCapacityOf`).
2. **Create `src/Borough.Core/Space/UtilityNetwork.cs`:**
   - Move the full contents of `src/Borough.Core/Entities/World.Utilities.cs` (1,296 LOC) — all 28 scratch arrays, `_flowOfPool`, `_utilityAdjacency`, and all 23 methods (`UtilityFlowOfPool`, `UtilityFlowOf`, `DeliveredIn`, `ReadUtilityReserve`, `RebuildUtilityFlows`, `FitUtilityFlows`, `IsDeliveredUtilityPool`, `RetireUndeliveredNetworks`, `RetireUtilityFlow`, `SettleUtilityNetworks`, max-flow/reserve/import helpers) — into `UtilityNetwork`.
   - Keep `UtilityFlows` and `UtilityBills` tables on `World` (table registry).
   - Expose `public UtilityNetwork UtilityNetwork { get; }` on `World`.
   - Delete `src/Borough.Core/Entities/World.Utilities.cs`.
   - Update callers:
     - `src/Borough.Core/Simulation.cs` (`:432`)
     - `src/Borough.Core/Rules/UtilityDelivery.cs` (`:16, 37`)
     - `src/Borough.Core/Evidence/Evidence.cs` (`:198, 221`)
     - `src/Borough.Core/Entities/World.cs` (`:1711, 5477, 7185, 7301`)
     - `tests/Borough.Tests/Tables/DerivedRebuildAuditTests.cs` (`:628–630`), `tests/Borough.Tests/Utilities/*`, `tests/Borough.Tests/Evidence/UtilityEvidenceTests.cs`
     - Check `Borough.Godot` and `Borough.Headless` for any `DeliveredIn` / `ReadUtilityReserve` / `UtilityFlowOf` calls and migrate to `world.UtilityNetwork.*`.

### Gate
- Run: `scripts/test.sh --filter 'Water|Catchment|Utility|Power|DerivedRebuild|Factorio|Replay'`

---

## Slice 5A-5 — Extract `Space/UnitLayout.cs` & `BlockPattern` Descriptor Table

### Changes
1. **Collapse the 5 duplicated commercial-form dispatch chains into one `BlockPattern` / `CommercialForm` descriptor table in `src/Borough.Core/Space/UnitLayout.cs`:**
   - Duplicated chains today:
     1. `World.Units.cs:371` (`RaiseUnits`)
     2. `World.Units.cs:265` (`IsShopOnly`)
     3. `World.Units.cs:724` (`ReshapeUnits`)
     4. `World.cs:8041` (`TryDeclaredOccupancy`)
     5. `World.cs:8836` (`TryDeclaredCarParkSpaces`)
   - Introduce a single `CommercialForm` enum (resolving `HighStreetBlock`'s south-face `DepartmentStore` vs non-south `ShopHouse` in one `ResolveForm(int buildingSlot)` method) and a static descriptor table `CommercialFormSpec` recording per form:
     - `bool ShopOnly` (excludes dwellings / equal-unit reshaping)
     - `bool FixedUnits` (skip `ReshapeUnits` on Ruleset reload)
     - `bool OwnsParking` (form computes stalls instead of kind's `Parked` rate)
     - Pure value dispatch for unit count, stall count, and unit raising (keeping zero reference types inside simulation tables to satisfy `BOR0701`).
2. **Move Unit layout & tenancy management into `Space/UnitLayout.cs` (`public UnitLayout UnitLayout { get; }` on `World`):**
   - `RaiseUnits`, `ShapeEqualUnits`, `LetUnit`, `VacateUnit`, `FreeUnits`, `ReshapeUnits`, `RebuildUnits`, `FillUnits`, `OpenInVacantUnit`, `HasVacantUnit`, `VacantUnit`, `UnitFloorOf`, `ParcelGround`, and form predicates (`IsTradeCentre`, `IsShopHouse`, `IsDepartmentStore`, `IsSupermarket`, `IsPadSite`, `IsSalesYard`, `IsPrecinct`, `IsMarketHall`, `IsShopOnly`).
   - Simplify `World.cs:8041` (`TryDeclaredOccupancy`) and `World.cs:8836` (parking stalls) to delegate commercial forms to `UnitLayout`.
3. **Rent pricing cluster (`World.Units.cs:14–184`):** Apply open decision #1 (`TenancyRent`, `HouseholdFloorOf`, `HouseholdFloorOnLot`, `HouseholdRent`, `ResidentRent`, `BusinessRent`).
4. **Delete `src/Borough.Core/Entities/World.Units.cs`.**

### Gate
- Run: `scripts/test.sh --filter 'Unit|Commercial|Rent|Parking|Placement|Housing|DerivedRebuild|Factorio|Replay'`

---

## Slice 5A-6 — Unify `Space/RoadEditor.cs` & Prune `World.Land.cs` Pass-Throughs

### Changes
1. **Create `src/Borough.Core/Space/RoadEditor.cs` (`public RoadEditor RoadEditor { get; }` on `World`):**
   - Consolidate both road-edit paths and their post-edit choreography into one module:
     - **Lattice edit:** `ApplyConnect(Command command, ConnectPayload payload)` moved from [Simulation.cs](../src/Borough.Core/Simulation.cs) (`:1251–1300`).
     - **Freeform edits:** `LayStreet(int aEast, int aNorth, int bEast, int bNorth, int sagitta)` and `RemoveStreet(int segment)` moved from `src/Borough.Core/Entities/World.Streets.cs`.
     - **Geometric queries:** `StreetAt(Tiles east, Tiles north)` and `LotsUnder(StreetArc line)` (plus private `OnReservedGround`).
     - **Canonical post-edit choreography:** single internal `FinishEdit(ReadOnlySpan<int> severed, ReadOnlySpan<int> attached, bool sealAttached)` running `Frontage.Sever`, `StreetSealing.Seal` (freeform only — **hash guard:** lattice `ApplyConnect` currently does not seal tiles, so keep `sealAttached: false` for `ApplyConnect` in 5A to preserve exact golden hashes), `Frontage.AttachTo`, `CarParksOnSegments.Rebuild`, and `LotSubdivider.Resubdivide`; plus `ApplySplits` (`Frontage.Split`, `MoveAddresses`, `SplitRouteHops`).
   - Delete `src/Borough.Core/Entities/World.Streets.cs`.
   - Update callers:
     - `src/Borough.Core/Simulation.cs` (`ApplyConnect`, `LayStreet`, `RemoveStreet`, `StreetAt`, `LotsUnder`).
     - `src/Borough.Godot/Main.Undo.cs` (`:772`), `src/Borough.Godot/Main.Verbs.cs` (`:610, 675`), `src/Borough.Godot/Main.StreetTool.cs` (`:888`) — 4 `StreetAt` call sites.
     - `tests/Borough.Tests/` (`FreeformLayTests`, `StreetRemovalTests`, `FreeformStreetsAcceptanceTests`, `RefusalTests`, `BridgeCommuteProbe`).
2. **Prune `src/Borough.Core/Entities/World.Land.cs`:**
   - **Delete the 4 pure pass-throughs:**
     - `LotGround(int lot)` → callers use `Lots.Rows.IsLive(lot) ? Lots.ParcelBounds(lot) : default` (or `Lots.ParcelBounds(lot)` where already verified live).
     - `LotPermissions(int lot)` → callers use `LandPermissions.ParcelSummary(Lots.Parcel(lot))`.
     - `BlockGroundRectangle(int column, int row)` → callers use `Roads.Streets.Block(column, row)` (or a small `ToRectangle()` helper on `BlockGround`).
     - `Overlaps(LandRectangle, ...)` → callers use `OrientedRectangle.FromBounds(a).Overlaps(...)`.
   - **Preserve multi-subsystem orchestration:** Apply open decision #2 for `Paint*` + `FinishPaint`/`RefreshPermissionSummaries`, `ConstructionPermission`, and `TryZoneGround` (do **not** bypass `FinishPaint`, which updates `Lots.Zone`, `Changes?.Lot`, and `LotsAdmitting.Invalidate()`).

### Final Lane 5A Acceptance Gate
1. `dotnet build` (verifies `Borough.Core`, `Borough.Formats`, `Borough.Headless`, `Borough.Appearance`, `Borough.Godot`, `Borough.Tests`, and all Roslyn analyzers).
2. `scripts/test.sh` (full default simulation lane, zero failures).
3. `git diff tests/Borough.Tests/Golden/` is **empty** (zero State Hash movement).
4. Update [simulation-architecture-deepening.md](simulation-architecture-deepening.md) (mark Lane 5A complete with any departures) and [0000-board.md](0000-board.md) (mark Phase A complete across all 6 lanes, ready for Phase B re-baselines per [Golden/README.md](../tests/Borough.Tests/Golden/README.md)).
