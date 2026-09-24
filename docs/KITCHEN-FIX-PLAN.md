# Kitchen corrections plan — KFIX-1

**Base:** `kitchen` @ `19fdc57`
**Source:** `KITCHEN-IMPLEMENTATION-REVIEW.md` (findings F1–F13)
**Scope:** one session, one commit, on the existing `kitchen` branch.

**Constraints:**
- No new permissions: the catalog stays at **153** and every role count stays as it is.
- One small migration, for the index in §4.

**Out of scope, recorded as known gaps only:**
- F10: in-memory paging for grouped reports.
- F11: no reversal for a confirmed meal distribution.

---

## 0. Pre-flight

1. `git status` must be clean on `kitchen`. Then run `dotnet build Ams.Modular.slnx -warnaserror` and confirm it is green.
2. Run this against dev. It lists plans that already have **more than one live generated request**, which would block the §4 index:
   ```sql
   SELECT "SourcePlanId", count(*) FROM kit."MaterialRequests"
   WHERE "SourcePlanId" IS NOT NULL AND "Status" IN (1,2,3)
   GROUP BY 1 HAVING count(*) > 1;
   ```
   If any rows come back, **stop and report them**. Don't auto-cancel anything.

---

## 1. F1 — meal-distribution allocation shares one snapshot (High)

**File:** `Kitchen.Application/Features/Distributions/ConfirmMealDistribution.cs`

1. After loading `batchRows`, build a working dictionary: `Dictionary<Guid, decimal> remaining = batchRows.ToDictionary(b => b.Id, b => Math.Floor(b.RemainingQty))`. The `Floor` is the F5 defence.
2. For each line, build the candidates from `batchRows` **using `remaining[b.Id]`**, not `b.RemainingQty`. Skip any batch whose remaining is 0 or less.
3. After a line allocates successfully, subtract every allocated quantity from `remaining[batchId]` **before the next line is allocated**.
4. Leave `MealBatchAllocator` unchanged: it stays pure.
5. Replace `(int)allocatedLine.Qty` with `decimal.ToInt32(allocatedLine.Qty)`, plus a `Debug.Assert` that the quantity is whole. With the floored input it always is.
6. **F13:** fix the XML comment and the inline comment. The `FOR UPDATE` lock is held until the command transaction commits (`DomainEventDispatchDecorator`); it is **not** released at the end of the locking query. The conditional decrement stays as a backstop.

**Proof** (live, with batches **created through Produce**, not seeded by SQL — this closes the K8 proof gap):
- Produce two orders of the same meal so there are two batches (for example 50 and 40 servings). Waste enough of the first by hand, through the new §2 endpoint, to leave **6** in it.
- In Beneficiaries mode, add **three lines of 5** servings of that meal for three different beneficiaries, then confirm → **204**.
- Quote from psql:
  - the allocation rows: 3 lines → 4 allocations (5 from A; 1 from A plus 4 from B; 5 from B);
  - `RemainingQty` afterwards: A = 0, B = 31;
  - the three `Distributed` ledger rows.
- **Negative:** three lines that together need more than the total on hand → `409 InsufficientStock`, and nothing changes.

## 2. F2 — expose meal batches (High)

**Contracts** (`Kitchen.Contracts/Meals/MealBatchContracts.cs`):
```csharp
public sealed record MealBatchSummary(
    Guid Id, Guid KitchenId, Guid MealId, Guid ProductionOrderId, DateTime ProducedAtUtc, DateTime UseByUtc,
    decimal ProducedQty, decimal RemainingQty, decimal? UnitCost, bool IsPartiallyValued, bool IsExpired);
public sealed record GetMealBatchesQuery(Guid? KitchenId, Guid? MealId, bool OnlyAvailable) : IQuery<IReadOnlyList<MealBatchSummary>>;
public sealed record GetMealBatchQuery(Guid Id) : IQuery<MealBatchSummary>;
```

**Handlers:** `Features/Meals/GetMealBatches.cs` and `GetMealBatch.cs`.
- Use `ApplyKitchenScope(kitchenContext)`. The single-batch read goes through `EnsureKitchenInScopeAsync`; a batch outside the caller's scope → 404.
- `IsExpired = UseByUtc <= now`.
- `OnlyAvailable = true` (the default) means `RemainingQty > 0 AND UseByUtc > now`.
- Order by `UseByUtc`, then `ProducedAtUtc`: the same order FEFO uses.

**Endpoints:** `MealBatchEndpoints.cs` → `GET /api/meal-batches?kitchenId&mealId&onlyAvailable=true` and `GET /api/meal-batches/{id}`, both `RequirePermission(KitchenPermissions.Stock.View)`.
- No new permission.
- Tag `Kitchen.MealBatches`.

**Production order detail:** add the nullable property `Guid? MealBatchId` to `ProductionOrderDetail` (additive), filled for Produced orders by looking up `MealBatches.ProductionOrderId`.

**Proof:**
- As a Cook: list the batches → the ones just produced appear, with the right use-by and unit cost.
- A Cook staffed only on kitchen A reads a kitchen B batch by id → 404.
- `GET /api/production-orders/{id}` returns `mealBatchId`.
- **AMS0002:** the build stays green, and the new handlers need no pragma because they use `ApplyKitchenScope`.

## 3. F3 + F8 — report date boundaries (High / Low)

**Files:** `Features/Reports/StockReports.cs` (consumption), `RequestReports.cs`, `ReturnReports.cs`, `WasteReports.cs` (material and meal).

