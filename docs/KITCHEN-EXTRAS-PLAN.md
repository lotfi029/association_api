# Plan: FR-017 Extra Materials on a Production Request (KX)

**Spec:** `KITCHEN-FRS-FR017-EXTRA-MATERIALS.md` (FR-017.1–.15 with .2a and .2b, BR-017–021, scenario H).
**Prototype:** `kitchen-frs-prototype.html`. It shows the «مواد إضافية على الطلب» section on the production request file and on the production and consumption screen.
**Repositories:**
- `D:\Freelance\Association\repos\accosiation_api` (`Ams.Modular`, .NET 10, PostgreSQL)
- `D:\Freelance\Association\repos\association_web` (Angular, design v2)

**Order:** API sessions KX-A0 to KX-A6, then web sessions KX-W1 to KX-W4. One commit and one proof per session.

---

## 0. How the FRS maps onto the code that exists

| FRS term | Existing code | Decision |
|---|---|---|
| Production request | `ProductionPlan` (KPL). Its lines are meal × servings; Release creates one `ProductionOrder` per line. | The parent of an extra is the **plan**. |
| "The meal in the current production" | `ProductionOrder` (KPO). It has **one meal** and its own servings, lines, consumption and cost. | **An extra is linked to exactly one open `ProductionOrder`.** The meal is that order's `MealId`, and the meal list is the plan's open orders. This gives FR-017.2a for free: cost, consumption and variance are already per order, so per meal. |
| Quick production request | `CreateProductionRequest` creates a one-line QuickRequest plan. | Same. The plan has one order, so the meal is pre-selected. |
| Manual order without a plan | `CreateProductionOrder` | Allowed. The meal list contains only that order. |
| Issue from inventory | `MaterialRequest` → Inventory `KitchenIssue` → `MaterialsIssuedToKitchen` → `KitchenDelivery` → receive | Add a new `MaterialRequestPurpose.Extra`, and link each request line to its extra. |
| Purchase | `KitchenPurchaseRequested` → Draft `PurchaseOrder` (pre-assigned id) → `PurchaseOrderReceived` → TopUp | Reuse the event with `Source = "KitchenExtra"`. Its existing nullable `ProductionOrderId` and `MealId` are enough, so no event shape changes. |
| Consumption and cost | `ProductionOrderLine` (planned/actual) → `ProduceProductionOrder` (FEFO) → `ProductionConsumption` → `BatchMealCostCalculator` | Each approved extra becomes **an `ProductionOrderLine` with `IsExtra = true`**. Produce, FEFO, consumption and costing then include it with no second engine. |
| "Completed" | Produce (order → Produced) and Plan Close | Produce is blocked while the order has an extra pending approval. A shortage of a purchased extra already blocks Produce, because FEFO is all-or-nothing. |

---

## 1. Decisions (change any before KX-A1)

| # | Decision | Default |
|---|---|---|
| **X-D1** | Who may create extras | **KitchenManager** only. Cook gets View. This is FRS §7 *"whether a cook may request extras"*. Switch it by granting `Kitchen.Extras.Create` to Cook in seeder V5. |
| **X-D2** | Approval limit | Approval is needed when **value > 300 EGP or value > 10% of the order's planned material cost**. Both values are settings (§3.6). Otherwise the extra is **auto-approved on submit**: the approver is the submitter and the rule is recorded ("ضمن صلاحية مدير المطبخ"). |
| **X-D3** | Unknown value (no receipt value and no estimate) | Treated as **needing approval**. The preview says "لا يوجد سعر — يحتاج اعتمادًا". |
| **X-D4** | Who approves above the limit | Holders of the new permission `Kitchen.Extras.Approve`, which is dangerous. It is seeded to the **FinanceManager** role (verify the role name in KX-A0) and to Admin. **The approver must not be the requester (SoD)**: if they are the same person, the result is 409 `Extra.SelfApproval`. |
| **X-D5** | Where the quantity comes from | Three parts, in this order:<br>• **(a) free kitchen stock** (`KitchenFreeStock`): consumed at Produce, with no request;<br>• **(b) the kitchen store / main warehouse** (`IKitchenStoreStockReader`, net of open requests): an Extra material request;<br>• **(c) the rest**: purchase.<br>The preview shows all three. |
| **X-D6** | Charging | `ExtraCharge` is either `Production` (in the meal cost) or `KitchenOverhead`, which is consumed from stock but **excluded from the meal cost** and reported separately. Defaults by reason: Packaging → Overhead; all others → Production. The user can change it. |
| **X-D7** | Reason categories (an enum with no default; the API rejects null) | `SponsorTaste`, `MoreBeneficiaries`, `RecipeShortfall`, `Packaging`, `Other`. `ReasonText` is required in every case, 3 to 500 characters. |
| **X-D8** | Several extras for the same product on the same order | Allowed, with a preview warning. Each is its own `KXR_` document. |
| **X-D9** | Purchase routing | One Draft PO per extra, with its id pre-assigned (the same pattern as a plan release). Merging into an existing open PO is out of scope; an open PO for the same product only gives a warning (FR-005.10). |
| **X-D10** | Notifications | There is no notification module. Pending extras appear in the Home inbox, the Kitchen dashboard "needs action" list and the nav badges, through `NavBadgeService`. |
| **X-D11** | Repeat flag (FR-017.15) | The same meal and product with **3 or more approved extras in 30 days** → flagged as «اقتراح تحديث الوصفة» in the extras report and on the recipe page. |

