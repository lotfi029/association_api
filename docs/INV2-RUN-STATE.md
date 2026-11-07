# INV2 run state

Source of truth: `docs/INVENTORY-SIMPLIFY-PLAN.md` + `docs/INV2-RUN-PLAN.md` (owner amendments A1–A7, S1–S7).
Long-term memory: `docs/INV2-CONTEXT.md`. Proofs: PROGRESS.md `## INV2-*`.

## Phases

| Phase | Status | Commit | Start (UTC) | End (UTC) |
|---|---|---|---|---|
| S0 | done | (this commit: INV2-S0) | 2026-11-06 21:58 | 2026-11-06 22:30 |
| S1 | done | (this commit: INV2-S1) | 2026-11-07 02:38 | 2026-11-07 03:00 |
| S2a | pending | | | |
| S2b | pending | | | |
| S3 | pending | | | |
| S4 | pending | | | |
| S5 | pending | | | |
| S6 | pending | | | |
| S7 (web) | pending | | | |
| S8 (web) | pending | | | |
| Z | pending | | | |

## Current
Phase S2a (stock entry commands: create/update/delete + submit of receipts and issues). Uncommitted S2 work already on disk: `Inventory.Contracts/StockEntries/StockEntryContracts.cs`, the 9 new permission constants + declarations (catalog 208 → 217), `Seed.InventorySimplifyGrantsV1` in `Hr.Infrastructure/Seeding/InventoryRoleSeeder.cs` (it already ran once on dev when the API restarted during S1 - proved in S2).

## DECISIONS
- D-RUN-1: work and push on `claude/festive-mayer-tn3amq` in both repos (the harness-designated branch, cut from
  current master: API `4975cf1`, web `7a676e6`), not `claude/inventory-simplify` (the git proxy only allows the
  designated branch).
- D-RUN-2: repos live at `/home/user/association_api` and `/home/user/association_web` (the prompt's
  `accosiation_api` is the same repo). Dumps go to `/home/user/backups/` (outside both repos).
- D-RUN-4: the environment's `AMS_TEST_PASSWORD` has no digit and fails the password policy; every shell derives a
  valid one in-process by appending `7` (`$HOME/.inv2-env`, outside the repo, holds only the derivation).
- D-RUN-3: "dev database" = the cloud container's `ams_modular` on localhost:5544 (fresh, brought up by
  `scripts/cloud-setup.sh`), so the fixture (A1) is the only document data.
- A1: the old-document fixture is built in S0 through the OLD API right after bring-up and seeding, before any code
  change; listed in `docs/INV2-FIXTURE.md`; then dump + baseline.
- A2: fixture coverage = the owner's list (receipts, distributions, returns, transfers, adjustments, kitchen
  issue/return, merged family if the flow exists); counts per table/status quoted.
- A3: old code removal moves to S5 (build green, old routes 404 = S5 Exit). S6 keeps the removal seed step,
  constants, error codes + resx, settings, grep proof, AMS0002 counts.
- A4: migration safety — forced post-check failure through production's migration mechanism leaves zero changes;
  a real Down for INV2_S5 proved Up→Down→baseline identical; the migration DB role and ownership of
  inv."StockTransactions" recorded (else a runbook pre-check).
- A5: S2 adds `Seed.InventorySimplifyGrantsV1` (add-only, marker, storekeeper proof); S6 `Seed.InventorySimplifyV1`
  only removes old claims.
- A6: items from original non-reversal ledger rows; reversals remapped by SourceDocumentType only; Draft receipts from
  StockReceiptItems with BatchId null; ProofFileId → Attachments with the same id; new item ids after S0 confirms no
  external reference to old item ids.
- A7: the web permission mirror adds new permissions in S7, S8 removes the old ones.
- S1 (owner): reviewers from S5 on compare against `git show master:<old path>`.
- S2 (owner): runbook + both PR bodies say "release API and web together; never merge one alone".
- S3 (owner): S2 is committed as S2a (receipts + issues submit) and S2b (the rest), reviews after each.
- S4 (owner): no update of existing Products.IsBatchTracked; count before/after S1.
- S5 (owner): prove no old document number collides with IN-/OUT-/TRF-/CNT-.
- S6 (owner): after S5, receive the fixture's Dispatched transfer and Pending kitchen return through the NEW API.
- S7 (owner): INV2-CONTEXT.md stays under 400 lines.

