# Claude Code prompt — Inventory V3

Paste this into Claude Code from the repo root `D:\Freelance\Association\repos\accosiation_api`.
Put `INVENTORY-V3-PLAN.md` in `docs\` first.

---

You are rebuilding the Inventory module of `Ams.Modular` according to `docs/INVENTORY-V3-PLAN.md`. Read the whole plan, `CLAUDE.md`, and the current `src/Modules/Inventory` before writing code. The plan is approved. Its §3 decisions D1–D11 are final unless I change them.

## Ground rules

- **Branch:** `inv-v3`. One commit per phase (P0…P6), message `INV3-P<n>: <summary>`. Don't push or merge.
- **Current `inv` data is disposable.** Don't write data migrations for it. **Do not squash or delete the old Inventory migrations.** Add a forward migration (D7), because `InitialSup` and `InitialBen` depend on the old history.
- **Architecture follows the existing modules:**
  - `SharedKernel.Entity` aggregates;
  - one `IEntityTypeConfiguration` per entity;
  - `xmin` on mutable tables;
  - bare `Guid` (no FK) for anything in another schema;
  - endpoints gated by `RequirePermission`, with warehouse scope via `ApplyWarehouseScope` / `EnsureWarehouseInScopeAsync` (NotFound, never Forbidden).
  - Keep analyzers AMS0001 and AMS0002 green.
- **Permission strings are never renamed.** Obsolete ones get `[Obsolete]` and leave the role seeds. New ones go through the registry. Update the counts in `CLAUDE.md`.
- **Contracts used by other modules keep their shape:** `IProductDirectory`, `IKitchenStoreStockReader`, `IKitchenCostingReaders`, `IWarehouseDirectory`, `IWarehouseContext`, `ILendingDirectory`, and the Kitchen and Beneficiaries handlers and probes. If a shape *must* change, stop and ask me.
- **Every exit proof is run, not asserted.** Quote the command and its output in `PROGRESS.md`, using psql, curl/http files or tests.
- `dotnet build`, the tests and `dotnet format --verify-no-changes` must be green at the end of every phase.
- Every new error code gets a resx entry (ar + en).

## Phases

**P0 — Research only, no code.**
1. Grep **all** modules for consumers of `Inventory.Contracts` and for `ProductId`, `BatchId`, `ProductBatch`, `ContributionKind`, `StockEntry`, `StockCount`, `UnitValue`, `ExpiryDate`, `DistributionSource`.
2. Write the call sites (file:line plus one line each on what it does) to `PROGRESS.md`.
3. Save JSON samples of every cross-module contract call into `docs/inv3-baseline/`.
4. **Stop and ask me** if any other module writes Inventory data, or if Sponsorship or Finance depend on batches or donor-restricted stock.

**P1 — Masters (plan §1.1, §2.1–§2.3).**
- Build ItemGroups, UnitsOfMeasure, UomConversions, ItemUoms, ItemAttributes and values, Items (template / variant / plain), ItemTemplateAttributes, ItemVariantAttributes and ItemReorderLevels.
- Add CRUD endpoints under `/api/inventory/items`, `/item-groups`, `/uoms`, `/uom-conversions`, `/item-attributes`, plus `POST /api/inventory/items/{templateId}/variants/generate`.
- Write one `UomResolver` (item UoM → global → reverse → `Uom.NoConversion`) as a pure class with unit tests.
- **Exit:** the 4-variant rice example, duplicate combination 409, template-on-document 400, and conversion tests for Box→Piece, kg→g and g→kg.

**P2 — Engine (§2.4).**
- Build `StockBalances`, `StockLedgerEntries` (immutability trigger + `REVOKE UPDATE, DELETE`) and `StockPoster`, with moving average and reversal.
- Lock balance rows in a fixed order.
- **Exit:**
  - two concurrent issues of the last unit, exactly one succeeds;
  - `UPDATE inv."StockLedgerEntries"` raises an error;
  - a worked moving-average example matches to 4 decimals;
  - cancelling restores both qty and value.

**P3 — Documents (§1.3, §2.5).**
- Build `StockDocuments` + `StockDocumentItems` for OB, PR, SI, ST and SA: Draft → Submitted → Cancelled, amend, returns (`IsReturn` + `ReturnAgainstId`, capped), the transfer two-step only when `RequireReceiving`, and SA approval above the threshold.
- Add merged `Attachments` and number series `OB/PR/SI/ST/SA`.
- Add `/api/inventory/{opening-balances, purchase-receipts, stock-issues, stock-transfers, stock-adjustments}`.
- **Exit:** each type end to end with ledger and balance shown in psql, plus each rejection path (negative stock, over-return, template item, missing party).

**P4 — Integrations (§1.4).**
- **Kitchen:** request → SI Kitchen, material-return handler → SI return, purchase-request handler → PO, store stock reader, costing on `ValuationRate`.
- **POs:** UoM per line, kitchen columns become `ExternalRef*`, PR receives against PO.
- **Lending and retirement:** drop `BatchId` and `SourceReceiptId`, units created from lendable PR lines, `LendingAttachments` merged into `Attachments`.
- **Other:** Beneficiaries probes, and the new `IGoodsContributionReader` (§2.6).
- **Exit:** every P0 baseline contract returns the same shape, and the kitchen and lending flows run end to end.

**P5 — Reports, jobs, settings, permissions.**
- Reports: Stock Ledger, Stock Balance (template and group roll-up, as-of date), issues by family, receipts by supplier/donor, low stock, dashboard.
- Delete `ExpiryAlertJob`, the `ExpiryWarningDays` setting and the expiry reports.
- Obsolete the batch, contribution-kind and expiry permissions, and add the attribute permissions.

**P6 — Drop and verify.**
- Add the forward migration that drops `ProductBatches`, `Stock`, `StockTransactions`, `StockEntries`, `StockEntryItems`, `StockCounts`, `StockCountItems`, `ContributionKinds`, `LendingAttachments` and the renamed old masters.
- Run a fresh database in the scratch db `ams_modular_fresh`, applying all contexts in `ModuleDependencyOrder.SchemaOrder`.
- Check that `\dt inv.*` matches plan §2.1 exactly, and that a grep for `Batch|Expiry|ContributionKind|StockEntry|StockCount` in `src/` is empty apart from obsolete permission constants.
- Update `CLAUDE.md` (module description, tables, decisions D1–D11, permission counts, costing change).

## Before you start

Reply with:
- your P0 findings;
- any contract shape you think must change;
- any conflict between the plan and the code.

**Wait for my "go"** before P1.