---

## 2. Domain model (`kit` schema)

### 2.1 New: `ProductionExtras` (aggregate `ProductionExtra`)

| Column | Type | Rule |
|---|---|---|
| Id | uuid | |
| Number | text | `KXR_000001`, from a new sequence `kit.kxr_number_seq` (DocumentNumbering) |
| KitchenId | uuid | equals the order's kitchen; kitchen scope applies |
| SeasonId | uuid | stamped (`ISeasonStamped`) and needs an Active season (`SeasonGuard`) |
| PlanId | uuid? | the order's `PlanId` (null for a manual order) |
| ProductionOrderId | uuid | **required**; the order must be Draft, AwaitingPurchase, AwaitingMaterials, MaterialsRejected or Ready |
| MealId | uuid | a copy of the order's meal (it can't drift, because orders don't change meal) |
| ProductId | uuid | bare Guid into inv; must be active; fractions are checked with `ProductRef.AllowsFractions` |
| Kind | enum `ExtraKind` | `OutsideRecipe` or `RecipeIncrease`, computed at create from the meal's active recipe |
| Quantity | numeric(18,3) | > 0 |
| ReasonCategory | enum `ExtraReason` | required (X-D7) |
| ReasonText | text(500) | required, trimmed, at least 3 characters |
| Charge | enum `ExtraCharge` | Production or KitchenOverhead |
| FromKitchenQty, FromStoreQty, ToPurchaseQty | numeric | the split frozen at approval (X-D5) |
| EstimatedUnitValue, EstimatedValue | numeric? | from `IIngredientValueSource` or `IUnitCostEstimator` (null = unknown) |
| ApprovalRequired | bool | X-D2 and X-D3 |
| Status | enum `ExtraStatus` | `PendingApproval`, `Approved`, `Rejected`, `Cancelled` |
| RequestedByEmployeeId, RequestedAtUtc | | |
| DecidedByEmployeeId, DecidedAtUtc, DecisionNote | | DecisionNote is required on reject |
| MaterialRequestId | uuid? | the Extra-purpose request (when FromStoreQty > 0) |
| PurchaseOrderId | uuid? | pre-assigned (when ToPurchaseQty > 0) |
| ProductionOrderLineId | uuid? | the order line created at approval |
| xmin | | concurrency |

**Invariants (domain methods):**
- `Approve(by, now)`:
  - only from PendingApproval;
  - `by ≠ RequestedBy`, otherwise `Extra.SelfApproval`;
  - an auto-approval on submit uses the internal `ApproveWithinLimit(by)`.
- `Reject(by, note)`: only from PendingApproval, and the note is required.
- `Cancel(by, reason)`:
  - from PendingApproval;
  - from Approved only while **nothing has been issued against its request line, nothing has been received on its PO, and its order line has not been consumed** (otherwise `Extra.AlreadyInUse`).
- Every status change writes `ProductionExtraStatusHistory`, which is insert-only (the same trigger as `ProductionOrderStatusHistory`).

### 2.2 Changed tables

