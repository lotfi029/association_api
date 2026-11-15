# KV2 run state

Plan: `docs/KITCHEN-V2-IMPLEMENTATION-PLAN.md` (rev 2) + owner revisions E1–E9. Branch `kitchen-v2` (push only there).
After a restart: read this file, `git log -5`, `git status`, then the plan row of the current phase.

## Current

- **Phase:** KZ done - the run is complete.
- **Last commit:** KV2-KZ (see `git log`).
- **Next action:** none in this session. The release is the owner's (`docs/KV2-RELEASE-RUNBOOK.md`).

## Environment (cloud container)

- Bring-up: `bash scripts/cloud-setup.sh` (needs `dotnet tool restore` first time), then
  `. ~/.kv2-env && bash scripts/cloud-seed-users.sh`. `~/.kv2-env` (mode 600, outside the repo) puts dotnet on PATH and
  appends one digit to `AMS_TEST_PASSWORD` in memory (D-2).
- API: http://localhost:5280, log `/root/ams-api.log`; restart:
  `bash scripts/kproof/restart-api.sh http://localhost:5280 ams_modular /root/ams-api.log /root/ams-api.pid`.
- Postgres: apt cluster 16 on localhost:5544 (docker hub 429 → fallback, D-5); `PGPASSWORD=postgres`.
- Runner env: `AMS_KPROOF_DB=ams_modular AMS_KPROOF_CONFIRM=ams_modular`.

## Gate commands (E7 - the real paths)

```
dotnet build Ams.Modular.slnx -warnaserror
bash scripts/format-check.sh
node scripts/kproof/check-resx.mjs
bash scripts/check-domain-throws.sh
bash deploy/migrate/check-ledgers.sh
node scripts/kproof/check-readiness-lock.mjs
node scripts/kproof/kv2/run.mjs <phase>          # from K3 on
node scripts/kproof/inv3/run.mjs                 # INV3 regression, every phase
```

## Decisions (D-n)

- **D-1** Push target is `kitchen-v2` (owner order), not the harness session branch; no PR. Fallback only:
  `git push --force-with-lease origin kitchen-v2:claude/intelligent-tesla-gsjz8w`.
- **D-2** The environment's `AMS_TEST_PASSWORD` has no digit (password policy 400) → one digit appended in memory
  (`~/.kv2-env`), the PROGRESS INV2-S0 precedent. Never printed or committed.
- **D-3** `scripts/kproof/kproof-data.mjs` already fails on the base (`GET /api/inventory/categories` 404 since INV3 removed
  the route). INV3-P7 seeded only the users. K2 ports its inventory/kitchen part to the V3 + KV2 routes (E4).
- **D-4** The release guard (`deploy/migrate/run.sh`, E3) refuses whenever `INV3_P1_Reset` / `KV2Reset` is pending -
  including a brand-new empty database (the migrations are pending there too). A fresh production install therefore also
  sets `AMS_ALLOW_DATA_RESET=1` once. Proved on scratch `ams_kv2_guard`: refuse exit 1 (0 inv tables) → allowed 0→87
  migrations → re-run without the variable 87→87.
- **D-5** Cloud Postgres is the apt 16 cluster (docker hub rate-limited); the scripts pin 17 for docker only.
- **D-6** E1/E2 at K0: `origin/master` and `origin/inv-v3` were both already ancestors of `origin/kitchen-v2`
  (`git merge-base --is-ancestor` true) - no merge needed. `origin/master` does NOT contain `inv-v3` (no red warning).
- **D-7** ADR-KV2-1: **first choice works** - `KitchenInventoryScope.Open` builds an `InventoryDbContext` from the module's
  registered options, `SetDbConnection(kitchen connection)` then `UseTransaction(kitchen tx)`. Proved with a throw-away
  route (removed): fail → stock 133, ledger 49, SI 16, kitchens 1 unchanged; success → 132 / 50 / 17 / 2, one ledger row.
  (`UseNpgsql(connection)` on a fresh builder was not used: the audit interceptor is internal to BuildingBlocks.)
- **D-8** The contract implementation lives in `Inventory.Application` (it calls `DocumentPosting`) and is registered from
  `InventoryModule` by type name (`Assembly.Load("Inventory.Application")`), the `AddModuleCqrs` precedent.