- **F3:** replace every `fromDate.ToDateTime(TimeOnly.MinValue)` with `OrganizationCalendar.LocalDayStartUtc(fromDate)`, and every `toDate.AddDays(1).ToDateTime(TimeOnly.MinValue)` with `OrganizationCalendar.LocalDayStartUtc(toDate.AddDays(1))`. This is the INV-FIX-4/B7 pattern already used in Inventory's `MovementReports.cs`.
- **F8:** filter the material write-off and material return reports by the **confirmation instant**, not by when the draft was created. Join to `KitchenStockTransactions` (`WrittenOff` or `Returned`, with `SourceDocumentId` = the document id) and filter on its `TransactionDate`. No migration. The meal-waste filter stays on `CreatedAtUtc`, because meal waste is confirmed the moment it is created.
- Add a CLAUDE.md rule: *every Kitchen date-range filter on a UTC column goes through `OrganizationCalendar.LocalDayStartUtc`*.

**Proof:**
- Set one consumption ledger row's `TransactionDate` to `D-1 22:30 UTC` (00:30 or 01:30 Cairo time on day D), inside a rolled-back script or on a KPROOF row.
- Query `fromDate=D&toDate=D` → the row **is** included.
- Query `fromDate=D-1&toDate=D-1` → the row is **not** included.
- Quote both responses.

## 4. F4 — shortage request idempotency (Medium)

- **Handler** `GenerateShortageRequest.cs`: before computing anything, if the plan already has a live generated request (`SourcePlanId = plan.Id` and status Draft, Submitted or PartiallyIssued) → `409 Plan.ShortageRequestExists`.
- **Shortfall:** also subtract quantities **in transit to this kitchen**, meaning the lines of Pending `KitchenDeliveries` for this kitchen, per product. Put this in one private method with a comment.
- **Migration `KitFix1ShortageRequestIndex`:** a partial unique index `IX_MaterialRequests_SourcePlanId_Live ON kit."MaterialRequests"("SourcePlanId") WHERE "SourcePlanId" IS NOT NULL AND "Status" IN (1,2,3)`. Catch the unique violation and map it to the same 409, for the concurrent-click race.
- **resx:** add `Plan.ShortageRequestExists` in both languages.

**Proof:**
- Generate → 200.
- Generate again → 409 `ShortageRequestExists`.
- Cancel the request (possible from Draft once §5 is in) → generate → 200.
- Two concurrent generate calls → one 200, one 409, and exactly one live request in psql.

## 5. F6 + F12 — discard drafts (Medium / Low)

- **F6:** `CancelMaterialRequest` accepts a **Draft or a Submitted** request. PartiallyIssued keeps going through `Close`. Same permission (`Kitchen.MaterialRequests.Cancel`). Update the XML doc and CLAUDE.md.
- **F12:** add `PUT /api/material-write-offs/{id}/cancel`, Draft only, which sets the status to `Cancelled`.
  - Permission: `Kitchen.MaterialWriteOffs.Create`. Discarding a draft counts as editing it, so the catalog stays at 153.
  - Check that `DocumentStatus.Cancelled` is valid for the write-off (the table's CHECK and the enum). If a constraint blocks it, stop and report.

**Proof:**
- Cancel a Draft request → 204.
- Cancel a PartiallyIssued request → 409.
- Cancel a Draft write-off → 204.
- Cancel a Confirmed write-off → 409.
- Stock and ledger are unchanged in every case.

## 6. F5 + F7 — input rules (Medium)

- **F5:** the `CreateMealWaste` validator requires `Quantity == Math.Floor(Quantity)`. The message is "Meal quantities are whole servings.", with a new resx code `MealWaste.QuantityMustBeWhole`.
- **F5 data check:** `SELECT "Id","RemainingQty" FROM kit."MealBatches" WHERE "RemainingQty" <> floor("RemainingQty");`. Report any rows; don't modify them. §1's `Floor` makes them harmless.
- **F7:** reject inactive meals with `409 Meal.Inactive` (reuse the K3 code if one exists) in:
  - `AddProductionPlanLine`;
  - `AddMealDistributionLine`;
  - `GenerateProductionOrders`, per line;
  - `CreateProductionOrder`, if it doesn't already.

**Proof:** waste of 2.5 → 400. Adding an inactive meal to a plan line → 409. Adding it to a distribution line → 409.

## 7. F9 — dashboard quantities (Low)

Add a property to `KitchenDashboard` (additive, at the end of the record): `IReadOnlyList<ExpiredMaterialQty> ExpiredRawMaterials`, where `ExpiredMaterialQty(Guid ProductId, decimal Quantity)` is summed per product over the expired rows already counted. Keep `ExpiredRawMaterialLots` as it is.

**Proof:** the dashboard response shows the list, and its totals match a psql `SUM`.

---

## 8. Docs, verification, commit

- **CLAUDE.md, `### KFIX-1 corrections`:** one line per finding F1–F9 and F12–F13, the new date-filter rule, the new endpoint, and the updated state guards. Add **F10 and F11** to the known-gaps list.
- **PROGRESS.md:** a proof table for this session, with request, response and psql quoted. Anything only reasoned about is labelled as such.
- **Final checks:**
  - `dotnet build -warnaserror` and `dotnet format --verify-no-changes`, both clean;
  - the permission catalog is still **153**;
  - the role claim counts are unchanged;
  - `\dt kit.*` is still 25 tables;
  - the new index is present.
- **Fresh database:** apply every migration to `ams_modular_fresh`, boot, run one confirmation of the §1 proof, then drop the database.
- **Commit:** `kitchen KFIX-1: meal allocation, meal batches API, report dates, shortage idempotency`. **Don't push.**
