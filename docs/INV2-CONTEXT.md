# INV2 context — what this run has LEARNED (keep < 400 lines; history goes to PROGRESS)

Re-read order after a compaction / before each phase: `docs/INV2-RUN-STATE.md` → this file → the phase in
`docs/INVENTORY-SIMPLIFY-PLAN.md` §3 and `docs/INV2-RUN-PLAN.md` → the last PROGRESS `## INV2-*` entry.

## 1. Environment (cloud container)
- Repos: `/home/user/association_api`, `/home/user/association_web`; branch `claude/festive-mayer-tn3amq` in both
  (D-RUN-1). Backups/logs/dumps: `/home/user/backups/` (never in a repo).
- Every shell: `. $HOME/.inv2-env` (PATH for `~/.dotnet`, `~/.dotnet/tools`; derives a policy-valid
  `AMS_TEST_PASSWORD` by appending `7` — the env value has no digit (D-RUN-4); sources `$HOME/.ams-env`).
- Bring-up: `scripts/cloud-setup.sh` (needs `dotnet tool restore` first — local `dotnet-ef` manifest, root
  `dotnet-tools.json`), `cloud-seed-users.sh`, `cloud-kproof-data.sh`. API :5280, log `/root/ams-api.log`, pid
  `/root/ams-api.pid`. Postgres 17 in docker container `ams-modular-postgres` on :5544, db `ams_modular`,
  `postgres/postgres` (throwaway dev value). Host `pg_dump` is v16 → dump/restore through the container:
  `docker exec ams-modular-postgres pg_dump -Fc -U postgres ams_modular > file` (and `pg_restore` with `-i`).
- Proof runner: `scripts/kproof/proofs/run.mjs [runner...]`; needs `AMS_KPROOF_CONFIRM=ams_modular`. Shared helpers
  `lib.mjs` (`fixture()`, `api`, `sql`, `sql1`, `waitFor`, `today`, `dayOffset`, `familyHead`, `suite`).
  Lending helpers `tools/proofs/lending/{lrlib,upload}.mjs` (`uploadPledge` needed before a handover).
- Baseline: `scripts/inv2/baseline.sh <db> <out>`; verify: `scripts/inv2/verify.sh <db> <baseline>` (+ `verify.sql`).
  S0 baseline `/home/user/backups/inv2-baseline-S0.txt`; S0 dump `/home/user/backups/inv2-S0-20261106-2213.dump`.

## 2. Architecture facts (file:line)
- Module layout `src/Modules/Inventory/Inventory.{Domain,Contracts,Application,Infrastructure}`. Features
  `Inventory.Application/Features/<Noun>/<Verb>.cs` (validator + handler in one file). Commands/queries live in
  `Inventory.Contracts`. Endpoints `Inventory.Infrastructure/Endpoints/*Endpoints.cs` (`IEndpoint.MapEndpoint`).
- DbContext `Inventory.Infrastructure/InventoryDbContext.cs:41-95` (old document sets :56-77). Configurations in
  `Inventory.Infrastructure/Configurations`. Migrations `Inventory.Infrastructure/Persistence/Migrations` (last
  `20261106100535_LRFix1Opening`). New migration: `dotnet ef migrations add <Name> --context InventoryDbContext
  --project src/Modules/Inventory/Inventory.Infrastructure --startup-project src/Api -o Persistence/Migrations`
  (design-time factory hard-codes the dev connection string — INV-FIX-7a/R5). Apply on dev: `cloud-setup.sh` step c
  (idempotent script per context, `psql -v ON_ERROR_STOP=1`).
- Production migrations (A4c): `deploy/migrate/run.sh` applies `sql/NN-<Context>.sql` (built by
  `deploy/migrate/build-scripts.sh`, idempotent EF scripts with START TRANSACTION/COMMIT stripped) with
  `psql -v ON_ERROR_STOP=1 --single-transaction`, ONE transaction per context, as the **POSTGRES_USER superuser**
  (`deploy/compose.prod.yml:12-15`) — the same role that created and owns `inv."StockTransactions"`. The API runs
  as `ams_app` (owns nothing; ledgers SELECT/INSERT only, `deploy/migrate/99-grants.sql`). So a migration may
  `ALTER TABLE … DISABLE TRIGGER` (owner) and a failing statement rolls back the whole Inventory script.
- Numbering `Inventory.Infrastructure/DocumentNumbering.cs:26` `NextAsync(db, sequence, prefix, width)` →
  `"{prefix}_{n padded}"` (underscore separator).
- Stock engine `Inventory.Infrastructure/StockEngine.cs`: `TryDecrementAsync` :40 (conditional), `IncrementAsync` :62
  (upsert), `TryApplyCountAsync` :92 (compare-and-set). Ledger `StockTransactionWriter.cs`: `Record` :28,
  `Reverse` :45 (copies SourceDocumentType of the original). Both are AMS0002 non-handler pragmas.