## Deviations

- **D-15 (K9):** a deleted distribution's servings go back to their batches even when a batch has expired since (the expiry job wastes
  them on its next run) - BRD MD-10 says "or to waste".
- **D-16 (K9):** a line delete does not cancel the Inventory purchase receipts of its PO (Finance may hold the expense, §19.3) - what they
  brought stays in the store as shared stock; the preview carries the note `PurchaseReceiptKept`.
- **D-17 (K9):** deleting a meal plan that still has lines deletes its operational plans and history but keeps the row as an auto meal
  plan with no target - a line must keep a meal plan (MP-2), the BRD's "its lines stay" cannot otherwise hold.
- **D-19 (K10):** no CSV export for the new kitchen reports (BRD §15 asks for none; the web prints them) - `Kitchen.Reports.Export` gates
  nothing yet. The season report has no per-sponsor letter route (the sponsors are a section of R2; the old route stays 410).
- **D-20 (K10):** RP-5's "optional additional costs (labour, utilities)" are the overhead extras already on the line (charged to
  overhead); there is no separate labour / utilities entry in the data model.
- **D-21 (KZ):** the delete `token` stays optional - BRD §19.1 asks for preview + reason + the cascade tick, not a token; a token sent
  is still checked (409 `Delete.PlanChanged`).
- **D-22 (KZ):** review follow-ups not fixed in this run (recorded in CLAUDE.md `### KV2-KZ corrections`): batching
  `GetDocumentsAsync`'s ledger reads, per-kitchen transactions for the plan-end job and master deletes, an owner check in
  `kit.insert_only_guard`.
- **D-18 (K9):** the kitchen store warehouse belongs to Inventory and is not deleted with a kitchen.
- **D-23 (RV):** a second full review of Inventory and Kitchen (owner request after KZ) - 30 findings planned, fixed or recorded in
  CLAUDE.md `### KV2-RV corrections`; D-22's `GetDocumentsAsync` batching is done. Lending / retirement write handlers keep their
  view-scope fetch (the write set is inside the view set), reorder levels stay under the item permission, and the contract's receive /
  cancel take no kitchen id (callers reach the document through their own kitchen-scoped rows) - recorded, not changed.
- **D-24 (RV):** cancelling a production line cancels its material requests that can still be stopped and keeps the rest; what arrives
  for a line that is no longer open is released to shared stock at once (the plan offered "or refuse while InTransit" - releasing keeps
  the cancel available and loses nothing).


- **D-14 (K7):** PR-5's variance threshold is a 10 % constant (`RunRules.VariancePercent`) - the BRD names a threshold but no value or
  setting.

- **D-13 (K5):** the planning rules are proved before runs exist through a Development-only stand-in,
  `POST /api/kitchen/dev/production` (approved request + line, produced servings added directly, then the late-production hook).
  K7 re-proves §8.4 with real runs. The Production 404 of the dev routes is proved by `scripts/kproof/kv2/prod-probe.sh`
  (a second instance on :5291).

- **D-12 (K3):** V6 implemented as `KitchenCallerWarehouses` + `KitchenCaller` (the kitchen's own documents are never held by the
  store's managed-from mode or the adjustment approval threshold); a Development-only `/api/kitchen/dev/stock` route drives the
  contract for the proofs (the plan names dev routes only for jobs; the same mechanism).

- **D-9 (K2):** every old kitchen route outside `/api/kitchens` and the kept `/api/kitchen/{seasons,lookups,staff*}` goes to 410
  at once; the replacements live under `/api/kitchen/...` (plan §C.6) and arrive K4–K10. Meals / distributions / waste were not
  kept on their old paths (their shape changes in K4/K8 anyway).
- **D-10 (K2):** `kit.kpo_number_seq` is kept, not restarted - "a deleted number is never reused" (BRD G-4) beats "new prefixes
  start at 1" for the one prefix that existed before; kpq/kop/krn/kmb/rcp are new and start at 1.
- **D-11 (K2):** the meal part of `kproof-data.mjs` is re-added in K4 (its routes don't exist before K4); the inventory part was
  ported in K2.

## Open items

- **KZ (owner request, mid-run):** after the plan, review the implementation with TWO agents - one briefed on the plan, one with
  no plan context - focused on performance and security; fix what they find, record it in the run report.
