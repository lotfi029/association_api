# INV2 run report — inventory simplification (stock entries + stock counts)

**Status: RUN COMPLETE.** Both PRs are drafts.

One autonomous run, 2026-11-06 → 2026-11-07, both repos on `claude/festive-mayer-tn3amq`. **Release API and web together;
never merge one alone.**

- **API:** lotfi029/association_api#41 (draft).
- **Web:** lotfi029/association_web#26 (draft).
- **Release:** `docs/INV2-RELEASE-RUNBOOK.md`; migration detail in `deploy/INV2-MIGRATION.md`.
- **State, decisions and every review table:** `docs/INV2-RUN-STATE.md`.
- **Proofs:** PROGRESS `## INV2-*` (API) and `## INV2-S7/S8` (web).

## What changed

**One movement document, `StockEntry`, replaces the nine old documents.** It has three types, Receipt / Issue /
Transfer, and a Purpose (plan §2.2). The old documents were:
- receipts;
- distributions and their proof files;
- returns, both directions;
- transfers;
- adjustments;
- kitchen issues;
- kitchen return receipts.

**One `StockCount`** covers the periodic, reason and opening counts.

Unchanged: the stock engine, the ledger, FEFO, warehouse scope and every integration event (names and payloads).

| Area | Result |
|---|---|
| Schema | 28 `inv` tables. The 15 old tables moved to `inv_legacy` (D9, dropped later with owner sign-off). Number prefixes `IN-` / `OUT-` / `TRF-` / `CNT-`. |
| Data | `INV2_S5_MigrateDocuments` copies every old document with the same id and number. The only ledger change is `SourceDocumentType`, inside one disabled-trigger window. |
| Permissions | Catalog 217 → 188. `Seed.InventorySimplifyGrantsV1` copies the old holders; `Seed.InventorySimplifyV1` removes the old names and carries denies over. |
| API | `/api/inventory/stock-entries` and `/stock-counts`. The old routes return 404. |
| Web | «حركات المخزون» (list, full-page form, view, kitchen returns waiting list) and «الجرد» (list, page). Every other screen links into them. Old URLs redirect. Permission mirror 188. |

## Phases

| Phase | API | Web |
|---|---|---|
| S0 survey, fixture, baseline | `cf1d1b3` | — |
| S1 schema and domain (additive) | `6c95a54` | — |
| S2a / S2b stock entry commands | `6b60f5e`, `8e7048f`, `6417a5b` | — |
| S3 stock count | `e9b8a34` | — |
| S4 consumers re-wired | `a08416e` | — |
| S5 data migration, old code removed | `7ecba62`, `9f8d51e`, `cb3c572`, `326ae03` | — |
| S6 old permissions and codes removed | `0d92ff7`, `2e91da8`, `5506634` | — |
| S7 stock entries screens | `7907cf7`, `df379b3` (docs) | `e394b2c`, `440e3e1`, `57af507` |
| S8 counts, cross-links, cleanup | `b92b20b`, `0848f2f`, `d4cb560` | `0073e74`, `96d1d90`, `28219c5`, `2c46ba7`, `cd2d6d5` |
| Z regression, acceptance, review, release pack | `a6de214`, `0cd46dc`, `f4608e7`, `53021f4`, `2141f0c`, final docs | `05fc6f2`, `626b551`, `6f7edee`, final docs |

## Decision check

**Plan decisions D1–D10**

| | Decision | Honoured |
|---|---|---|
| D1 | `POST stock-entries` with `submit: true` = Save & Submit | yes (inv2 S2a.*) |
| D2 | One-step transfer unless the target has `RequireReceiving` | yes (S2b; warehouse read and toggle at S8) |
| D3 | A family return may link its issue; when linked it is capped per (product, batch) | yes (S2b, plus the INV-F1/F8 lock) |
| D4 | POs and Lending keep their own screens | yes (PO «استلام» opens the receipt form) |
| D5 | Migrated documents keep their id and number | yes (S5 post-checks; old `?open=` links land on the same record) |
| D6 | Bulk distribution postponed | yes (nothing built) |
| D7 | No approval step except the count threshold | yes (`threshold > 0 && Σ\|diff\| > threshold`) |
| D8 | Donation / Purchase stamp the Goods ContributionKind | yes |
| D9 | Old tables → `inv_legacy`, never dropped in this run | yes (drop SQL only in the runbook) |
| D10 | `TransactionType` values kept; the Purpose picks one | yes (plan §2.4) |

**Run decisions P1–P11**

