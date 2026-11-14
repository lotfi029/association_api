# Inventory V3: how each feature works, step by step

This is a companion to `INVENTORY-V3-PLAN.md`. It covers every feature: who uses it, the screen, the steps, the checks, what gets written to the stock ledger, and a worked example.
The same numbers run through the whole document, so the examples can be checked against each other.

**Conventions**
- *Stock unit* = the item's base unit. The ledger and the balances are always in the stock unit.
- *Rate* = value per stock unit. *Moving average* = the item's average value in one warehouse (D2).
- 🔒 = permission check · 🏬 = warehouse-scope check (the user must keep that warehouse, or hold the all-warehouses permission) · ⚠ = error returned.
- Unless a section says otherwise, every document follows the shared document lifecycle in §0.

---

## 0. The document lifecycle (shared by OB, PR, SI, ST and SA)

```mermaid
stateDiagram-v2
    [*] --> Draft: Create
    Draft --> Draft: Edit header / add, edit, remove lines
    Draft --> [*]: Delete (soft)
    Draft --> Submitted: Submit (posts to ledger)
    Draft --> InTransit: Dispatch (two-step transfer only)
    InTransit --> Submitted: Receive
    InTransit --> Cancelled: Cancel (reverses dispatch)
    Submitted --> Cancelled: Cancel (posts reversal)
    Cancelled --> [*]
    Cancelled --> Draft: Amend (new copy, number-1)
```

| Step | What happens | Checks |
|---|---|---|
| **Create** | Number reserved from the series (`OB-`, `PR-`, `SI-`, `ST-`, `SA-` + year + sequence). Status Draft. | 🔒 `<Doc>.Create` · 🏬 warehouse(s) |
| **Edit** | Header and lines can change. Each line edit touches the header's concurrency token, so a submit that races an edit fails. | Draft only |
| **Delete** | Soft delete. The number is kept and never reused. | Draft only |
| **Submit** | One DB transaction: validate → convert each line to stock qty → `StockPoster.Post` → status Submitted → outbox event. All or nothing. | 🔒 `<Doc>.Submit` · rules per document below |
| **Cancel** | Posts **reversal** rows with the **original rates**. The original rows are never edited. | 🔒 `<Doc>.Cancel` · reason required · ⚠ `Stock.Insufficient` if the reversal would make stock negative (e.g. a receipt whose goods were already issued) · ⚠ `Doc.HasReturns` if a submitted return points to it |
| **Amend** | Copies a Cancelled document into a new Draft with `AmendedFromId` and number `PR-2026-0007-1`. | Cancelled only |
| **Attach** | Proof, signature or photo files. | Draft, or Submitted for signatures only |

### What `StockPoster.Post` does for every line (the engine)

1. Resolve the factor: `ItemUoms(item, lineUom)` → `UomConversions(lineUom → stockUom)` → reverse pair → ⚠ `Uom.NoConversion`.
2. `stockQty = qty × factor` · check fractions on the line unit and on the stock unit · ⚠ `Uom.FractionNotAllowed`.
3. Lock the `StockBalances` row for (item, warehouse) with `FOR UPDATE`, in a fixed order (item id, then warehouse id), and create it if missing.
4. **In (+):** `newValue = oldValue + stockQty × rate` · `newQty = oldQty + stockQty` · `newRate = newValue / newQty`.
   **Out (−):** ⚠ `Stock.Insufficient` if `oldQty < stockQty` · `value −= stockQty × currentRate` · the rate is unchanged.
5. Insert a `StockLedgerEntries` row: item, warehouse, voucher type/id/no/line, ±qty, qty after, incoming rate, valuation rate, value difference, employee, posting date.
6. Update the balance. A `CHECK ActualQty >= 0` constraint is the last guard.

---

## 1. Item groups (أقسام الأصناف)

**Who:** 🔒 `Inventory.Categories.*` · **Screen:** Settings → Items → Groups (tree)