| Table | Change |
|---|---|
| `ProductionOrderLines` | Add `IsExtra bool default false`, `ExtraId uuid?`, `ChargeToOverhead bool default false`.<br>Extra lines are **not** created from the recipe and are never touched by "recalculate from recipe" (verify there is no such path in `UpdateServings`).<br>The `ActualQty` edit (`UpdateProductionOrderLineQuantity`) applies to them as well. |
| `ProductionConsumption` | Add `ChargeToOverhead bool default false`, copied from the line at Produce. |
| `MaterialRequestLines` | Add `ExtraId uuid?`. |
| `MaterialRequestPurpose` | Add `Extra`. **Check how the enum is stored (int or string) in KX-A0** and append the value; never renumber. The existing unique index "one live request per (plan, purpose, source PO)" must **exclude `Extra`**, so several extras can each have their own request. |
| Inventory `PurchaseOrderSource` | Add `KitchenExtra`. `KitchenPurchaseRequestedHandler` maps the `"KitchenExtra"` source string to it. |

### 2.3 New: `ProductionExtraStatusHistory`

The shape is copied from `ProductionOrderStatusHistory`: Id, ExtraId, From, To, ByEmployeeId (null when the system made the change), BySystem, Note, AtUtc. It is protected by REVOKE plus a row trigger and a no-truncate trigger.

---

## 3. Application behaviour

### 3.1 Preview: `POST /api/kitchen/extras/preview` (no write)

Input: `{ productionOrderId, productId, quantity, charge }`.