- D-RUN-5 (S1): the container restarted between sessions on 2026-11-07; the docker volume survived - `verify.sh` against the S0
  baseline was identical (9 invariants) before any S1 change.
- S1-1: new document numbers use a dash (`IN-000001`, `OUT-`, `TRF-`, `CNT-`) via a new `DocumentNumbering.NextAsync`
  overload with a separator; old numbers keep the underscore, so no new number can equal an old one (owner S5).
- S1-2 (P8): `StockEntryItems.SerialNumbers` is `text[]` like the existing `StockReceiptItems.SerialNumbers` (the plan says
  jsonb); parity with the column the S5 migration copies from.
- S1-3 (P4): a purchase order may link a Donation receipt as well as a Purchase - an old donor receipt could be raised
  against a PO and S5 migrates it as a Donation; plan §2.2 shows "PO ✗" for Donation (review F2, adjusted).
- S1-4 (review D-F1): `StockEntries.CreatedByEmployeeId` is nullable - system-created kitchen returns and migrated old rows
  with no creator (KitchenReturnReceipts, Draft transfers) store null, never an invented id; `StockEntry.CreateBySystem`.
- S1-5: `CountReason` values 1–7 equal `AdjustmentReason`'s (PhysicalCountDifference → Periodic, DataEntryError →
  DataEntry), Opening = 8; `IsOpening = (Reason = 8)` is a CHECK (review F6).

## DEVIATIONS
- DV-1: `INVENTORY-SIMPLIFY-RECOMMENDATION.md` and `INVENTORY-WORKFLOW-REVIEW.md` were not provided (only the plan,
  the ERD-after and the prototype were uploaded). The plan wins over both anyway; current behaviour is read from the
  code (`git show master:<path>`).

## REVIEW S1
Two reviewers (plan conformity; data and migration safety), round 1. All findings verified against the code.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| C-F1 / D-F4 | MAJOR | CONFIRMED | stock source invariant in `ValidateHeader` + `CK_StockEntries_StockSource`; proof S1.4 |
| C-F2 | MAJOR | CONFIRMED (adjusted) | `CK_StockEntries_Links` + domain; PO allowed on Purchase and Donation (S1-3); proof S1.4 |
| C-F3 / D-F6 | MINOR | CONFIRMED | `CK_StockEntries_KitchenReturnRef`; proof S1.4 |
| C-F4 | MINOR | CONFIRMED | Submit/Delete refuse a KitchenReturn (`StockEntry.ReceiveOnly`) |
| C-F5 | MINOR | CONFIRMED | reason lengths and empty ids checked in Receive/Cancel/MarkInTransit |
| C-F6 | MINOR | CONFIRMED | Opening ↔ IsOpening in domain + `CK_StockCounts_Opening`; proof S1.4 |
| C-F7 | MINOR | CONFIRMED | `StockCount.NumberMaxLength` checked |
| C-F8 | MINOR | CONFIRMED | `xmin` on `Attachments` |
| C-F9 | MINOR | CONFIRMED | filtered `IX_StockEntries_SourceEntryId` |
| C-F10 | MINOR | CONFIRMED | `CK_StockEntryItems_Override` |
| C-F11 / D-F5 | MINOR | CONFIRMED | unique live `AmendedFromId` index; S2 rule: the amendment suffix counts every earlier amendment, active or not |
| D-F1 | MAJOR | CONFIRMED | nullable `CreatedByEmployeeId` + `CreateBySystem` (S1-4) |
| D-F2 | MAJOR | CONFIRMED | `UX_StockEntries_ExternalRef_Live` (type, id, target warehouse; live, not cancelled) |
| D-F3 | MAJOR | CONFIRMED | `Attachments.OriginalName` 260 + domain length check |
| D-F7 | MINOR | CONFIRMED | `UX_StockEntries_TransitLoss_Live`; S2 also locks the transfer row at receive |
No second round: every CONFIRMED BLOCKER/MAJOR fix is a schema rule proved directly (S1.4 + the scratch Up/Down).

## BLOCKERS
(none)

## SKIPPED PROOFS
- P10 production rehearsal: no `../backups/prod-latest.dump` in this container → release-runbook step.

## OPEN QUESTIONS FOR THE OWNER
(none yet)