1. Create a group with a name and an optional parent (one level, as today).
2. Edit the name or move it under another parent. ⚠ `ItemGroup.Cycle`, ⚠ `ItemGroup.DepthExceeded`.
3. Deactivate. ⚠ `ItemGroup.InUse` if active items or child groups use it.

Groups are used in item filters, and the Stock Balance report can roll totals up by group.

---

## 2. Units of measure and conversions (الوحدات والتحويل)

**Who:** 🔒 `Inventory.Units.*` · **Screen:** Settings → Units (two tabs)

### 2.1 Units
1. Create a unit: Name (كيلو), Symbol (kg), `AllowsFractions` (kg yes, piece no).
2. Deactivate. ⚠ `Uom.InUse` if it is any item's stock unit.

### 2.2 Global conversions
1. Add `From → To × Factor`, e.g. `kg → g × 1000`, `ton → kg × 1000`. ⚠ factor must be > 0 · ⚠ `UomConversion.Duplicate` (one row per pair; the reverse is derived and is not stored).
2. Edit the factor. This affects **new** lines only, because each submitted line keeps the factor it used.

### 2.3 Item-specific conversions (on the item, §3)
- `Carton = 12 Piece` for "Oil 1 L". It wins over a global conversion for that item.

**Lookup order when a line uses unit U for item I (stock unit S):** item conversion (I, U) → global (U→S) → global (S→U) as 1/factor → ⚠ `Uom.NoConversion`.

**Example:** "Oil 1 L", stock unit Piece, item conversion Carton = 12. A line of **10 Carton** becomes **120 Piece**. A line rate of **600 per Carton** becomes **50 per Piece**.

---

## 3. Items, attributes and variants (الأصناف والسمات)

**Who:** 🔒 `Inventory.Products.*` (string kept) and the new `Inventory.Items.Attributes.*` · **Screen:** Items

### 3.1 Attributes (السمات)
1. Create an attribute such as **Brand** (الماركة) or **Pack** (العبوة).
2. Add values with a short code: Brand {Doha=DOH, Al-Doha Gold=DGL}, Pack {1 kg=1K, 5 kg=5K}. ⚠ `AttributeValue.Duplicate`.
3. A value used by a variant can be deactivated but not deleted.

### 3.2 Plain item (most items)
1. Create an item: Code (auto `ITM-00001` or typed), Name, Group, **Stock unit**, Is stock item, Is lendable (+ default loan days).
2. Optionally add item conversions (Carton = 12).
3. Optionally add a reorder level per warehouse (§5).
4. Edit. The **stock unit is locked** once the item has ledger rows (⚠ `Item.UomLocked`).

### 3.3 Template and variants

```mermaid
flowchart LR
    T[Template: Rice<br/>IsTemplate, not stocked<br/>attributes: Brand, Pack] --> V1[Rice-DOH-1K]
    T --> V2[Rice-DOH-5K]
    T --> V3[Rice-DGL-1K]
    T --> V4[Rice-DGL-5K]
```

1. **Create the template:** Name "Rice", group, stock unit, ✔ *Has variants*, then pick the attributes it uses (Brand, Pack).
2. **Generate variants:** choose values (Brand: DOH, DGL × Pack: 1K, 5K). The system shows a preview of the 4 combinations, and the user unticks any that aren't needed. On confirm, each variant is created with:
   - code `RICE-DOH-1K`, name "Rice – Doha – 1 kg";
   - the template's group, stock unit and lendable flag (each can be edited per variant).
3. **Add a single variant later:** pick one value per attribute. ⚠ `Variant.MissingAttribute` · ⚠ `Variant.DuplicateCombination`.
4. **Rules:**
   - a template is never on a stock document (⚠ `Item.IsTemplate`);
   - a template can't be deactivated while active variants exist;
   - an attribute can't be removed from a template that has variants.