Output:
- `{ meal{id,nameAr,servings}, kind, unit, allowsFractions`
- `fromKitchen, fromStore, toPurchase` (X-D5)
- `estimatedUnitValue?, estimatedValue?, perMealImpact?` (value ÷ the **order's** servings, FR-017.2a)
- `approvalRequired, approvalReasonAr`
- `warnings[] }`: duplicate extra, open PO for the same product, product already in the recipe, unknown value.

The handler reads, in parallel and with no locks: `KitchenFreeStock`, `IKitchenStoreStockReader`, and the value source.

### 3.2 Create: `POST /api/kitchen/extras`

Input: `{ productionOrderId, productId, quantity, reasonCategory, reasonText, charge }`.

Validation, in this order: route permission → scope (404) → state (409).

1. **FluentValidation (messages written in Arabic):**
   - `reasonCategory` is not null and is a defined value: `Extra.ReasonRequired`;
   - `reasonText` is 3–500 characters after trimming: `Extra.ReasonTextRequired`;
   - quantity > 0;
   - `charge` is defined.
2. **Scope:** `EnsureKitchenWritableAsync(order.KitchenId)`.
3. **State checks:**
   - the order is open: `Extra.OrderNotOpen`;
   - the season is Active: `Season.NoActiveSeason`;
   - the product is active and fractions are valid: `Extra.FractionNotAllowed`.
4. Recompute the split and value **under the kitchen advisory lock**, the same lock Produce and Release use, then decide `ApprovalRequired`.
5. Save the extra:
   - **`Approved`** when no approval is needed. Apply §3.4 in the same transaction.
   - **`PendingApproval`** otherwise. Nothing is reserved yet; the preview figures are only stored.
6. Write the history row.

Returns `{ id, number, status }`.

### 3.3 Approve or reject: `PUT /api/kitchen/extras/{id}/approve` and `PUT /api/kitchen/extras/{id}/reject {note}`

- **Permission:** `Kitchen.Extras.Approve`.
- **Scope:** an approver holding `Kitchen.Kitchens.ViewAll` sees every kitchen; otherwise the result is 404.
- **Approve:**
  - lock the extra row and the kitchen row;
  - **recompute the split**, because stock may have moved since the request;
  - apply §3.4.
- **Reject:** the note is required. Nothing is reserved, so nothing is released.

### 3.4 Apply an approved extra (one transaction)

1. **Order line:** add a `ProductionOrderLine` with `IsExtra = true`, `ExtraId`, `PlannedQty = ActualQty = Quantity`, and `ChargeToOverhead = (Charge == KitchenOverhead)`.
2. **Store issue (FromStoreQty > 0):**
   - create a `MaterialRequest` with Purpose `Extra` and status Submitted;
   - set `NeededBy` to the order's production date, or the plan date;
   - add one line with `ExtraId`;
   - link it to the order through `ProductionOrderRequest`;
   - set the extra's `MaterialRequestId`.
3. **Purchase (ToPurchaseQty > 0):**
   - pre-assign a `PurchaseOrderId`;
   - publish `KitchenPurchaseRequested { Source:"KitchenExtra", ProductionOrderId, PlanId, MealId, Servings: null, Lines:[{ProductId, ToPurchaseQty}] }` to the outbox;
   - set the extra's `PurchaseOrderId`.
4. **Order status:**
   - if the order was **Ready** and the extra needs a store issue or a purchase, move it back to **AwaitingMaterials** or **AwaitingPurchase**, through `ChangeStatus` with a system note «مادة إضافية KXR_…»;
   - otherwise leave it, and let `ProductionReadinessService.RefreshAsync(order)` decide.
5. **Audit:** write the history row and the audit log.

### 3.5 Downstream integrations

| Flow | Change |
|---|---|
| `MaterialsIssuedToKitchenHandler` | No change. `IssuedQty` lands on the Extra request line, and the delivery and receive flow puts stock in the kitchen. **Verify** that readiness counts an Extra request as one of the order's linked requests. |
| `PurchaseOrderReceivedHandler` | When the received PO id belongs to an **extra**: create an Extra-purpose request (instead of TopUp) for the received quantity, linked to the same order. It must be idempotent, keyed on (ExtraId, PurchaseOrderId), with a unique partial index. Then refresh readiness. |
| `PurchaseOrderCancelledHandler` | When the PO belongs to an extra: clear `PurchaseOrderId` on the extra and add a history note «أمر الشراء أُلغي». The order goes to MaterialsRejected-like handling: treat it as "AwaitingMaterials with no source" and **show it on the dashboard**. The extra **is not** cancelled automatically. |
| `RejectMaterialRequest` (Inventory rejects the Extra request) | The order goes to `MaterialsRejected` (the existing behaviour). The extra stays Approved; the kitchen can re-request through the existing `ReRequestMaterials`, which must accept the `Extra` purpose, **or cancel the extra**, which also removes its order line. |
| `ProduceProductionOrder` | (a) **New guard:** if any extra on the order is `PendingApproval`, return 409 `Production.ExtrasPending` with the extra numbers.<br>(b) Extra lines are consumed by FEFO like any other line; a shortage message lists them by name.<br>(c) Copy `ChargeToOverhead` onto `ProductionConsumption`. |
| `BatchMealCostCalculator` and `GetMealCost` | Split the totals into `RecipeMaterialsCost`, `ExtrasChargedCost` and `ExtrasOverheadCost` (excluded from the totals). `UnitCost = (Recipe + ExtrasCharged + BatchMoney) / ProducedQty`. Add new nullable contract fields only, and keep the existing ones. |
| `CostVisibility` | The extras cost fields are redacted for users without `Kitchen.Costing.View` (the Cook). |
| `CancelProductionOrder` | Cancel every PendingApproval or Approved extra of the order (system cancellation with a note), together with its Extra requests that have nothing issued. Their POs follow the same rule as review finding M4. |
| `SeasonCloseCheckBuilder` | New blocker: «مواد إضافية بانتظار الاعتماد (n)». |
| `ProductionPlan` Close | New blocker: an open extra on a non-cancelled order. |
| Kitchen dashboard and `NavBadgeService` | Count of `PendingApproval` extras that the user can approve. |

### 3.6 Settings

There are two keys:
- `Kitchen.ExtraApprovalLimit` (300)
- `Kitchen.ExtraApprovalPercent` (10)

**KX-A0 finds where kitchen settings live.** The `KitchenStoreManagedFrom` setting already exists and is the pattern to follow. Add both keys there with seeding and the Settings-hub section, gated by `Kitchen.Extras.Approve` or Settings.Update.

### 3.7 Reads and reports

- `GET /api/kitchen/extras?status&kitchenId&planId&productionOrderId&mealId&from&to&page&size`: paged and scoped. The status filter defaults to "all open".
- `GET /api/kitchen/extras/{id}`: includes history, links (request, PO, order line) and the issued, received and consumed quantities.
- `GET /api/kitchen/lookups/production-meals?planId=|productionOrderId=`: the open orders of the plan as `{productionOrderId, mealId, mealNameAr, servings, status}`. **This is the "meals of the current production" list (FR-017.2a).**
- `GET /api/kitchen-reports/extras?from&to&kitchenId&mealId&sponsorId&reason&charge&export`:
  - grouped by meal, reason and charge;
  - totals of quantity and value;
  - the repeat flag (X-D11).
- R1 production report:
  - a new section `extras`, also in the CSV section list;
  - the cost section is split into recipe, extras and overhead.
- `GET /api/meals/{id}`: adds `frequentExtras[]` (X-D11).

### 3.8 Permissions: `KitchenPermissionSource` (49 → 53)

| Permission | Dangerous | Implied by | Seeded to |
|---|---|---|---|
| `Kitchen.Extras.View` | – | – | KitchenManager, Cook, FinanceManager |
| `Kitchen.Extras.Create` | – | View | KitchenManager |
| `Kitchen.Extras.Approve` | **yes** | View | FinanceManager, Admin |
| `Kitchen.Extras.Cancel` | – | View | KitchenManager |

Seed them through a **new one-time step `Seed.KitchenRolesV5`** in `KitchenRoleSeeder`. It is marker-guarded, skips missing roles, and never edits V1–V4. Update `ExpectedCount` and the stale "43" doc comments.

### 3.9 Error codes (every one in `ErrorMessages.resx` in Arabic and in `.en.resx`)

| Code | Meaning |
|---|---|
| `Extra.ReasonRequired` | No reason category chosen |
| `Extra.ReasonTextRequired` | Reason text missing or too short |
| `Extra.OrderNotOpen` | The order is not open |
| `Extra.MealNotInProduction` | The meal is not part of the current production |
| `Extra.FractionNotAllowed` | The product does not allow fractions |
| `Extra.NotPending` | Approve or reject on an extra that is not pending |
| `Extra.SelfApproval` | The approver is the requester |
| `Extra.RejectNoteRequired` | Reject without a note |
| `Extra.AlreadyInUse` | Cancel after something was issued, received or consumed |
| `Production.ExtrasPending` | Produce while the order has a pending extra |

---

## 4. API sessions (branch `kitchen-extras` from `master`, one commit each)

| # | Session | Content | Proof (against the running API and the dev database; quote the results) |
|---|---|---|---|
| **KX-A0** | **Verify and decide** | • Read CLAUDE.md and PROGRESS.md.<br>• Confirm how `MaterialRequestPurpose` and `PurchaseOrderSource` are stored.<br>• Confirm the location of the settings store, the FinanceManager role name, whether `UpdateServings` rebuilds lines, how readiness counts linked requests, and the unique index on (plan, purpose, PO).<br>• Write a findings table in PROGRESS `## KX-A0`.<br>• **Stop and show me** if any default in §1 conflicts with the code. | The findings table, with file:line for each answer. |
| **KX-A1** | **Domain and migration** | • Entities, enums, `ProductionExtraStatusHistory` with its trigger.<br>• Column changes (§2.2), sequence `kxr`, EF configurations, `xmin`.<br>• Migration `KXExtras`.<br>• Run `pg_dump` first. | • `has-pending-model-changes` is clean.<br>• `\d kit."ProductionExtras"` output.<br>• An UPDATE on the history table is refused by the trigger. |
| **KX-A2** | **Preview, create, reads, permissions** | • §3.1, §3.2 (auto-approve path), §3.7 reads and the lookup.<br>• §3.8 permissions and seeder V5, §3.9 errors, §3.6 settings.<br>• Kitchen scope on every handler. | • As KitchenManager: preview and create a 2 kg spice extra (under the limit): Approved, an order line with IsExtra, an Extra request.<br>• Create without a reason → 400 `Extra.ReasonRequired`.<br>• As Cook: create → 403.<br>• A kitchen B order as a kitchen A manager → 404. |
| **KX-A3** | **Approval flow and purchase** | • §3.3 approve and reject with SoD.<br>• §3.4 purchase part with the outbox event.<br>• Inventory `PurchaseOrderSource.KitchenExtra`.<br>• `PurchaseOrderReceivedHandler` and `PurchaseOrderCancelledHandler` (§3.5). | • 2 kg of ghee (520 EGP, 0 stock) → PendingApproval.<br>• The same user approves → 409 SelfApproval.<br>• FinanceManager approves → Draft PO with the same id (`KitchenExtra`).<br>• Receive the PO → an Extra request appears once; reset `ProcessedUtc` → no duplicate.<br>• Reject with no note → 400. |
| **KX-A4** | **Production, costing, cancellation, guards** | • §3.5 Produce guard and FEFO on extra lines.<br>• Consumption flag, cost split, `CostVisibility`.<br>• CancelProductionOrder cascade, season close and plan close blockers.<br>• Readiness moving Ready → Awaiting. | • A pending extra blocks Produce (409 with the numbers).<br>• After approval and delivery, Produce writes consumption rows for the extra lines.<br>• Meal cost shows Recipe, ExtrasCharged and Overhead, and the per-meal figure excludes overhead.<br>• A Cook's meal-cost call has the extras fields redacted.<br>• Cancel an order → its extras are Cancelled. |
| **KX-A5** | **Reports and badges** | • `/kitchen-reports/extras` with export.<br>• R1 `extras` section and CSV.<br>• `frequentExtras` on meal detail.<br>• Dashboard and NavBadge counts; global search for `KXR_`. | Three approved extras of the same product on the same meal → flagged; the report totals match a SQL sum. |
| **KX-A6** | **Close-out** | • CLAUDE.md: the extras rules, the new purpose, the source and the known-decisions entries.<br>• PROGRESS honest status, the full kproof run, a draft PR. | The proofs for scenario H, end to end. |

---

## 5. Web sessions (`association_web`, branch `kitchen-extras-web`, design v2 tokens and components)

| # | Session | Content | Proof (as the named role, through the real login) |
|---|---|---|---|
| **KX-W1** | **Data layer and the request form** | • `data/kitchen/extras.api.ts` (all §3 endpoints) and its models.<br>• A shared component `kit-extra-form` (drawer, 560 px):<br>&nbsp;&nbsp;– **a meal select** filled from `lookups/production-meals`: pre-selected when there is one meal, otherwise empty and required;<br>&nbsp;&nbsp;– a product picker (`lookups/products`) grouped «خارج الوصفة» / «زيادة على الوصفة»;<br>&nbsp;&nbsp;– a quantity field that respects `allowsFractions`;<br>&nbsp;&nbsp;– **a reason select with no default and a required text field**;<br>&nbsp;&nbsp;– the charging toggle, with defaults from X-D6;<br>&nbsp;&nbsp;– a live preview card (from kitchen, from store, to purchase, value, per-meal impact, approval needed, warnings) driven by `preview`, debounced 300 ms.<br>• Submit stays disabled, listing the missing fields, until meal, quantity, reason and text are valid. | KitchenManager: an empty submit shows the three missing fields; the 2 kg spice extra is created as Approved and shows a toast with its `KXR_` number. |
| **KX-W2** | **Where extras appear** | • Plan page (KitPlan) and order page (KitProduction): a section «مواد إضافية» with a table (number, **meal**, product, quantity, reason, from store / to purchase, value, charging, status) and the «+ طلب مادة إضافية» button.<br>• The order page passes its own order as the only meal.<br>• Order lines: extra lines carry the «إضافي» pill and reason, and their ActualQty can be edited as before.<br>• Meal-cost tab: the cost split (recipe / extras / overhead).<br>• Inventory kitchen-requests and issue drawer: an «إضافي» purpose pill with the meal and reason. | The quantities and statuses match the API after each step of scenario H. |
| **KX-W3** | **Approvals** | • `/kitchen/extras?tab=pending|all`: a list page and a detail drawer with history.<br>• Approve and reject (note required) for `Kitchen.Extras.Approve`.<br>• SelfApproval is hidden for the requester, and the API error is mapped.<br>• Home inbox and nav badge. | FinanceManager approves the ghee extra from Home, and a PO appears in Inventory; the requester sees no Approve button. |
| **KX-W4** | **Reports, settings, close-out** | • Reports hub entry «المواد الإضافية» with filters and export.<br>• R1 report section.<br>• Settings hub section for the two limits.<br>• Recipe page: the «اقتراح تحديث الوصفة» chip.<br>• Responsive check at 390, 768 and 1440 px, and the axe check.<br>• PROGRESS and a draft PR. | The full role walkthrough table, with zero 403, zero raw GUIDs and zero Latin labels. |

---

## 6. Risks

| Risk | Mitigation |
|---|---|
| Approved extras change an order that was already **Ready** | Moved back to Awaiting through `ChangeStatus`, with a visible history note; the dashboard shows why. |
| Stock moves between approval and Produce | Produce stays all-or-nothing with FEFO under the kitchen lock; the split is recomputed at approval. |
| The unique "one live request per (plan, purpose, PO)" index blocks extras | Excluded for `Extra` (KX-A1), proved in KX-A2 by two extras on one plan. |
| Outbox handler poison message | Handlers check for an existing row first and never throw for business reasons (review M5 lesson). |
| Cost figures differ between the meal-cost endpoint and R1 | Both use the one calculator; KX-A4 compares them on the same order. |
| Enum stored as int | Append only, never renumber (KX-A0 checks it). |

## 7. Out of scope

- Merging an extra into an existing open PO (X-D9).
- Notification channels (X-D10).
- A variance-reason threshold on all lines: this is gap-analysis Group 1. When that work lands, it covers extra lines automatically.
- Changing the recipe from an extra; this is only a suggestion (BR-018).
