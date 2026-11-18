# Plan: unit attribute on variants + lendable on the create form

**Scope:** Inventory V3, API (`accosiation_api`) and web (`association_web`).
**Two changes:**
1. **Unit attribute.** A variant can have its own stock unit, picked through an attribute whose values are units of measure.
2. **Lendable on create.** The «صنف جديد» form can create a lending item directly, with no second step.

---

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
| **U1** | `ItemAttributes` gets **`IsUnit bool NOT NULL DEFAULT false`**. A unit attribute is an ordinary attribute in every other way (code, name, sort order, active flag). |
| **U2** | `ItemAttributeValues` gets **`UomId uuid NULL`**, FK → `UnitsOfMeasure` (`Restrict`), plus a filtered unique index `(AttributeId, UomId) WHERE "UomId" IS NOT NULL`. A value of a unit attribute **must** have a `UomId`; a value of any other attribute **must not**. The rule spans two tables, so it is enforced in the handlers (no SQL CHECK). |
| **U3** | `IsUnit` can only change while the attribute has **no values** (`ItemAttribute.KindLocked`). |
| **U4** | A template may name **at most one** unit attribute (`Item.UnitAttributeDuplicate`). The 5-attribute limit is unchanged. |
| **U5** | **A variant's stock unit = its unit value's `UomId`** when the template has a unit attribute; otherwise the template's `StockUomId`, as today. `Item.CreateVariant` takes the stock unit as a parameter, so the domain doesn't need to know about attributes. |
| **U6** | The template keeps its `StockUomId` (still `NOT NULL`). When the template has a unit attribute, that unit is only the **default shown on the template** and is never copied. The create form says so in a hint. Making the column nullable is out of scope: every stock query reads it. |
| **U7** | **The unit cascade stops for unit-attribute templates.** Changing a unit-attribute template's own unit touches only the template row: no variant lock check, no cascade. A variant's unit is fixed by its key, so it can't be changed directly (still `Variant.TemplateRequired`). |
| **U8** | A value's `UomId` is **locked once any variant uses the value** (`AttributeValue.UomLocked`), mirroring `AttributeValue.CodeLocked`. Before that it can change. Deactivating a value stays allowed. |
| **U9** | The variant code and name are unchanged in shape: the unit value's `Code` and `Value` go in like any other value (`RICE-DOHA-BAG`, «أرز – الضحى – كيس»). |
| **U10** | **Preview shows each row's unit.** `VariantPreviewRow` gains `StockUomId` and `StockUomNameAr`, so the user sees «كيس» or «كرتونة» before saving. |
| **U11** | **Totals across a template.** Any read that **sums quantities across a template's variants** (stock balance grouped by template, dashboards, reports) must stop summing when the variants' units differ. It should show per-unit lines instead, or no total. Claude Code lists every such read in session 1 and fixes each one. If there are none, it says so. |
| **U12** | **Not in scope:** conversions between variants (e.g. «كرتونة الضحى = 10 كيس الضحى»), copying `ItemUoms` from template to variants, or editing a template's attribute list after creation. These are separate, known gaps. |

### Lendable on create

| # | Decision |
|---|---|
| **L1** | `CreateItemCommand` gains **`bool IsLendable = false`** and **`int? DefaultLoanDays = null`**. Validation is the same as `SetItemLendableValidator`: days are required when lendable, between 1 and 3650, and must be null when not lendable. |
| **L2** | It is allowed for a **plain item or a template**. Variants keep inheriting the flag from the template at creation (D16, unchanged). |
| **L3** | **The whole-unit rule applies at create.** For a plain item, or a template without a unit attribute, the stock unit must not allow fractions (`Item.LendableNeedsWholeUnit`). For a template with a unit attribute, the template's own default unit is checked, and **each variant's unit is checked when the variants are created** (L4). |
| **L4** | `CreateVariantsHandler`: if the template is lendable, any combination whose stock unit allows fractions is rejected with `Item.LendableNeedsWholeUnit`, and the whole batch is rolled back. `SetItemLendableHandler`, when turning lending **on** for a template, checks the units of **all its variants**, not only the template's. |
| **L5** | The domain sets lending in the same transaction: call `item.SetLendable(...)` right after `CreatePlain`/`CreateTemplate`, before `SaveChangesAsync`. A new item has no ledger rows, so there is no lock check. |
| **L6** | **Web:** the create dialog gets a «صنف إعارة» checkbox and, when it's checked, «مدة الإعارة الافتراضية (يوم)», default 30. The item-page lending toggle stays for later changes. |

### Errors (new codes, an entry in **both** `.resx` files)

| Code | Kind | When |
|---|---|---|
| `ItemAttribute.KindLocked` | 409 | Changing `IsUnit` on an attribute that has values |
| `AttributeValue.UomRequired` | 400 | A value of a unit attribute without `UomId` |
| `AttributeValue.UomNotAllowed` | 400 | A value of a non-unit attribute with `UomId` |
| `AttributeValue.UomDuplicate` | 409 | The same unit twice in one attribute |
| `AttributeValue.UomLocked` | 409 | Changing `UomId` of a value that variants use |
| `Item.UnitAttributeDuplicate` | 400 | A template naming two unit attributes |

An inactive or unknown unit reuses `ItemErrors.UomNotFound`. No new permissions.

---

## 2. Changes

### API: domain
- `ItemAttribute`: `IsUnit` property; `Create(code, nameAr, isUnit)`; `SetUnit(bool)`. The handler checks for values first.
- `ItemAttributeValue`: `UomId` (`Guid?`); `Create(..., Guid? uomId)`; `SetUom(Guid?)`.
- `Item.CreateVariant(template, code, nameAr, variantKey, Guid stockUomId)`: the stock unit comes from the caller. `Validate` still rejects `Guid.Empty`.
- `VariantValue` record gains `Guid? UomId`. `VariantCombo` gains `Guid? UomId`: the unit value's unit, or null. `VariantGenerator` stays pure.