5. **Where the template is used:** reports roll up "all rice", and other modules (a family's need, a kitchen recipe) may point to the template, meaning *any variant*.

**Variant or unit?**

| Case | Use |
|---|---|
| 1 kg bags and 5 kg bags sit on the shelf and are counted separately | Variant (Pack) |
| Brand A and Brand B | Variant (Brand) |
| Same bottles, counted one by one or by the carton | Item conversion (Carton = 12) |

---

## 4. Warehouses and keepers (المخازن وأمناء المخازن)

**Who:** 🔒 `Inventory.Warehouses.*` · **Screen:** Settings → Warehouses (unchanged from today)

1. Create a warehouse: Code, Name, Type (Main / Kitchen store + kitchen), Address, `RequireReceiving`.
2. Assign keepers: pick employees through the HR contract (`keeper-candidates`). ⚠ `Warehouse.KeeperAlreadyAssigned`.
3. **Scope:** on each request the user's kept warehouses are read. Lists show only those warehouses. Opening a document in another warehouse by id returns **404**.
4. Deactivate. ⚠ `Warehouse.HasStock` if any balance is ≠ 0 · ⚠ `Warehouse.HasDrafts`.

---

## 5. Reorder levels and low-stock alerts (حد الطلب)

**Who:** 🔒 `Inventory.Products.Update` · **Screen:** Item → Reorder levels tab

1. Set the minimum qty per warehouse, in the stock unit.
2. **LowStockJob** (every `LowStockCheckIntervalMinutes`): for each level where `ActualQty < MinQty` and no alert has been sent yet, it raises `LowStockDetected` through the outbox, then stamps `LowStockNotifiedAt`.
3. When the qty rises above the minimum again, the stamp is cleared, so the next drop alerts again.
4. Dashboard card: "Below minimum" list.

---

## 6. Opening balance (رصيد أول المدة) `OB-`

**Who:** 🔒 `Inventory.OpeningBalances.*` · 🏬 target warehouse
**When:** once per item per warehouse, at go-live or when a new warehouse opens.

```mermaid
flowchart LR
    A[New OB<br/>warehouse + date] --> B[Add lines<br/>item, qty, unit, rate]
    B --> C{Submit}
    C -->|item already has ledger rows here| E[⚠ OpeningBalance.ItemHasHistory]
    C -->|ok| D[Ledger +qty at rate<br/>Balance created]
```

1. Header: warehouse, posting date (may be in the past, i.e. the go-live date), notes.
2. Lines: item (plain or variant), qty, unit, **rate** (value per entered unit, may be 0). A line can also be **imported from Excel** (item code, qty, unit, rate).
3. **Submit checks:**
   - ⚠ `OpeningBalance.ItemHasHistory` if the item already has any ledger row in that warehouse;
   - ⚠ duplicate item on two lines;
   - ⚠ template item.
4. **Ledger:** +stockQty at rate per line, `VoucherType = OpeningBalance`.
5. **Cancel:** allowed only while nothing else has moved that item in that warehouse.

**Example (warehouse Main):** Rice-DOH-5K: **100 bags @ 20** → balance 100, value 2,000, rate 20.

---

## 7. Purchase receipt (استلام مشتريات / تبرعات عينية) `PR-`

**Who:** 🔒 `Inventory.Receipts.*` · 🏬 target warehouse
**Covers:** purchases, goods donations, receiving against a purchase order, lendable items, and returns to the supplier.

```mermaid
flowchart TD
    A[New PR] --> K{Kind}
    K -->|Purchase| P[Supplier required<br/>optional: from PO]
    K -->|Donation| D[Donor = supplier record<br/>rate = estimated value, may be 0]
    P --> L[Lines: item, qty, unit, rate]
    D --> L
    L --> S{Lendable item?}
    S -->|yes| SN[Serial numbers per unit]
    S -->|no| SUB
    SN --> SUB[Submit]
    SUB --> LED[Ledger +qty at rate]
    SUB --> LU[Lendable units created<br/>status Available]
    SUB --> PO[PO line ReceivedQty updated]
    SUB --> EV[Event: GoodsReceived<br/>→ sponsor contribution view]
```

1. **Header:** warehouse, posting date, **Kind** (Purchase / Donation), **Supplier or donor** (from `sup`, must be active, ⚠ `Supplier.Inactive`), supplier's reference no., notes.
2. **From a PO (optional):** pick an open PO for the same warehouse. Lines are prefilled with the remaining qty (ordered − received) in the PO's unit and estimated cost. The user edits them down to what arrived. ⚠ `Receipt.ExceedsPo` if qty > remaining (unless `Inventory.Receipts.OverReceive`).
3. **Lines:** item, qty, unit, rate. For **Donation** the rate is the estimated market value, used for aid-value reports (0 is allowed).
4. **Lendable items** (wheelchairs and similar): one serial number per stock unit, or "auto-number". ⚠ `Receipt.SerialCountMismatch`, ⚠ `LendableUnit.SerialTaken`.
5. **Submit:**
   - ledger +stockQty at `rate / factor` per line;
   - lendable lines → one `LendableUnit` per piece (Available, in this warehouse, linked to the PR line) plus a `Received` unit event;
   - PO lines → `ReceivedQuantity +=`; a PO that is fully received becomes Received;
   - a Donation → outbox `GoodsDonationReceived` (supplier, items, value).
6. **Cancel:** ⚠ if lendable units from it are no longer Available, or stock is insufficient. PO received qty is rolled back.

**Example:** Donation from **Doha Charity**: Rice-DOH-5K **50 bags @ 22**.
Balance: qty 150, value 2,000 + 1,100 = **3,100**, rate **20.6667**.

### 7.1 Return to supplier (مرتجع للمورد)

1. On a Submitted PR, click **Create return**. A new PR draft is created with `IsReturn = true`, `ReturnAgainstId` = the original, the same supplier and warehouse, and lines prefilled with the returnable qty (received − already returned).
2. The user edits the quantities and enters a reason (required).
3. **Submit:**
   - ⚠ `Return.ExceedsOriginal` if more is returned than is left on the original;
   - ⚠ `Stock.Insufficient` if the stock isn't there.
   - Ledger: **−qty at the original line's rate** (the receipt is undone at its own value).
   - Lendable lines must name the serials returned, and those units become Voided.

---

## 8. Stock issue (صرف) `SI-`

**Who:** 🔒 `Inventory.Distributions.*` (string kept) · 🏬 source warehouse
**Covers:** distributions to families, issues to a kitchen, internal use, and returns of any of these.

```mermaid
flowchart TD
    A[New SI] --> T{Issue to}
    T -->|Family| F[Family required<br/>member optional<br/>proof if setting on]
    T -->|Kitchen| KI[Kitchen required<br/>often from a kitchen request]
    T -->|Internal| IN[Reason required]
    F --> L[Lines: item, qty, unit<br/>available qty shown live]
    KI --> L
    IN --> L
    L --> SUB[Submit]
    SUB --> LED[Ledger −qty at current rate]
    SUB --> EV[Event to Kitchen / Families]
```

1. **Header:** source warehouse, posting date, **Issue to**:
   - **Family:** family (from `ben`, must be active, ⚠ `Family.Inactive`), optional member and receiver name;
   - **Kitchen:** kitchen (from `kit`), optional kitchen request;
   - **Internal:** reason text (office use, damaged packaging given away…).
2. **Lines:** item, qty, unit. The screen shows **available qty** in the chosen unit (balance ÷ factor). The rate is read-only and comes from the moving average.
3. **Proof:** if `RequireDistributionProof = true` and Issue to = Family, a proof attachment is required before submit (⚠ `Issue.ProofRequired`).
4. **Submit:**
   - ⚠ `Stock.Insufficient` (names the item, available qty and requested qty);
   - ledger **−stockQty at the current rate**, and the line stores that rate and amount for reports;
   - events: Family → `GoodsIssuedToFamily` (for the family's history); Kitchen → `StockIssuedToKitchen` (Kitchen receives the materials).

**Example:** Family **#F-0123** receives Rice-DOH-5K **30 bags**.
Value out = 30 × 20.6667 = **620.00** → balance 120, value **2,480**, rate 20.6667.

### 8.1 Kitchen request → issue

1. Kitchen raises a material request (Kitchen module). It appears in **Inventory → Kitchen requests**.
2. The storekeeper opens it and clicks **Issue**. An SI draft is created with Issue to = Kitchen and lines prefilled. The kitchen's units are converted (e.g. kitchen asks for kg; the item is stored in 5 kg bags, so 25 kg = 5 bags).
3. Or **Reject** with a reason (🔒 `Kitchen.MaterialRequests.Reject`). Kitchen is notified.
4. If the kitchen has its own **kitchen store** and `KitchenStoreManagedFrom` routes requests there, the request becomes a **Stock Transfer** Main → Kitchen store (§9) instead of an issue. *Confirm the current rule in P0.*

### 8.2 Return from a family or kitchen (مرتجع صرف)

1. On a Submitted SI, click **Create return**. An SI draft is created with `IsReturn`, against the original, lines prefilled with qty issued − already returned.
2. **Kitchen returns created automatically:** the Kitchen `MaterialsReturned` event creates this draft (`ExternalRef` = Kitchen's return no.). A keeper confirms the quantity received and submits.
3. **Submit:** ⚠ `Return.ExceedsOriginal`. Ledger **+qty at the original issue rate**, into the original warehouse, or another one if the header is changed and the user keeps that warehouse.

---

## 9. Stock transfer (تحويل بين المخازن) `ST-`

**Who:** 🔒 `Inventory.Transfers.*` · 🏬 source warehouse to create and dispatch; 🏬 target warehouse to receive

### 9.1 One step (target `RequireReceiving = false`)

1. Header: from warehouse, to warehouse (⚠ `Transfer.SameWarehouse`). Lines: item, qty, unit.
2. **Submit:** two ledger rows per line: **source −qty at the source rate**, then **target +qty at that same rate**. The target's moving average is recomputed.

### 9.2 Two steps (target `RequireReceiving = true`)

```mermaid
sequenceDiagram
    participant S as Source keeper
    participant DB as Ledger
    participant T as Target keeper
    S->>DB: Dispatch (Draft → InTransit): source −20 @ 20.6667
    Note over DB: value 413.33 shown in the "In transit" report
    T->>DB: Receive 18 (InTransit → Submitted): target +18 @ 20.6667
    Note over DB: shortfall 2 × 20.6667 = 41.33 recorded on the ST as transit loss + reason
```

1. **Dispatch:** source −qty. The document is now InTransit and appears in the target's "Incoming transfers".
2. **Receive:** the target keeper enters the received qty per line (≤ sent). ⚠ a reason is required if received < sent.
3. Ledger: target +received at the dispatch rate. The shortfall is stored on the line (`SentQty − ReceivedQty`) with its value. The **Transit loss** report reads it, and no extra document is created.
4. **Cancel while InTransit:** source +qty back (reversal). Cancelling after receive follows the normal rules.

**Example:** Main → Kitchen store A, Rice-DOH-5K **20**, two-step, **18** received.
Main: 120 → 100 (value 2,480 − 413.33 = 2,066.67) · Kitchen store A: 0 → 18 @ 20.6667 · transit loss 2 bags = 41.33.

---

## 10. Stock adjustment (تسوية / جرد) `SA-`

**Who:** 🔒 `Inventory.Adjustments.*` · 🏬 warehouse
**Covers:** periodic counts, damage, loss, expiry write-off, data-entry fixes.

```mermaid
flowchart LR
    A[New SA<br/>warehouse + reason] --> B[Load items<br/>all / group / picked]
    B --> C[System qty snapshot<br/>per line]
    C --> D[Enter counted qty]
    D --> E{Value of difference<br/>> threshold?}
    E -->|no| F[Submit]
    E -->|yes| G[Needs Adjustments.Approve]
    G --> F
    F --> H[Ledger ± difference<br/>at current rate]
```

1. **Header:** warehouse, posting date, **Reason** (Periodic count, Damaged, Lost, Expired, Data entry, Other) plus reason text.
2. **Load lines:** all items in the warehouse, one group, or picked items. Each line stores **System qty** (balance at load time).
3. **Count:** enter **Counted qty** per line (blank = not counted, so the line is skipped on submit). Optionally print a count sheet first.
4. **Submit:**
   - System qty is **re-read**; ⚠ `Adjustment.StockChanged` if stock moved since the lines were loaded (the user reloads);
   - difference = counted − system; lines with 0 difference are dropped;
   - if |difference value| > `AdjustmentApprovalThreshold`, the submitter needs 🔒 `Inventory.Adjustments.Approve`, otherwise ⚠ `Adjustment.NeedsApproval`;
   - ledger: **+diff** at the current rate (or the item's last rate if the balance is 0), **−diff** at the current rate.

**Example (Main):** Rice-DOH-5K system **100**, counted **97**, reason Damaged → **−3 × 20.6667 = −62.00** → balance 97, value 2,004.67.

---

## 11. Stock ledger (دفتر حركة الصنف), report

**Who:** 🔒 `Inventory.Transactions.View` · 🏬 rows limited to kept warehouses

1. **Filters:** item (picking a template includes all its variants), item group, warehouse, date range, document type, document no., party.
2. **Columns:** date · document (link) · type · party · in qty · out qty · **balance after** · rate · value in/out · **balance value**.
3. **Opening row:** the balance before the date range is shown as the first row.
4. **Export:** Excel/CSV (🔒 `Inventory.Reports.Export`).
5. Cancelled documents show their original row and the reversal row, both marked.

**Example: Rice-DOH-5K @ Main**

| Date | Doc | In | Out | Balance | Rate | Value |
|---|---|---|---|---|---|---|
| 01-11 | OB-2026-0001 | 100 | | 100 | 20.0000 | 2,000.00 |
| 03-11 | PR-2026-0004 (Doha Charity) | 50 | | 150 | 20.6667 | 3,100.00 |
| 05-11 | SI-2026-0010 (F-0123) | | 30 | 120 | 20.6667 | 2,480.00 |
| 07-11 | ST-2026-0002 → Kitchen A | | 20 | 100 | 20.6667 | 2,066.67 |
| 10-11 | SA-2026-0001 (Damaged) | | 3 | 97 | 20.6667 | 2,004.67 |

---

## 12. Stock balance (أرصدة المخزون), report

**Who:** 🔒 `Inventory.Stock.View` · 🏬

1. **Filters:** warehouse(s), item group, item / template, **as of date** (default today), "below minimum only", "show zero".
2. **Group by:** item (default) · template (sums its variants) · group · warehouse.
3. **Columns:** item · warehouse · qty (stock unit) · qty in an alternative unit (optional, e.g. cartons) · rate · value · minimum · status (OK / Low / Out).
4. Today's balances come from `StockBalances`. An as-of date sums `StockLedgerEntries` up to that date.

**Example as of 10-11, grouped by template "Rice":** Main 97 (2,004.67) + Kitchen A 18 (372.00) = **115 bags, 2,376.67**.

---

## 13. Purchase orders (أوامر الشراء)

**Who:** 🔒 `Inventory.PurchaseOrders.*` · 🏬 target warehouse · lifecycle Draft → Sent → PartiallyReceived → Received / Cancelled

1. Create by hand (warehouse, supplier, lines of item, qty, unit, estimated cost), or **automatically from Kitchen** (`KitchenPurchaseRequested` event; the origin is stored in `ExternalRef*`).
2. **Send:** marks it Sent (printable/PDF to the supplier).
3. **Receive:** done only through a **Purchase Receipt** (§7 step 2). Each receipt updates `ReceivedQuantity`.
4. **Close/Cancel:** with a reason. Not allowed while a PR draft against it exists.
5. A PO **never** touches the ledger.

---

## 14. Lending (العهد / الإعارة): kept, rewired off batches

**Who:** 🔒 `Inventory.Lendings.*` · 🏬

1. **Units come from a PR** of a lendable item (§7 step 4), or are registered by hand for items you already hold. Each unit has a number, serial, condition and status Available.
2. **Create lending:** family, receiver (name, ID, phone), period (Fixed with a return date / Open), pick Available units. Pledge attachment if `Lending.PledgeRequired`.
3. **Hand over:** status Active. Units become OnLoan, `WarehouseId = null`. Ledger **−1 per unit** (`LendingOut`) at the current rate.
4. **Change period:** extend, make open, or set an end date. Each change is logged with a reason.
5. **Return (partial or full):** per unit choose condition and outcome:
   - ToStock → unit Available, ledger **+1** (`LendingReturn`);
   - ToMaintenance → unit UnderMaintenance, ledger +1;
   - ToRetirement → a retirement request is created;
   - Lost → item outcome Lost, no ledger row.
   The lending becomes PartiallyReturned or Returned.
6. **Retirement:** request (reason, disposal method) → approved by **another** employee → unit Retired. Ledger −1 if the unit was in stock. Retirement of **non-lendable** stock (item + qty) works the same way and replaces a damage adjustment where an approval trail is wanted.
7. Each step writes a unit event (the unit's history).

---

## 15. Sponsor contributions (مساهمات الداعم), the cross-module view that replaces Contribution Kind

**Who:** Sponsorship / Suppliers screens (outside Inventory) · **Inventory's part:** `IGoodsContributionReader`

```mermaid
flowchart LR
    F[Finance: money receipts<br/>by donor] --> V[Sponsor contributions view<br/>Sponsorship module]
    I[Inventory: Donation PRs<br/>minus returns, by donor] --> V
    V --> R[Per sponsor: date · type Money/Goods ·<br/>reference · item/qty · value]
```

1. When a Donation PR is submitted, the goods are on record against the donor (§7).
2. The sponsor screen calls `IGoodsContributionReader.GetBySupplierAsync(ids, from, to)` and gets submitted Donation PRs **net of returns**: date, PR no., item, qty, value (qty × rate).
3. It merges these with Finance's money receipts for the same donor. The "kind" column is simply which module the row came from.
4. Totals: money · goods value · grand total, per period.

**Example:** Doha Charity, Nov 2026 → Goods: PR-2026-0004 Rice-DOH-5K 50 = **1,100** · Money (Finance): **5,000** → total **6,100**.

---

## 16. Dashboard (لوحة المخزون)

| Card | Source |
|---|---|
| Stock value per warehouse | `StockBalances` |
| Below minimum | §5 |
| Drafts waiting (by type) | `StockDocuments` Status = Draft |
| Incoming transfers | ST InTransit to my warehouses |
| Open kitchen requests | §8.1 |
| Issued this month to families (qty / value) | SI Family, net of returns |
| Donations received this month | PR Donation |
| Active lendings overdue | §14 |

---

## 17. End-to-end check (the numbers above in one run)

| # | Action | Main: qty / value | Kitchen A: qty / value |
|---|---|---|---|
| 1 | OB 100 @ 20 | 100 / 2,000.00 | — |
| 2 | PR Donation 50 @ 22 | 150 / 3,100.00 | — |
| 3 | SI Family 30 | 120 / 2,480.00 | — |
| 4 | ST two-step 20 sent, 18 received | 100 / 2,066.67 | 18 / 372.00 |
| 5 | SA Damaged −3 | 97 / 2,004.67 | 18 / 372.00 |
| 6 | Cancel SI (step 3) | 127 / 2,624.67 | 18 / 372.00 |

Step 6 adds 30 back at the original 20.6667 (620.00), and the rate stays 20.6667. These six rows become the P3 acceptance test in the plan.
