# Claude Code prompt: unit attribute on variants + lendable on the create form

Paste into one fresh session opened at `D:\Freelance\Association\repos` (both `accosiation_api` and `association_web` are reachable from there).

---

You are changing the Inventory V3 item model in two repos: the API (`accosiation_api`) and the Angular client (`association_web`).

**Read first, in this order:**
1. `docs/INV3-UNIT-ATTRIBUTE-LENDABLE-PLAN.md`: the spec. Copy it there from the prompt's companion file if it isn't in the repo yet. Decisions U1–U12 and L1–L6 are binding.
2. `accosiation_api/CLAUDE.md`: the Inventory section and the module rules.
3. These files, verbatim:
   - `Inventory.Domain/Items/` (`Item.cs`, `ItemAttributes.cs`, `ItemAttributeValue.cs`, `VariantGenerator.cs`);
   - `Inventory.Application/Features/Items/` (`ItemCommands.cs`, `AttributeFeatures.cs`, `VariantFeatures.cs`);
   - `Inventory.Contracts/Items/ItemContracts.cs`;
   - `Inventory.Infrastructure/Configurations/ItemAttributeConfigurations.cs`;
   - `ItemConfiguration.cs`.
4. **Web:**
   - `features/inventory/items/item-create-dialog.ts`;
   - `items/attributes/`, `items/variants/variants-dialog.ts`, `items/page/`;
   - `@data/inventory/models/item.model`.

**Before changing anything:**
- Confirm each line of plan §0 with file:line. If any is false, **stop and say so.**
- Run `git branch --show-current` in both repos. Create branch `inv3-unit-attr` from the branch that contains Inventory V3, not blindly from `master`. Record which one.

## What you are building

1. **A unit attribute.** An attribute can be marked `IsUnit`. Its values each point to a unit of measure. When a template uses such an attribute, **each variant's stock unit comes from its unit value**, so «أرز – الضحى – كيس» and «أرز – الضحى – كرتونة» are counted in different units.
2. **Lendable on create.** `POST /api/inventory/items` accepts `isLendable` and `defaultLoanDays`. The «صنف جديد» dialog shows them, so a lending item is created in one step.

## Order

**S1: API** (one commit: `INV3-UA-1: unit attribute, per-variant stock unit, lendable on create`)
- Research first. List every read that **sums quantities across a template's variants** (U11): stock balance by template, dashboards, reports, kitchen readers. Print the list before coding.
- Domain:
  - `ItemAttribute.IsUnit`;
  - `ItemAttributeValue.UomId`;
  - `Item.CreateVariant(..., Guid stockUomId)`;
  - `VariantValue`/`VariantCombo` carry `UomId`. Keep `VariantGenerator` pure.
- One migration, `INV3_UnitAttribute`:
  - `IsUnit bool NOT NULL DEFAULT false`;
  - `UomId uuid NULL` with an FK to `UnitsOfMeasure` (Restrict);
  - filtered unique index `UX_ItemAttributeValues_AttributeId_UomId WHERE "UomId" IS NOT NULL`.
- Contracts: exactly as in plan §2. Every new field is optional or defaulted.
- Handlers: U2–U5, U7, U8, U10, L1–L5, plus the fixes for every U11 read.
- The six new error codes, each in **both** `ErrorMessages.resx` and `ErrorMessages.en.resx` (Arabic text in the default file).

**S2: web** (one commit: `INV3-UA-2: unit attribute UI, unit column in variant preview, lendable on create`)
- Attributes tab:
  - the «سمة وحدة قياس» checkbox, disabled once the attribute has values;
  - a unit picker on unit values, prefilling `Value` from the unit name;
  - the unit shown in the values list.
- Create dialog:
  - unit attributes marked in the check-list;
  - an inline error for two unit attributes;
  - the U6 hint under the stock unit;
  - «صنف إعارة» + «مدة الإعارة الافتراضية (يوم)», default 30, required when checked.
- Variants dialog: a «الوحدة» column in the preview.
- Item page: a variant shows its own unit.
- Arabic labels for the new error codes wherever the repo maps API errors.

**S3: docs** (one commit: `INV3-UA-3: CLAUDE.md and PROGRESS`)
- `CLAUDE.md` Inventory section: U1–U12, L1–L6, the new codes.
- `PROGRESS.md`: a `## INV3-UA` entry with the proof table.

## Proofs (live; quote the request, response and `psql` output in PROGRESS.md)

Use tagged proof data created through the API. Never delete existing data.

1. The migration applies cleanly on the dev DB. `\d inv."ItemAttributeValues"` shows `UomId` and the filtered index.
2. Create attribute «العبوة» (`isUnit:true`) with values كيس / كرتونة (each with its unit), and a Brand attribute with 2 values.
3. Create template «أرز» with Brand + العبوة. Preview returns 4 rows, each with `stockUomNameAr`. Create the variants, then run `SELECT "Code","StockUomId" FROM inv."Items" WHERE "VariantOfId" = '<id>'`: two different units.
4. Change the template's own stock unit. The variants' `StockUomId` are unchanged (U7).
5. Each new error code, triggered once by curl:
   - `KindLocked`, `UomRequired`, `UomNotAllowed`, `UomDuplicate`;
   - `UomLocked`: edit the unit of a value a variant uses;
   - `UnitAttributeDuplicate`.
6. `POST /items` with `isLendable:true, defaultLoanDays:14` → a single row with `IsLendable = true`, `DefaultLoanDays = 14`.
7. The same with a fractional stock unit → `Item.LendableNeedsWholeUnit`, with no row written.
8. A lendable template + a unit value whose unit allows fractions → variant creation rejected and zero variant rows written (count before and after). Turning lending on for a template with such a variant is rejected too.
9. Each U11 read, before and after, showing it no longer sums different units.
10. Web: the full flow from proofs 2–6 done in the UI. Screenshots at 390 / 768 / 1440 of the attributes value form, the create dialog with lending, and the variants preview. No horizontal page scroll.

## Gates (after every session that touches the repo)

- **API:**
  - `dotnet build -warnaserror`;
  - `dotnet format --verify-no-changes`;
  - AMS0001/AMS0002 clean. No new `#pragma warning disable AMS0002` unless it is enumerated and justified in `CLAUDE.md`;
  - `has-pending-model-changes` clean for every context;
  - resx coverage, 0 missing codes in either file;
  - the existing test suite green.
- **Web:** `ng build`, `ng lint`, and the existing specs green. Extend `item-rules.spec.ts` if the new form rules live in `item-rules.ts`.

## Rules

- **Don't make `Items.StockUomId` nullable** (U6). Don't touch `ItemUoms` copying, cross-variant conversions, or editing a template's attribute list (U12). Write those under «Not done» in PROGRESS.
- Variants still take lending from the template. `SetItemLendable` on a variant is still `Variant.LendableFromTemplate`.
- No new permissions. Existing gates cover every route.
- When something is unclear, take the most conservative option and record it under «Decisions taken». Stop only if the database or the API won't start after 3 retries.
- **No push, no merge.**

**Final summary:** the three commits per repo, the branch each came from, the U11 list with what changed, the proof table, the gates, and «Decisions taken».
