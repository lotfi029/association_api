# Inventory V3: implementation plan (Claude Code)

**Repo:** `D:\Freelance\Association\repos\accosiation_api` (`Ams.Modular`, .NET 10, PostgreSQL 17)
**Branch:** `inv-v3`, with one commit per phase. Don't push or merge.
**Scope:** backend only. The Angular screens get their own plan, built from `INVENTORY-V3-PROTOTYPE.html`.

**Source of truth, in this order:**
1. This file.
2. `docs/INVENTORY-V3-ERD.md`: the tables, columns and constraints.
3. `docs/INVENTORY-V3-WORKFLOWS.md`: the behaviour, error codes and worked numbers.
4. `docs/INVENTORY-V3-PLAN.md`: the background and the comparison with today's module.
5. The existing `Hr` and `Inventory` code, which is the template for architecture.

Where 1–4 disagree with the repository's architecture rules in `CLAUDE.md`, **the architecture wins**. Where they disagree with each other, **the lower number wins**.

**Owner instructions for this plan (2026-11-13):**
- **Ignore the kitchen work.** The owner builds the kitchen integration in a separate plan **after this one finishes**. Here the solution only has to keep compiling (see §2).
- **Remove all old Inventory data.** Nothing is migrated (see §3).
- **Lending items are separate items.** They live in the same `Items` table, with the same data shape, and an `IsLendable` flag marks them. A lending item has its own full page with all of its history and everything already built for lending (see §2b).

---

## 1. Decisions

| # | Decision | Status |
|---|---|---|
| D1 | Stock is **pooled** per (item, warehouse). There is no issuing from a specific donor's goods. | Default. The owner may still ask the client about restricted in-kind donations. |
| D2 | **Moving-average** valuation per (item, warehouse) | Final |
| D3 | A transfer is two-step only when the target warehouse has `RequireReceiving`. Any shortfall is recorded on the same document. | Final |
| D4 | A template is never stocked and never appears on a document | Final |
| D5 | Stock never goes negative. The app checks first, and a `CHECK` is the backstop. | Final |
| D6 | Brand is an **attribute**, not a table | Final |
| D7 | The schema change is a **forward migration**. Old migrations are never squashed or deleted, because `InitialSup` and `InitialBen` depend on them. | Final |
| D8 | Tables and code are renamed to Items and ItemGroups. **Permission strings stay as they are.** | Final |
| D9 | Lending and retirement are kept, and rewired off batches | Final |
| D10 | Purchase orders are kept as **manual only**. The kitchen-sourced columns become `ExternalRef*` (not populated in this plan). | Final |
| D11 | The old data is **deleted on every database** this runs on (§3) | Owner-confirmed |
| D12 | **No expiry date and no batch tracking anywhere** | Owner-confirmed |
| D13 | A donation PR line requires `Rate > 0` (estimated market value), so donations at 0 don't dilute the average | Default. Change it to `>= 0` if the owner disagrees. |
| D14 | **Kitchen deferred** using the pattern in §2 | Owner instruction |
| D15 | **A lending item is an `Items` row with `IsLendable = true`.** It has the same columns, the same group, unit and variant rules, and no separate table. It is stocked **as individual units** (`LendableUnits`), never as an anonymous quantity. | Owner instruction |
| D16 | `IsLendable` can be changed only while the item has **no ledger rows and no units**. After that, the flag is locked (`Item.LendableLocked`). On a template, the flag is copied to every variant, and a variant can't differ from its template. | Default |
| D17 | Stock for a lending item moves **only** through: PR (with serials), OB (with serials), lending hand-over and return, retirement, "found", and ST **with the units picked**. SI and SA reject lending items, which go through a lending or a retirement instead. | Default |
| D18 | **Invariant:** `StockBalances.ActualQty` for (lending item, warehouse) **equals** the count of its units in that warehouse with status Available, UnderMaintenance or PendingRetirement. A reconciliation query proves it after every lending proof. | Default |
| D19 | **Every lending feature that exists today is kept** (§2b table). Only the batch links change. Routes, permissions, PDFs and the Families contract (`ILendingDirectory`) keep their shape. | Owner instruction |

---

## 2. Kitchen: what "ignore" means in code

The Kitchen module compiles against `Inventory.Contracts`. The solution must stay green without building any kitchen behaviour.