### API: persistence
- One migration, `INV3_UnitAttribute`: add `ItemAttributes.IsUnit`; add `ItemAttributeValues.UomId` with its FK; add the filtered unique index `UX_ItemAttributeValues_AttributeId_UomId`. Existing rows get `IsUnit = false` and `UomId = null`.
- `has-pending-model-changes` must be clean after it.

### API: contracts
- `ItemAttributeSummary` + `bool IsUnit`. `ItemAttributeValueItem` + `Guid? UomId`, `string? UomNameAr`.
- `CreateItemAttributeCommand(..., bool IsUnit = false)`. `UpdateItemAttributeCommand(..., bool? IsUnit = null)`, where null means unchanged.
- `AddAttributeValueCommand(..., Guid? UomId = null)`. `UpdateAttributeValueCommand(..., Guid? UomId = null)`.
- `ItemAttributeRef` + `bool IsUnit`.
- `VariantPreviewRow` + `Guid StockUomId`, `string StockUomNameAr`.
- `CreateItemCommand(..., bool IsLendable = false, int? DefaultLoanDays = null)`.

All additions are optional or defaulted, so existing callers keep compiling.

### API: handlers
- **Attributes** (`AttributeFeatures.cs`): implement U2, U3 and U8 with the new errors. Check that the unit is active (`UomNotFound`).
- **Create item:** implement U4 and L1–L3, L5.
- **Update item:** implement U7. If the template has a unit attribute, skip the variant lock, the open-work check and the cascade.
- **Preview / create variants** (`VariantFeatures.cs`): pass each combination's unit (U5, U10). L4 rejects fractional units for lendable templates.
- **Set lendable:** L4 checks all variant units when turning lending on.
- **U11:** fix every cross-variant sum found in session 1.

### Web
- **Attributes tab** (`items/attributes/`):
  - the attribute form gets a «سمة وحدة قياس» checkbox, disabled once the attribute has values, with a tooltip saying why;
  - a unit attribute's value form gets a unit picker (active units) and prefills `Value` from the unit's name;
  - the values list shows the unit.
- **Create dialog** (`item-create-dialog.ts`):
  - the template attribute check-list marks unit attributes;
  - picking two unit attributes shows an inline error;
  - when a unit attribute is picked, the stock unit label shows the U6 hint («الوحدة الافتراضية للقالب — كل متغير يأخذ وحدته من سمة الوحدة»);
  - L6: the lending checkbox and loan days.
- **Variants dialog** (`variants/variants-dialog.ts`): the preview table gets a «الوحدة» column (U10).
- **Item page:** a variant shows its own unit (already true if it reads `StockUomId`; verify).
- **Models** (`@data/inventory/models/item.model`): add the new fields; every Arabic error label in `util/enum-labels.ts` or the error map, as the repo does it.

---

## 3. Sessions (one Claude Code session, three commits)

| # | Content | Exit (prove by trying the forbidden thing; quote the output) |
|---|---|---|
| **S1** | API: research (confirm §0 with file:line; list U11 reads), domain, migration, contracts, handlers, resx. | (a) Migration applies on the dev DB; `\d inv."ItemAttributeValues"` shows `UomId` and the filtered index. (b) A unit attribute «العبوة» with values كيس / كرتونة; template «أرز» with Brand + العبوة; preview shows 4 rows with their units; create → `SELECT "Code","StockUomId" FROM inv."Items" WHERE "VariantOfId" = …` shows two different units. (c) Each new error code returned once by curl. (d) Changing the template's unit doesn't touch the variants. (e) `POST /items` with `isLendable:true, defaultLoanDays:14` → one row with `IsLendable = true`; with a fractional unit → `Item.LendableNeedsWholeUnit`; lendable template + a fractional unit value → variant creation rejected, zero rows written. (f) Each U11 read fixed and shown. |
| **S2** | Web: attributes tab, create dialog, variants dialog, item page. | In the browser (or the repo's e2e/proof harness): create the unit attribute and values; create a lendable template from one form; preview shows units; variants are created with the right units; lending is visible on the item page with no second step. Screenshots at 390 / 768 / 1440 for the three dialogs. No horizontal page scroll. |
| **S3** | Docs and gates. | `CLAUDE.md` Inventory section updated with U1–U12 and L1–L6. `PROGRESS.md` entry. Both repos' gates green (below). |

### Gates (both repos)
- **API:**
  - `dotnet build -warnaserror`;
  - `dotnet format --verify-no-changes`;
  - AMS0001/AMS0002 clean, with no new pragma unless justified in `CLAUDE.md`;
  - `has-pending-model-changes` clean for every context;
  - resx coverage, 0 missing codes in both files;
  - the existing test suite green.
- **Web:** `ng build`, `ng lint`, and the existing unit specs (`item-rules.spec.ts` and the rest) green. Extend `item-rules` if the new form rules live there.
- **No push, no merge.** The user reviews first.

---

## 4. Risks

| Risk | Handling |
|---|---|
| Reports quietly summing kg with cartons | U11 is a research step with its own exit proof, not a side note. |
| A template unit change cascading into unit-attribute variants | U7, proved in S1 (d). |
| A lendable template getting a fractional-unit variant | L4, checked at variant creation and when lending is switched on. Proved in S1 (e). |
| A value's unit edited after variants used it | U8 lock, proved by its error code. |
| The current V3 branch not yet merged | Branch from the branch that has V3 (check with `git branch --show-current` and `git log`), not blindly from `master`. |