| | Decision | Honoured |
|---|---|---|
| P1 | Contract names kept, filled with entry ids and numbers | yes (`StockEntryLedger` maps old status words) |
| P2 | Report shapes may change, totals may not | yes (S4 regression) |
| P3 | ContributionKinds kept, Goods stamped | yes |
| P4 | The old handler's behaviour wins | yes; the remaining stricter cases are recorded (DV-2, Z B2b) |
| P5 | Adjustments → StockCounts | yes |
| P6 | Widened visibility accepted | yes (S6-9) |
| P7 | Only unread settings keys removed | none removed (both still read) |
| P8 | The smallest change | yes |
| P9 | A short two-step receive creates a Loss | yes |
| P10 | Production rehearsal | **skipped**: no production dump; a runbook step |
| P11 | A finding that conflicts with a decision is REJECTED | applied (Z B2b) |

The owner's amendments A1–A7 and S1–S7 are recorded and honoured in RUN-STATE `## DECISIONS`.

## Reviews

| Phase | Findings |
|---|---|
| S1 – S6 | Recorded in RUN-STATE (REVIEW S1 … S6), each CONFIRMED / REJECTED / DEFERRED with a proof. |
| S7 | 9 findings: 8 confirmed and fixed, 1 deferred. |
| S8 | 14 findings, all confirmed and fixed. |
| Z (4 fresh lenses) | 12 findings: 10 confirmed and fixed, 1 rejected, 1 deferred. |

The Z fixes:
- **Seeder:** a carried deny now wins over a grant on the new name.
- **Kitchen stores:** a family return never targets one.
- **Amend:** a batch override is kept only for a caller who may make one.
- **Entry detail:** the kitchen side needs a kitchen store.
- **Submit:** it no longer re-checks things the old confirms never did.
- **Search:** it also matches vendors and kitchens.
- **S5 migration:** receipt-line pairing lines up batch number and unit value first (proved on a synthetic tie).
- **Rollback text:** corrected (the dump is the rollback).
- **Web:** a negative count difference shows its minus on the correct side.

## Verification (Z)

- **API regression:** every proof runner, in two halves. 310 / 316 and 284 / 290. Every failure is pre-existing, a stale
  count (bs A4.3, bs A6.1, fc1 1.5, fc1 1.9, rd2 1, rd2 10; fin1 2/3/6 and fin2 9 from SPM), or concurrent traffic (fin8 1:
  9 / 9 alone). `inv2` 23 / 23.
- **Acceptance through the web** (`e2e/cloud/inv2-z.mjs`, Admin / InventoryManager / Storekeeper / KitchenManager / Cook):
  53 steps, 0 failures, no 4xx/5xx.
- **Web:** lint, build, 580 tests and the hex / date / NameEn gates pass. 27 older e2e scripts ported; results in the web
  PROGRESS `## INV2-S8`.
- **Migration:**
  - forced post-check failure leaves zero changes (S5);
  - Up → Down → row hashes identical (S5, re-proved in Z with the new pairing);
  - a fresh database migrates through `deploy/migrate/run.sh` (79 migrations);
  - `verify.sql` invariants identical on dev.

## Follow-ups (not built)

- **F-1:** the Draft badge (minus kitchen returns) and the list it opens differ while a kitchen return waits. Needs a
  purpose-exclusion filter on `GET stock-entries` and a web parameter.
- **F-2:** the drop of `inv_legacy` and `SourceReceiptId` (plan S9), after owner sign-off. The SQL is in the runbook §6.
- **F-3:** the production rehearsal (P10) on a real dump, before the deploy.
- **F-4:** e2e scripts whose failures are in steps INV2 did not touch (bsw0, d1, d2, d5, d8, kxw4, rd2-z, rv, uiap, uias,
  w1). See the web PROGRESS `## INV2-S8`.
- **F-5:** the return prefill does not subtract earlier returns (S7 review 5c); the API's 409 names the cap.
- **F-6:** bulk distribution, packages and kits: the next phase. It only adds `BulkDistributionId` + `PackageCount` and
  three tables.

## Environment notes

- Dev cluster scratch databases left in place: `ams_inv2_fresh`, `ams_inv2_s6`, `ams_modular_a4`, `ams_modular_s5`
  (dev only; drop at will).
- The cluster also holds the role `ams_app`, with a random password, used by the grants proofs.
- During Z one Postgres backend crashed while copying the dev database as a template (`createdb -T` with live
  connections). It recovered on its own; scratch copies were made with dump and restore afterwards.
