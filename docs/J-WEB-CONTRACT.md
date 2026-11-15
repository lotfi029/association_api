# Design J - API contract for the web (branch `design-j`)

Everything below is additive unless marked **changed**. Catalog unchanged: **213** permissions.

## Codes (D-6, R3, R7)

| Lookup | Field | Format | Notes |
|---|---|---|---|
| Warehouses | `code` | `WH-0001` | **changed**: generated on create, never changed by an update. `code` in the create/update body is **obsolete - optional and ignored**. Existing typed codes are kept. |
| Units (`/api/inventory/uoms`) | `code` (appended to `UnitOfMeasureSummary`) | `UOM-0001` | generated |
| Item groups (`/api/inventory/item-groups`) | `code` (appended to `ItemGroupSummary`) | `GRP-0001` | generated |
| Item attributes (`/api/inventory/item-attributes`) | `code` (appended to `ItemAttributeSummary`) | `ATT-0001` | generated |
| Items, meals, seasons, recipe versions, documents | unchanged | `ITM-`, `MEAL_`, `SEA_`, `RCP_` … | kept generators |
| Attribute values | `code` | typed (`5K`) | unchanged - it builds variant codes |

Show every code read-only. Never send a code.

## Display order (D-7)

- `sortOrder` appended to the unit, item-group, attribute summaries (values already had it). Lists come back in order (groups:
  depth first, each parent's children by order).
- Create: `sortOrder` optional (null = max + 1 in the scope). Update: `sortOrder` optional (null = unchanged; a group moved to
  another parent takes max + 1 there). Attribute values: `sortOrder: 0` = next.
- Scopes: units and attributes global; groups per parent (roots together); values per attribute. Inactive rows keep their slot.
- Reorder (one transaction, the lookup's update permission), body `[{ "id": "…", "sortOrder": 1 }, …]` → 204:
  - `PUT /api/inventory/uoms/reorder` (Inventory.Units.Update)
  - `PUT /api/inventory/item-groups/reorder` (Inventory.Categories.Update) - every row must share one parent
  - `PUT /api/inventory/item-attributes/reorder` (Inventory.ItemAttributes.Update)
  - `PUT /api/inventory/item-attributes/{id}/values/reorder` (Inventory.ItemAttributes.Update)
- Errors: 409 `Lookup.SortOrderTaken` (args `[order, holderName]`, detail «الترتيب {0} مستخدم في {1}.»); a conflict found at
  commit returns the same title with a generic detail; 400 `Lookup.ReorderInvalid`, `Lookup.ReorderScope`.

## Units (D-8)

409 `UnitOfMeasure.NameTaken` «توجد وحدة قياس بهذا الاسم.» - names compare trimmed, inner spaces folded, case-folded.

## Lendable (D-9)

Unchanged and already present: `item.isLendable`, `ItemDetail.lendableLocked`, `PUT /api/inventory/items/{id}/lendable`
`{ isLendable, defaultLoanDays }`, list filter `?lendable=true|false`. The item page renders the lending action only for
`isLendable && can('Inventory.Lending.Manage')`; when `lendableLocked`, the switch is read-only with the reason.

## Reads

| # | Route | Gate | Shape |
|---|---|---|---|
| R1 | `GET /api/inventory/documents` | existing | unchanged |
| R2 | `GET /api/inventory/items/{id}/stock-levels` | Stock.View or Reports.View, warehouse-scoped | `[{ warehouseId, warehouseCode, warehouseNameAr, isKitchenStore, onHand, reserved, inTransit, onOrder, minimum, projected, belowMinimum }]` |
| R3 | `GET /api/inventory/reports/stock-ledger?itemId=` | existing | each row's `qtyAfter` / `valueAfter` is the balance after it |
| R4 | `GET /api/inventory/items/{id}/connections` | Products.View, warehouse-scoped | `[{ kind, count }]`, kinds `OpeningBalance, PurchaseReceipt, StockIssue, StockTransfer, StockAdjustment, PurchaseOrder, LendableUnit, Variant, ReorderLevel` |
| R5 | `GET /api/kitchen/reports/dashboard` | existing | appends `plannedServingsToday`, `distributedServingsToday` |
| R6 | `GET /api/search`, `GET /api/activity` | existing | unchanged |

## Kitchen (R5 mapping)

See PROGRESS `## J` → "KV2 mapping". K2 «أوامر الإنتاج» = production lines; «إنتاج…» = `POST /api/kitchen/production-runs`;
K3's «اعتماد وتحويل إلى أوامر إنتاج» and K5's editable production switches have no KV2 backing and are not rendered.