| Kitchen touchpoint today | In this plan |
|---|---|
| Contracts Kitchen calls: `IProductDirectory`, `IKitchenStoreStockReader`, `IKitchenCostingReaders`, `IKitchenExtraSettingsReader`, `IWarehouseDirectory` | **Signatures unchanged.** Implement them over the new tables where it's a direct read: products become `Items`, store stock becomes `StockBalances`, and costing uses `ValuationRate`. If a method can't be answered without kitchen logic, it returns an empty result. Never throw. Every such method gets a `// INV3-KITCHEN-DEFERRED` comment. |
| Inbox handlers: `KitchenPurchaseRequestedHandler`, `MaterialsReturnedFromKitchenHandler`, `KitchenSeasonHandlers`, `FamilyMergedLendingHandler` | **Remove the three kitchen handlers from DI.** Keep the files only if a later plan needs them; otherwise delete them. **Keep** `FamilyMergedLendingHandler`, because it belongs to Families. |
| Endpoints `/api/inventory/kitchen-requests`, `/kitchen-stores`, `/kitchen-issues`, `/kitchen-return-receipts` | **Removed.** Record each route in PROGRESS.md under "deferred to kitchen plan". |
| `StockDocuments.IssueTo = Kitchen (2)`, `KitchenId`, `KitchenRequestId` | The **columns and enum value exist** (ERD). The validator **rejects** `IssueTo = Kitchen` with `Issue.KitchenNotAvailable` (400). |
| `Warehouses.WarehouseType = KitchenStore`, `KitchenId` | The columns stay. Creating a kitchen-store warehouse is allowed, but the kitchen id is **not** validated against Kitchen. |
| `PurchaseOrders.Source = Kitchen`, `SeasonId`, `KitchenStoreSeason` | Only `Source = Manual` can be created. `SeasonId` stays null. `KitchenStoreSeason.cs` is deleted. |
| Settings `KitchenStoreManagedFrom`, `Kitchen.Extra*` | They stay seeded and readable, because Kitchen reads them. They have no Inventory behaviour. |
| Kitchen data holding old product ids (recipes, plans, requests) | **Not touched.** P0 lists every such column. After the reset those ids dangle, and the kitchen plan fixes them. |

**Stop and ask** if Kitchen **writes** to `inv` or calls an Inventory **command**. A changed signature would then break Kitchen at runtime, not only at compile time.

---

## 2b. Lending items (العهد)

### How a lending item fits V3