- Scope `Inventory.Infrastructure/Access/WarehouseScopeGuard.cs`: `EnsureWarehouseInScopeAsync` :33,
  `EnsureWarehouseWritableAsync` :45/:60 (the overload with an inventory permission = RV3 INV-F3),
  `ManagedFromAsync` :106. List scope `Access/WarehouseScopeExtensions.cs` (per-entity overloads).
- Permissions `Inventory.Contracts/InventoryPermissions.cs`; source `Access/InventoryPermissionSource.cs:32`
  `ExpectedCount => 60`. Catalog total 208 (`scripts/kproof/proofs/lib.mjs` `EXPECTED_CATALOG`).
- Outbox: `db.Outbox().Enqueue(new X(...))` in the handler's transaction (e.g. `ConfirmStockReceipt.cs:154`).
- File storage: `IFileStorage.WriteTempAsync(module, entity, id, ext, bytes)` (BuildingBlocks.Web.Files);
  distribution proofs in `Features/Distribution/DistributionProof.cs`.
- Settings keys `Inventory.Domain/SettingKeys.cs`; reader `InventorySettingsReader`.

## 3. Touchpoints summary (full list: `docs/INV2-TOUCHPOINTS.md`)
- Old item ids: no reference outside Inventory (A6 confirmed). Header ids crossing modules: Finance
  `FinancialTransaction.SourceReceiptId` + `VendorReceiptConfirmed/Cancelled.ReceiptId`; Kitchen
  `KitchenDelivery.SourceIssueId/Number` + `MaterialsIssuedToKitchen`; Kitchen receipt refs (`DocumentRef`,
  `PurchaseOrderReceiptRef`, `SeasonReceiptRef`). P1: keep the names, fill with the entry id/number.
- `SourceDocumentType` values written: `StockReceipt`, `Distribution`, `StockReturn`, `StockTransfer`,
  `StockAdjustment`, `KitchenIssue`, `KitchenReturnReceipt` (old); `Lending`, `LendingReturn`, `LendableUnitFound`,
  `RetirementRequest` stay. Readers by literal: `InventoryDiscoverySources.cs:113-118,160-170`,
  `WarehouseScopeExtensions.cs:235`, `KitchenStoreStockReader.cs:126`, report pass-through
  (`MovementReports.cs:93`, `StockReports.cs:196`), Kitchen `ProductionReportBuilder.cs:235`, `KitchenCsvLabels.cs:81`.
- ContributionKinds (D8/P3): Inventory only (receipt validation + `StockReceived.ContributionKindId`); Finance does not
  read it.
- Settings read-map (P7): unread at runtime today: `Inventory.DefaultWarehouseId`, `Inventory.TransactionRetentionYears`
  (seed + update validator only). Old-document-only readers: `RequireDistributionProof` (ConfirmDistribution:112,
  GetDistributions:81) and `AdjustmentApprovalThreshold` (ConfirmAdjustment:86) — both move to the new model, so no
  key becomes unread after S6 except the two already unread (kept: removing them is not required by INV2 — P7).

## 4. Old handlers (parity targets; read with `git show master:<path>`)
Base `src/Modules/Inventory/Inventory.Application/Features/`:
Receiving/{CreateStockReceipt,UpdateStockReceiptHeader,StockReceiptItems,ConfirmStockReceipt,CancelStockReceipt,VendorReceiptEvents}.cs ·
Distribution/{CreateDistribution,UpdateDistributionHeader,AddDistributionItem,RemoveDistributionItem,ConfirmDistribution,CancelDistribution,DistributionProof,DistributionReallocator,DistributionSourceFilter,DistributionSourceRules}.cs ·
Returns/{CreateReturn,ReturnItems,ConfirmReturn,CancelReturn}.cs · Transfers/{CreateTransfer,TransferItems,DispatchTransfer,ReceiveTransfer,CancelTransfer}.cs ·
Adjustments/{CreateAdjustment,AdjustmentItems,ConfirmAdjustment,CancelAdjustment}.cs ·
KitchenIssues/{CreateKitchenIssue,AddKitchenIssueItem,RemoveKitchenIssueItem,ConfirmKitchenIssue,CancelKitchenIssue}.cs ·
KitchenReturns/ReceiveKitchenReturnReceipt.cs · Documents/GetInventoryDocuments.cs.
Infrastructure: `IntegrationEvents/MaterialsReturnedFromKitchenHandler.cs`, `ReturnableBatchResolver.cs`, `BatchResolver.cs`.

## 5. Ported gates (old → new; checklist docs/INV2-GATES.md)
- Receipt create/items/confirm → `StockEntryRules.CheckHeaderAsync` (Donation/Purchase: supplier, vendor rule, PO match)
  + `CheckLinesAsync` (QuantityRules, LendableReceiptLines, tracked expiry path, reserved number) + `StockEntrySubmitter.
  ReceiveIntoStockAsync` (kind routes, FOR SHARE products, batch create/match, units, StockReceived, PO ±, VendorReceipt).
