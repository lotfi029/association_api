# Plan: unit attribute on variants + lendable on the create form

**Scope:** Inventory V3, API (`association_api`) and web (`association_web`).
**Two changes:**
1. **Unit attribute.** A variant can have its own stock unit, picked through an attribute whose values are units of measure.
2. **Lendable on create.** The «صنف جديد» form can create a lending item directly, with no second step.

Owner review of the execution plan: notes N1–N6 (recorded in PROGRESS `## INV3-UA`).

## 0. What the code does today (verified 2026-11-16)

| Fact | Where |
|---|---|
| A variant copies the template's `StockUomId` at creation | `Item.CreateVariant` (`Inventory.Domain/Items/Item.cs`) |
| Changing the template's unit re-writes it on every variant, locked once any of them moved (`Item.UomLocked`) or has open work (`Item.UomOpenWork`) | `UpdateItemHandler` (`Features/Items/ItemCommands.cs` ≈ l.119–160) |
| A variant can't change its own group or unit (`Variant.TemplateRequired`) | same handler, l.109 |
| Attribute values are text + code only; there is no link to a unit | `ItemAttributeValue`, `ItemAttributeValueConfiguration` |
| `CreateItemCommand` has no lending fields; lending is set later with `SetItemLendableCommand` | `ItemContracts.cs`, `SetItemLendableHandler` |
| A lending item's stock unit must not allow fractions (`Item.LendableNeedsWholeUnit`); variants take lending from the template (`Variant.LendableFromTemplate`) | `SetItemLendableHandler`, `Item.CreateVariant` |
| Web: one create form, `item-create-dialog.ts`; lending is toggled on the item page (`items/page/item-lending.ts`) | `association_web/src/app/features/inventory/items/` |

---

## 1. Decisions

### Unit attribute

| # | Decision |
|---|---|
| **U1** | `ItemAttributes.IsUnit bool NOT NULL DEFAULT false`. Otherwise an ordinary attribute. |
| **U2** | `ItemAttributeValues.UomId uuid NULL`, FK → `UnitsOfMeasure` (Restrict), filtered unique `(AttributeId, UomId) WHERE "UomId" IS NOT NULL`. A unit attribute's value must have one; any other value must not (handlers). |
| **U3** | `IsUnit` changes only while the attribute has no values (`ItemAttribute.KindLocked`). |
| **U4** | A template names at most one unit attribute (`Item.UnitAttributeDuplicate`). |
| **U5** | A variant's stock unit = its unit value's `UomId` when the template has a unit attribute, else the template's. `Item.CreateVariant` takes the unit as a parameter. |
| **U6** | The template keeps a `NOT NULL` `StockUomId`; with a unit attribute it is only the template's default, never copied. |
| **U7** | Changing a unit-attribute template's own unit touches the template row only (no variant lock, no open-work check, no cascade). |
| **U8** | A value's `UomId` is locked once a variant uses it (`AttributeValue.UomLocked`). |
| **U9** | Variant code and name unchanged in shape (`RICE-DOHA-BAG`, «أرز – الضحى – كيس»). |
| **U10** | `VariantPreviewRow` gains `StockUomId`, `StockUomNameAr`. |
| **U11** | No read sums quantities across a template's variants of different units: per-unit lines, or no total. |
| **U12** | Not in scope: conversions between variants, copying `ItemUoms` to variants, editing a template's attribute list. |

### Lendable on create

| # | Decision |
|---|---|
| **L1** | `CreateItemCommand` + `IsLendable = false`, `DefaultLoanDays = null`; validation as `SetItemLendableValidator` (required 1..3650 when lendable, null otherwise). |
| **L2** | Plain item or template; variants inherit at creation (D16). |
| **L3** | The whole-unit rule at create (`Item.LendableNeedsWholeUnit`); a unit-attribute template's own default unit is checked, each variant's unit at variant creation. |
| **L4** | `CreateVariants`: a lendable template refuses a combination whose unit takes fractions, whole batch rolled back. `SetItemLendable` on a template checks all its variants' units. |
| **L5** | Lending is set in the create transaction (`SetLendable` before the save). |
| **L6** | Web: «صنف إعارة» + «مدة الإعارة الافتراضية (يوم)» (default 30) in the create dialog. |

### Errors (both resx files)

| Code | Kind | When |
|---|---|---|
| `ItemAttribute.KindLocked` | 409 | `IsUnit` change on an attribute with values |
| `AttributeValue.UomRequired` | 400 | unit attribute value without `UomId` |
| `AttributeValue.UomNotAllowed` | 400 | non-unit attribute value with `UomId` |
| `AttributeValue.UomDuplicate` | 409 | same unit twice in one attribute |
| `AttributeValue.UomLocked` | 409 | `UomId` change on a value variants use |
| `Item.UnitAttributeDuplicate` | 400 | a template naming two unit attributes |

An inactive or unknown unit reuses `Item.UomNotFound`. No new permissions.