| Topic | Rule |
|---|---|
| **Catalogue** | It is the same `Items` row as any other item. `IsLendable = true` and `DefaultLoanDays` (1..3650) are set. The items list has a filter «أصناف العهدة» / «أصناف عادية», and a lending item shows the «عهدة» badge everywhere. |
| **Variants** | Allowed. For example, a wheelchair template with Size {Adult, Child} gives two lending variants. The flag comes from the template (D16). |
| **Unit** | The stock unit **must not allow fractions**, because one piece is one unit (`Item.LendableNeedsWholeUnit`). Item conversions (e.g. carton = 4) are allowed on PRs. They expand into that many serials. |
| **Coming in** | **PR**: the line needs `SerialNumbers.Count == StockQty`, or "auto-number" generates `UnitNumber` values. On submit, one `LendableUnit` is created per piece (Available, in the PR warehouse, `SourceDocumentItemId` = the line, `UnitValue` = the line's stock rate), plus a `Received` event. **OB** works the same way for devices already in the warehouse at go-live. It replaces today's `/lendable-units/register` for opening stock, and `register` stays as a thin call that creates an OB. |
| **Already with a family at go-live** | `/lendings/opening` is kept as it is. It creates the unit as OnLoan, plus an `OpeningLoan` event. It writes **no ledger row**, because the unit was never in a warehouse. |
| **Going out and coming back** | Lending hand-over writes ledger −1 per unit (VoucherType 6). A return writes +1 per unit for ToStock, ToMaintenance and ToRetirement (VoucherType 7). Lost writes nothing, because the unit has already left. |
| **Retirement** | When a retirement is **approved** for a unit that is in a warehouse, the ledger gets −1 (VoucherType 8). A unit that was lost while on loan writes no row. |
| **Found** | `/lendable-units/{id}/found` writes +1 to the chosen warehouse (**new VoucherType 9 Found**). |
| **Between warehouses** | **ST** with picked units. The line carries `UnitIds` and `Qty = UnitIds.Count`. On submit (or on receive, in two-step mode), each unit's `WarehouseId` changes and a `Moved` event is written. |
| **Rejected** | SI (`Issue.ItemIsLendable`): use a lending. SA (`Adjustment.ItemIsLendable`): use retirement, "found" or OB. PR return (`Return.ItemIsLendable`): use retirement with DisposalMethod `ReturnToDonor`. |
| **Cancelling a PR or OB that created units** | Allowed only if **every** unit it created is still Available and has never been lent (`TimesLent = 0`). The units become **Voided** (the existing R4 rule) and the ledger is reversed. Otherwise `Receipt.UnitsInUse`. |
| **Value** | The units' `UnitValue` comes from the line rate. The item's moving average covers all of its units, which is what the reports use. |

### Everything that exists today, and where it goes

Read from `LendingEndpoints.cs`, `LendingContracts.cs` and `ILendingDirectory.cs`. **All of it is kept.**

| Feature (today's route) | V3 change |
|---|---|
| Units: list, facets, detail, history (`/lendable-units`, `/facets`, `/{id}`, `/{id}/history`) | `ProductId` → `ItemId` in filters and results. The unit detail shows `SourceDocumentNumber` (the PR or OB) instead of the batch. |
| Register units (`POST /lendable-units/register`) | It now creates and submits an OB with serials (above). The response shape is unchanged. |
| Maintenance in and out, condition change, found (`/{id}/maintenance`, `/{id}/condition`, `/{id}/found`) | Same. Found writes ledger +1. |
| Set item lendable (`SetProductLendableCommand`) | Becomes `PUT /api/inventory/items/{id}/lendable` with D16's lock. `RegisterExisting` is removed, because OB covers it. |
| Lendings: list, detail, create, update, add and remove units, cancel, hand over, change period, attachments, pledge PDF, timeline, period default, opening loans (`/lendings/...`) | Same. Hand-over posts through `StockPoster`. |
| Returns: record, detail, receipt PDF, attachments (`/lendings/{id}/returns`, `/lending-returns/...`) | Same. Each outcome posts as in the table above. |
| Retirement: list, detail, create, approve, reject, cancel, attachments (`/retirement-requests/...`) | `ProductId` + `BatchId` + qty becomes **unit only** for lending items. A non-lending item + qty retirement is still allowed (an approval trail for damage), with `ItemId` + qty. Approval posts −qty. |
| Dashboard (`/lendings/dashboard`): available, on loan, open-ended, overdue, due soon, under maintenance, pending retirements, and the three lists | Same |
| Reports: utilisation, by donor (`/lendings/reports/...`), units by supplier (`/lendings/suppliers/{id}/units`) | Same. "By donor" reads the unit's `SupplierId`, which is copied from the PR's supplier. |
| Product history (`/lendings/products/{productId}/history`) | **Replaced** by the new lending item page (below). The old route stays as an alias for one release and returns the same body as `GET …/overview`. |
| `ILendingDirectory` (Families: summary, items, events, pledges, open counts, member counts, need-line links, current holder, by supplier) | **Signatures unchanged.** Only the internals change. |
| Settings `Lending.DefaultPeriodDays`, `DueSoonDays`, `OpenFollowUpDays`, `PledgeRequired` | Kept |
| Permissions `Inventory.Lending.View/Manage`, `Inventory.Retirement.Request/Approve` | Kept |

### The lending item page (new)

**Route:** `GET /api/inventory/items/{id}/lending/overview`, gated by `Lending.View`, plus the paged sub-routes listed under "Sections". It returns 404 for a non-lending item. Warehouse scope applies to unit and warehouse figures; an item with all-warehouse rights sees everything.

| Section | Content |
|---|---|
| **Header** | Code, name, group, variant values, default loan days, total value (moving average × units in stock) |
| **KPIs** | total units (excluding Voided), Available, OnLoan, overdue, due soon, open-ended, UnderMaintenance, PendingRetirement, Retired, Lost; times lent (sum); average loan length in days |
| **Units** (`…/lending/units`, paged) | each unit with its number, serial, status, condition, warehouse **or** current holder (family, member, lending number, due date), times lent, value, source document. It reuses the `/lendable-units` query with `itemId`. |
| **Lendings** (`…/lending/lendings`, paged) | every lending (open and closed) that holds a unit of this item: number, family, dates, period, status, overdue flag |
| **Timeline** (`…/lending/events`, paged) | every `LendableUnitEvents` row for every unit of the item, newest first, with the document link: received, handed over, period changed, returned, maintenance in and out, condition changed, retirement requested, rejected or retired, moved, found, voided, opening loan |
| **Retirements** | requests for this item, with their status and decision |
| **Donors** | units per supplier or donor (from the PR), and current status counts |
| **Stock movements** | the stock ledger for this item (it reuses `/reports/stock-ledger?itemId=`) |

---

## 3. Removing the old data

All of this runs in **P1**, before any new code. It needs a `pg_dump -Fc` of the dev database first (`docs/inv3-baseline/`, git-ignored). The restore command goes in PROGRESS.md.

| What | How |
|---|---|
| Every row in every `inv` table | Forward migration `INV3_P1_Reset`. `TRUNCATE` all `inv` tables `RESTART IDENTITY CASCADE`, then reset the document-number sequences. |
| `inv.Settings` | Truncated, then re-seeded by `InventorySettingsSeeder` on startup. Prove it seeds again. |
| Undelivered Inventory events in `shared.outbox_messages` and `shared.inbox_messages` | Delete the rows whose `Type` or `HandlerName` belongs to `Inventory.*`. Use one SQL step in the same migration and **list the type names in PROGRESS.md first**. |
| `shared.audit_logs` rows with `Module = 'Inventory'` | Deleted (owner: remove old data). |
| Attachment files on disk (proof, signature, pledge, photo) | A one-off command `dotnet run --project tools/... inv3-purge-files`, or a documented PowerShell line, that deletes the Inventory attachment folder. Use the path read from configuration. Never hard-code it. |
| Role claims and per-employee overrides for permissions that become obsolete (§6) | Deleted in P6, after the obsolete list is final. |
| References in **Suppliers** and **Beneficiaries** to old inventory ids (e.g. `sup.SupplierProducts.ProductId`) | Each module clears its own rows in **its own** migration (`INV3ClearCatalogue`, etc.). A module never touches another schema. **Stop and ask** before deleting anything other than a pure link table. |
| References in **Kitchen** | Not touched (§2). They are listed only. |

**Proof:**
- `SELECT count(*)` for every `inv` table returns 0. Settings are re-seeded.
- No outbox or inbox rows with an Inventory type remain.
- No `audit_logs` rows with `Module = 'Inventory'` remain.
- The attachment folder is empty.

---

## 4. Phases

Each phase ends **green**:
- `dotnet build`;
- the tests;
- `dotnet format --verify-no-changes`;
- the AMS0001 and AMS0002 analyzers.

Its proofs are **run, not asserted**, and quoted in `PROGRESS.md`: the command and its output, using psql, an `.http` file in `docs/inv3/`, or test output. Every new error code gets a resx entry in Arabic and English.

### P0: Research and baseline (no code)

1. **Consumers.** Grep every module, the API host and the Angular repo (`accosiation_web`, if present) for:
   - `Inventory.Contracts` types;
   - `/api/inventory/` routes;
   - `ProductId`, `ProductBatch`, `BatchId`, `ContributionKind`, `StockEntry`, `StockCount` and `UnitValue`.

   Write file:line plus one line on what it does into PROGRESS.md, grouped by Kitchen, Suppliers, Beneficiaries, Finance, Sponsorship and Web.
2. **Cross-schema id columns** that point into `inv`, per module, with their row counts.
3. **Permissions.** Read `InventoryPermissions.cs` and produce the old → new mapping table described in §6, with every string.
4. **Tests.** Find the test projects and how they run. Pure classes (§5) get unit tests there.
5. **Stop and ask** if:
   - any module writes to `inv`;
   - Finance or Sponsorship read batches or contribution kinds;
   - the web app already ships Inventory screens that users rely on.

**Commit:** `INV3-P0: research and baseline` (PROGRESS.md only).

### P1: Remove old data

Everything in §3. **No code changes** except the migration, the seeding check and the purge tool.

**Commit:** `INV3-P1: remove old inventory data`

### P2: Masters

Implement the **ERD §3 and §4** tables:
- `ItemGroups` (rename of `ProductCategories`);
- `UnitsOfMeasure` (kept);
- `UomConversions`, `ItemAttributes`, `ItemAttributeValues`;
- `Items` (replaces `Products`), `ItemTemplateAttributes`, `ItemVariantAttributes`, `ItemUoms`;
- `ItemReorderLevels` (replaces `ProductStockLevels`);
- `Warehouses` and `WarehouseKeepers` (kept).

Old `Products`, `ProductCategories` and `ProductStockLevels` are dropped in the same migration. They are empty after P1.

**Pure classes, with unit tests:**
- `UomResolver(item, uomId, conversions) → (factor, source) | Uom.NoConversion`, following the lookup order item → global → reverse.
- `VariantGenerator(template, chosenValues, existing) → combos`, which builds `{Code, Name, VariantKey}`, marks existing combinations and flags missing attributes.

**Endpoints** (all with `RequirePermission`, following `LookupEndpoints.cs`):

```
/api/inventory/item-groups            GET POST PUT /{id} PUT /{id}/active
/api/inventory/uoms                   GET POST PUT /{id} PUT /{id}/active
/api/inventory/uom-conversions        GET POST PUT /{id} DELETE /{id}
/api/inventory/item-attributes        GET POST PUT /{id} POST /{id}/values PUT /{id}/values/{valueId}
/api/inventory/items                  GET (search, groupId, kind=plain|template|variant, templateId) POST PUT /{id} PUT /{id}/active
/api/inventory/items/{id}/uoms        GET (resolvable units + factor + source) POST DELETE /{uomId}
/api/inventory/items/{templateId}/variants/preview   POST {valueIds per attribute}
/api/inventory/items/{templateId}/variants           POST {combos}
/api/inventory/items/{id}/reorder-levels             GET PUT
/api/inventory/uom-conversions/test   GET ?itemId&uomId&qty   (the prototype's "try it")
/api/inventory/warehouses …           unchanged
```

**Rules:**
- `Item.StockUomId` is locked once a ledger row exists (`Item.UomLocked`). The ledger arrives in P3, so the guard is written now and proven in P3.
- Variant and template rules follow ERD §3.
- **Lending flag (D15, D16):**
  - `PUT /api/inventory/items/{id}/lendable {isLendable, defaultLoanDays}`.
  - It is locked once ledger rows or units exist (`Item.LendableLocked`).
  - A lending item's stock unit must not allow fractions (`Item.LendableNeedsWholeUnit`).
  - On a template, the flag and the default loan days are copied to every variant. A variant can't set them itself (`Variant.LendableFromTemplate`).
  - `GET /items` gets a `lendable=true|false` filter.

**Kitchen:** the contract implementations that read products (`IProductDirectory`, …) switch to `Items` here.

**Proof:**
1. Template rice with Brand {DOH, DUH} × Pack {1K, 5K} gives 4 variants with codes `RICE-DOH-5K`, ….
2. Generating them again gives 409 `Variant.DuplicateCombination`.
3. Leaving out the Pack value gives `Variant.MissingAttribute`.
4. A duplicate conversion pair in either direction gives `UomConversion.Duplicate`.
5. The conversion test endpoint returns, for 5 kg rice with item UoM kg = 0.2:
   - 25 kg → 5 bag (item);
   - sugar g → kg (reverse);
   - rice g → `Uom.NoConversion`.
6. `\d inv."Items"` shows `CK_Items_Kind` and the partial unique index on `(VariantOfId, VariantKey)`.

**Commit:** `INV3-P2: items, variants, attributes, units and conversions`

### P3: Engine and the five documents

**This is the core phase.** Old `ProductBatches`, `Stock`, `StockTransactions`, `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems`, `ContributionKinds` and their code are **deleted**, and the new tables in ERD §5 are created. Lending, retirement and purchasing are **rewired in this same phase** so the build stays green (ERD §6 and §7).

**Engine** (`Inventory.Infrastructure/Stock/`):
- `StockBalances` with `CHECK ActualQty >= 0`.
- `StockLedgerEntries`: insert-only, enforced by an immutability trigger plus `REVOKE UPDATE, DELETE`. It has no `IsActive` and no `xmin`.
- `MovingAverage` (pure, unit-tested):
  - in: `(qty, value, inQty, inRate) → (qty', value', rate')`;
  - out: the value drops by `qty × rate` and the rate is unchanged;
  - when the quantity reaches 0, value = 0 and the last rate is kept for the next in.
- `StockPoster.PostAsync(moves, voucher, ct)`:
  - lock balance rows `FOR UPDATE`, ordered by `(ItemId, WarehouseId)`;
  - validate availability for all moves first, so failure is all-or-nothing;
  - insert ledger rows and update balances.

  It runs in the ambient transaction opened by the dispatch decorator.
- `StockPoster.ReverseAsync(voucher)` reverses with the **original rates** and checks availability first.

**Documents** (`StockDocument` aggregate, `StockDocumentItem`):
- Header rules come from ERD §5's CHECK table, enforced in the domain **and** by the CHECKs.
- Each line freezes its `ConversionFactor`. `StockQty = Qty × Factor`. Fractions are checked on the line unit and on the stock unit (`Uom.FractionNotAllowed`).
- **Planner** (pure): `Plan(document, balances) → moves | errors`. It is used by submit and by a `GET /{id}/preview` endpoint, which is the prototype's "effect on stock" panel. The per-type rules are in WORKFLOWS §6–§10.
- **Lifecycle:**
  - Draft → Submit.
  - For ST with a `RequireReceiving` target: Dispatch → InTransit → Receive.
  - Submitted → Cancel (reason required, reversal).
  - Cancelled → Amend (new draft `Number-1`).
  - Draft → Delete (soft).
- **Line edits touch the header's `xmin`**, so a submit that races an edit fails with 409.
- **Returns** (PR and SI only):
  - `POST /{id}/return` creates a draft with `IsReturn` and `ReturnAgainstId`;
  - its lines carry `ReturnAgainstLineId`, are prefilled with the remaining quantity, and use the original `ValuationRate`;
  - submit rejects `Return.ExceedsOriginal`;
  - the original can't be cancelled while a submitted return exists (`Doc.HasReturns`).
- **OB:** `OpeningBalance.ItemHasHistory` if any ledger row exists for (item, warehouse), plus `Doc.DuplicateItem`.
- **PR:**
  - a supplier is required and must be active (through `Suppliers.Contracts`);
  - `ReceiptKind` is Purchase or Donation;
  - a Donation line needs `Rate > 0` (D13);
  - receiving against a PO updates `PurchaseOrderLines.ReceivedQty`, rejects anything over the remaining quantity unless the user has `Receipts.OverReceive`, and rolls back on cancel;
  - lendable lines need `SerialNumbers.Count == StockQty`, then create `LendableUnits` (Available) plus a `Received` event.
- **SI:**
  - `IssueTo` Family requires an active family (through `Beneficiaries.Contracts`);
  - Internal requires `Reason`;
  - Kitchen is rejected (§2);
  - with `RequireDistributionProof`, a Family issue needs a Proof attachment before submit.
- **ST:**
  - source ≠ target;
  - in two-step mode, `ReceivedQty <= Qty`, and a shortfall requires `ShortfallReason`.
- **SA:**
  - load lines with a `SystemQty` snapshot;
  - submit re-reads the balance and fails with `Adjustment.StockChanged` if it changed;
  - lines with a zero difference are dropped;
  - if |Σ value| > `AdjustmentApprovalThreshold`, the user needs `Inventory.Adjustments.Approve`.
- **Warehouse scope:**
  - reads use `ApplyWarehouseScope` for `StockDocument`, `StockLedgerEntry` and `StockBalance`;
  - writes use the existing write-scope rule (keeper of the warehouse, or `Warehouses.OperateAll`);
  - an ST needs scope on the **source** to create and dispatch, and on the **target** to receive.
- **Numbering:** five sequences, `OB-yyyy-nnnn`, ….
- **Attachments:** merge `LendingAttachments` into `Attachments` (OwnerType 1–4, Kind 1–5).

**Lending items in documents** (§2b, D17), all in the planner:
- PR and OB lines for a lending item need serials, or auto-number, matching `StockQty`.
- SI, SA and PR-return reject a lending item.
- ST lines for a lending item need `UnitIds` (Available units in the source warehouse).
- Cancelling a PR or OB that created units → `Receipt.UnitsInUse` unless every unit is Available with `TimesLent = 0`. Those units become Voided.

**Rewire (to compile and post only; the lending behaviour is proven in P4):**
- `LendableUnits.SourceDocumentItemId` replaces `BatchId` and `SourceReceiptId`.
- Lending hand-over, return, retirement and found post through `StockPoster` with `VoucherType` 6, 7, 8 and 9.
- `RetirementRequestItems` takes `UnitId`, **or** `ItemId` + `Quantity` for non-lending items, instead of a batch.
- `PurchaseOrderLines` gets `UomId` and `ConversionFactor`.
- The kitchen columns on `PurchaseOrders` become `ExternalRef*`.

**Endpoints:**

```
/api/inventory/opening-balances | purchase-receipts | stock-issues | stock-transfers | stock-adjustments
  GET (paged, filters: status, warehouseId, from, to, search)   GET /{id}   GET /{id}/preview
  POST   PUT /{id}   PUT /{id}/lines (replace all, draft only)   DELETE /{id}
  POST /{id}/submit   POST /{id}/cancel {reason}   POST /{id}/amend
  POST /{id}/dispatch  POST /{id}/receive {lines:[{lineId, receivedQty}], shortfallReason}   (ST)
  POST /{id}/return                                                                           (PR, SI)
  POST /{id}/load-lines {groupId?}                                                            (SA)
  POST|DELETE /{id}/attachments
/api/inventory/documents   GET (all five types, for the "all documents" list)
```

**Proof:** the **acceptance scenario** from WORKFLOWS §17. Run it through the HTTP file on an empty database and quote the psql result after each step.

| # | Step | Main warehouse | Kitchen store A |
|---|---|---|---|
| 1 | OB Main: RICE-DOH-5K 100 bag @ 20 | 100 / 2,000.00 / 20.0000 | |
| 2 | PR Donation, supplier s1: 50 @ 22 | 150 / 3,100.00 / 20.6667 | |
| 3 | SI Family: 30 | 120 / 2,480.00 / 20.6667 | |
| 4 | ST Main → store A (`RequireReceiving`): dispatch 20, receive 18, shortfall reason | 100 / 2,066.67 | 18 / 372.00 |
| 5 | SA Main "Damaged": counted 97 | 97 / 2,004.67 | |
| 6 | Cancel step 3 | 127 / 2,624.67 / 20.6667 | |

Each of these must be shown failing:
- `Uom.FractionNotAllowed`: SI of 23 kg of RICE-DOH-5K, where 23 kg = 4.6 bags;
- `Stock.Insufficient`;
- `OpeningBalance.ItemHasHistory`;
- `Return.ExceedsOriginal`;
- `Doc.HasReturns`;
- `Adjustment.NeedsApproval`, with a keeper who lacks Approve;
- `Adjustment.StockChanged`;
- `Issue.KitchenNotAvailable`;
- `UPDATE inv."StockLedgerEntries"`, which raises;
- **Concurrency:** two parallel SIs for the last unit, where exactly one succeeds.
- **Scope:** a keeper of Main gets 404 on a store-A document and 404 when receiving into store A.
- **Lending items in documents:**
  - a lending PR with 3 serials creates 3 Available units and writes +3;
  - an SI of a lending item gives `Issue.ItemIsLendable`;
  - an ST with 1 picked unit moves that unit;
  - cancelling the PR after a unit was lent gives `Receipt.UnitsInUse`.

  The rest of the lending proofs are in P4.

**Commit:** `INV3-P3: stock engine, five documents, lending and purchasing rewired`

### P4: Lending on V3

The goal is that **every row of the §2b feature table** works on the new engine, and that the new **lending item page** exists.

1. **Items:** the `lendable` flag endpoint with its D16 rules, and the `lendable` filter.
2. **Units:** `ProductId` → `ItemId` in every query and DTO, and the source document instead of the batch. `register` creates an OB with serials.
3. **Lendings:**
   - create, update, add and remove units, cancel, hand over (−1 per unit), change period, attachments, pledge PDF, timeline, period default;
   - opening loans: no ledger row.
4. **Returns:** each outcome as in §2b, plus the receipt PDF.
5. **Retirement:** a unit, or item + qty for non-lending items. Approval posts −1 or −qty. A unit lost on loan writes no row. The decider must differ from the requester (CHECK kept).
6. **Found:** +1 (VoucherType 9).
7. **Lending item page:** `GET /api/inventory/items/{id}/lending/overview`, plus `…/lending/units`, `…/lending/lendings` and `…/lending/events` (paged), as in §2b. The old `/lendings/products/{id}/history` becomes an alias.
8. **Dashboard, reports and supplier units:** they read the new columns. Response shapes are unchanged.
9. **`ILendingDirectory`:** signatures unchanged. Snapshot every method's output before and after, for the same seeded family, and diff them.
10. **Reconciliation (D18):** add a `LendingStockCheck` query, used by a test and by a hidden admin endpoint `GET /api/inventory/lending/reconcile` (permission `Inventory.Stock.ViewAllWarehouses`). It returns every (item, warehouse) where the balance ≠ the count of in-warehouse units.

**Proof:** one lending item, "كرسي متحرك" (wheelchair), through its whole life, on an empty database.

| # | Step | Balance Main | Units |
|---|---|---|---|
| 1 | Item created with `IsLendable` → changing the flag again after step 2 gives `Item.LendableLocked` | — | — |
| 2 | OB Main: 2 units with serials | 2 | 2 Available |
| 3 | PR Donation, supplier s1: 3 units | 5 | 5 Available |
| 4 | Lending to family F1: 2 units, Fixed 30 days, pledge attached → hand over | 3 | 2 OnLoan |
| 5 | Extend the period by 15 days → the period change is logged | 3 | |
| 6 | Return: unit 1 ToStock (condition Fair), unit 2 ToMaintenance | 5 | 4 Available, 1 Maintenance |
| 7 | Maintenance out → Available | 5 | 5 Available |
| 8 | ST Main → Branch: 1 picked unit | 4 (+1 Branch) | 1 unit Moved |
| 9 | Lending to F2: 1 unit → hand over → return Lost | 3 | 1 Lost |
| 10 | Found the lost unit, back into Main | 4 | Available |
| 11 | Retirement request for 1 unit, Damaged; approved by a **different** employee | 3 | 1 Retired |
| 12 | Opening loan: 1 unit already with family F3 | 3 (no change) | 1 OnLoan |

**After every step:**
- `/lending/reconcile` returns empty;
- the lending item page KPIs match the "Units" column;
- the timeline shows the step's event.

**Also show:**
- the same employee approving their own retirement gives the CHECK error;
- SI and SA of the item are rejected;
- the `ILendingDirectory` diff is empty in shape;
- the lending dashboard counts match the page.

**Commit:** `INV3-P4: lending on V3 and the lending item page`

### P5: Reports, dashboard, jobs, settings

**Reports:**

```
/api/inventory/reports/stock-ledger        ?itemId | templateId, warehouseId, voucherType, from, to  (paged; opening row before `from`)
/api/inventory/reports/stock-balance       ?warehouseId, groupId, belowMinimum, groupBy=item|template|group|warehouse, asOf
/api/inventory/reports/low-stock
/api/inventory/reports/issues-by-family    ?familyId, from, to   (net of returns)
/api/inventory/reports/receipts-by-supplier ?supplierId, kind, from, to   (net of returns)
/api/inventory/dashboard                   (stock value, kitchen-store value, below-minimum, drafts by type, in-transit, donations this month)
```

- `asOf` before today sums the ledger. Today reads `StockBalances`.
- `Reports.Export` gates the CSV variant on the **server**.

**New contract:** `IGoodsContributionReader.GetBySupplierAsync(ids, from, to)` in `Inventory.Contracts`. It is batch-shaped and `AsNoTracking`. No consumer is wired yet.

**Jobs:**
- `LowStockJob` moves to `ItemReorderLevels` and `StockBalances`, keeping the dedup-stamp behaviour.
- Delete `ExpiryAlertJob`.

**Settings:**
- Remove `ExpiryWarningDays`, both the key and its seeding.
- Bound every numeric setting and query parameter, fixing the earlier review's M3: `daysAhead` and the thresholds.

**Events:** delete the batch and expiry events from `Inventory.Contracts/Events`. Keep `LowStockDetected`. Add:
- `GoodsDonationReceived` (supplier, document, value);
- `StockDocumentSubmitted` (type, id).

Both are enqueued in the same save.

**Commit:** `INV3-P5: reports, dashboard, jobs, settings, contribution reader`

### P6: Permissions and cleanup

- Apply the §6 mapping in the registry and in `InventoryPermissionSource`.
  - Obsolete constants get `[Obsolete]`, are hidden from the catalog and are removed from the role seeds.
  - The P1-style SQL step deletes their role claims and employee overrides.
- Update the permission counts in the registry assertions and in `CLAUDE.md`.
- **Dead code:** grep `src/` for `Batch|Expiry|ContributionKind|StockEntry|StockCount|ProductCategor|Fefo|BatchAllocator`. The result must be empty apart from `[Obsolete]` permission constants and old migration files.

**Commit:** `INV3-P6: permissions and dead-code removal`

### P7: Fresh install and documentation

- **Scratch database** `ams_modular_fresh`: apply every context in `ModuleDependencyOrder.SchemaOrder` from empty, then run the P3 acceptance scenario again.
- `\dt inv.*` must list **exactly** the 29 tables in ERD §1.
- **Probe:** `migrations add Probe` gives an empty migration for every context. Remove it afterwards.
- **`CLAUDE.md`:**
  - Inventory V3 summary;
  - the lending-item rules (§2b, D15–D19) and the lending item page routes;
  - D1–D14;
  - §2 kitchen deferral, with the list of `INV3-KITCHEN-DEFERRED` sites;
  - the removed routes;
  - the costing change;
  - the new tables.
- **`PROGRESS.md`:** every proof, plus a "Kitchen follow-up" list of what the kitchen plan must reconnect.

**Commit:** `INV3-P7: fresh install, probe, docs`

---

## 5. Pure classes (unit-tested, no DbContext, no clock)

| Class | Must cover |
|---|---|
| `UomResolver` | the stock unit; item conversion wins over global; global; reverse; no conversion; the factor is returned with its source |
| `VariantGenerator` | the cartesian product; existing combinations skipped; a missing attribute; code and name building; stable `VariantKey` |
| `MovingAverage` | in at a new rate; out leaves the rate unchanged; reaching zero; in after zero; reversal at the original rate |
| `StockDocumentPlanner` | the rules per type (§4 P3), the fraction checks, aggregated availability, SA approval threshold, ST one-step vs two-step, **lending-item rules** (serial count, SI/SA/PR-return rejected, ST unit picks) |
| `LendingStockCheck` (the query's rule, as a pure function over balances and units) | balance = units in Available, UnderMaintenance or PendingRetirement per (item, warehouse); OnLoan, Retired, Lost and Voided are excluded |

---

## 6. Permission mapping (P0 fills the exact strings; this is the intent)

| Area | Strings |
|---|---|
| Items, groups, units, conversions | Reuse `Inventory.Products.*`, `Inventory.Categories.*`, `Inventory.UnitsOfMeasure.*` (or whatever exists) |
| **New** | `Inventory.ItemAttributes.View/Create/Update` |
| Opening balance | **New** `Inventory.OpeningBalances.View/Create/Submit/Cancel` |
| Purchase receipt | Reuse `Inventory.Receipts.*` (+ `OverReceive`) |
| Stock issue | Reuse `Inventory.Distributions.*` |
| Transfer | Reuse `Inventory.Transfers.*` (+ Dispatch/Receive if separate today) |
| Adjustment | Reuse `Inventory.Adjustments.*` (+ `Approve`) |
| Ledger, balance, reports | Reuse `Inventory.Transactions.View`, `Inventory.Stock.View`, `Inventory.Stock.ViewAllWarehouses`, `Inventory.Warehouses.OperateAll`, `Inventory.Reports.View/Export` |
| **Obsolete** | `Inventory.Batches.*`, `Inventory.Returns.*` (returns now ride on Receipts and Distributions), `Inventory.StockCounts.*`, and any ContributionKind or expiry permission |
| **Untouched** (kitchen deferred) | `Inventory.KitchenIssues.*`, `Inventory.KitchenReturns.*`. They are left as they are. Note them in PROGRESS.md. |

---

## 7. Risks

| Risk | Mitigation |
|---|---|
| Kitchen breaks at runtime even though it compiles | P0 lists every call. §2 requires empty results, never exceptions. Smoke-test the Kitchen endpoints after P3 and record any that now return empty. |
| Suppliers or Beneficiaries keep dangling product ids | P1 clears link tables in their own migrations, after the owner confirms |
| Balance and units drift apart for lending items | D18 invariant, the `/lending/reconcile` check after every P4 step, and a unit test |
| Families screens break because `ILendingDirectory` changes | The signatures are frozen, and P4 step 9 diffs the outputs |
| P3 is too large for one session | Split it if needed: **P3a** engine and OB/PR/SI, **P3b** ST/SA, returns, lending and purchasing. Each half must end green. |
| Fresh-install ordering | D7 plus the P6 scratch-database run |
| Angular breaks | Expected. The current inventory web screens target removed routes. P0 lists them, and the web plan follows. |