- Distribution → Family header (not a kitchen store, FamilyLinkGuard, DS source supplier) + `IssueAsync` (products and
  warehouse active, date, proof setting, FEFO at posting date, expiry). Kitchen issue → `KitchenIssueHeaderAsync` (+ S5 store
  rule, request open) + MaterialsIssuedToKitchen. Return ToSupplier → SupplierReturn (batch is the supplier's; FEFO today).
- Override permission: checked when saved (create/update), not at submit.
- Run helper: `/root/inv2-run.sh <PHASES> <runners...>`; restart: `bash scripts/kproof/restart-api.sh http://localhost:5280
  ams_modular /root/ams-api.log /root/ams-api.pid`.

## 6. Decisions as applied (D1–D10, P1–P11, A1–A7) — where
- P1 status words: `Inventory.Infrastructure/StockEntryLedger.cs` (`LegacyReceiptStatus`, `LegacyTransferStatus`).
- S4 consumers (read entries/counts only): `KitchenStoreStockReader.cs`, `Costing/KitchenCostingReaders.cs`,
  `Beneficiaries/*Probe.cs`, `Discovery/InventoryDiscoverySources.cs`, `Features/Reports/{Movement,Beneficiary,Party}Reports.cs`,
  `GetInventoryDashboard.cs`, `KitchenStores/GetKitchenStoreOverview.cs`, `Lendings/Units.cs`,
  `IntegrationEvents/MaterialsReturnedFromKitchenHandler.cs` (Draft KitchenReturn entry).
- S5 migration = `scripts/inv2/s5-up.sql`/`s5-down.sql` embedded in `INV2_S5_MigrateDocuments`; applied on dev. Pre-S5 dev
  dump `/home/user/backups/inv2-S5-pre-20261107-0622.dump`, baseline `inv2-baseline-S5-pre.txt`, row hashes
  `inv2-rowhash-S5-pre.txt`. Old tables in `inv_legacy`. Scratch DBs: `ams_modular_s5`, `ams_modular_a4` (dev only).
- Web map for S7/S8: `/root/inv2-web-map.md` (copy into the web repo docs in S7). S6 notes: `/root/inv2-s6-notes.md`.

## 7. Traps
- `dotnet-ef` is a LOCAL tool: `dotnet tool restore` before `cloud-setup.sh` step c, or it dies "Run dotnet tool restore".
- Old table column names differ from the domain wording: `StockTransferItems.DispatchedQuantity/ReceivedQuantity`,
  `KitchenReturnReceiptItems.ReturnedQty/ReceivedQty`; `ben."Families"` has no SocialStatusId.
- Host pg tools are v16, server v17: use the container's pg_dump/pg_restore.
- `$HOME` is `/root`; repos and backups are under `/home/user`.
- `StockEntries.Number` is varchar(30): a proof that inserts raw rows must use a short number (a uuid suffix is too long).
- After a schema change to an UNCOMMITTED migration already applied on dev: run its Down script (`dotnet ef migrations script
  <it> <previous>`), `migrations remove`, re-scaffold, re-add the hand SQL (sequences), `dotnet format style --include` the
  new files (IDE0161 file-scoped namespace fails `-warnaserror`), then re-run the whole data-protection procedure.
- `dotnet ef migrations script` output starts with a UTF-8 BOM - strip it before `psql -f` (`sed -i '1s/^\xEF\xBB\xBF//'`).
- The API restarts with every `cloud-setup.sh`, so a new seed step runs on dev the moment it is on disk.
- Proof fixtures are shared across runners in one run: never reuse another runner's code pattern (`KPR-O-<tag>` collided
  with ds 10); use `KPR-I2…`. ds C1 is order-dependent (run ds alone).
- Pre-existing failures on master: fix5 6 (inv table count 28), bs A4.3 (6 probes, LR made 7), bs A6.1 (Finance CSV).
- Container restarts kill dockerd: `cloud-setup.sh` restarts it; the docker volume survives (verify.sh before any migration).
- `shared.outbox_messages.content` is jsonb: `content::text like …`. Seed markers live in `hr.settings` (`"Key"`).

## 8. State at the end of the run (Z)
- Every phase is done: S0–S8 + Z, in both repos on `claude/festive-mayer-tn3amq`. PRs: API #41 and web #26, both
  drafts. Release them together (`docs/INV2-RELEASE-RUNBOOK.md`).
- Regression: inv2 23/23. The broad runners show only pre-existing failures:
  - bs A4.3, bs A6.1, fc1 1.5, fc1 1.9, rd2 1, rd2 10;
  - fin1 2/3/6, fin2 9 — stale SPM-era counts;
  - fin8 1 — a command budget on a large dev database.
- Follow-ups F-1…F-6 are in `docs/INV2-RUN-REPORT.md`; the `inv_legacy` drop waits for the owner's sign-off.
