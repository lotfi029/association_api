# INV2 run state

Source of truth: `docs/INVENTORY-SIMPLIFY-PLAN.md` + `docs/INV2-RUN-PLAN.md` (owner amendments A1–A7, S1–S7).
Long-term memory: `docs/INV2-CONTEXT.md`. Proofs: PROGRESS.md `## INV2-*`.

## Phases

| Phase | Status | Commit | Start (UTC) | End (UTC) |
|---|---|---|---|---|
| S0 | done | (this commit: INV2-S0) | 2026-11-06 21:58 | 2026-11-06 22:30 |
| S1 | done | (this commit: INV2-S1) | 2026-11-07 02:38 | 2026-11-07 03:00 |
| S2a | done | (this commit: INV2-S2a) | 2026-11-07 03:05 | 2026-11-07 03:35 |
| S2b | done | (this commit: INV2-S2b) | 2026-11-07 03:36 | 2026-11-07 03:50 |
| S3 | done | (this commit: INV2-S3) | 2026-11-07 03:52 | 2026-11-07 04:00 |
| S4 | done | (this commit: INV2-S4) | 2026-11-07 04:00 | 2026-11-07 06:10 |
| S5 | done | 9f8d51e + cb3c572 (review fixes) + (this commit: docs) | 2026-11-07 06:10 | 2026-11-07 07:05 |
| S6 | done | 0d92ff7 + 2e91da8 (review fixes) + (this commit: docs) | 2026-11-07 07:05 | 2026-11-07 07:40 |
| S7 (web) | done | web e394b2c (+ review fixes) | 2026-11-07 07:40 | 2026-11-07 |
| S8 (web) | done | web 0073e74 + 96d1d90 (review) + 2c46ba7 (e2e, 390px) + cd2d6d5 (docs); API b92b20b (RequireReceiving read) | 2026-11-07 07:55 | 2026-11-07 09:40 |
| Z | done | API 0cd46dc, 53021f4, 2141f0c + this commit; web 05fc6f2, 626b551, 6f7edee | 2026-11-07 09:40 | 2026-11-07 12:45 |

## Current
**RUN COMPLETE** (2026-11-07). Both PRs stay draft (API #41, web #26); release them together per `docs/INV2-RELEASE-RUNBOOK.md`. Follow-ups F-1…F-6 in `docs/INV2-RUN-REPORT.md`.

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

- S2a-1 (P4): a Donation receipt needs a supplier (the donor), like the old receipt (supplier required); Purchase needs a
  Vendor, Donation a non-Vendor; a PO may be linked to either (S1-3).
- S2a-2: a tracked receipt line with no batch number gets `B-<yyMMdd>-<entry digits>-<line no>` at submit (plan §2.5 says
  `<seq>`; the entry number and line make it unique and traceable without a new sequence). An expiry path (typed date or
  the product's shelf life) is still required (INV-FIX-7/R6).
- S2a-3: lendable unit events carry DocumentType "StockEntry" (was "Receipt"); a unit's `SourceEntryId` is set and
  `SourceReceiptId` stays null for new units.
- S2a-4 (review D-3, conservative): a Loss or InternalUse issue writes stock off, which needed `Inventory.Adjustments.*`
  before; it now needs `StockCounts.Create` (create) / `StockCounts.Submit` (submit, cancel) on top of the stock-entry
  permission (`StockEntryAccess.WriteOffPermission`). The storekeeper (never held Adjustments.*) can't write stock off.
- S2a-5 (P8): a Loss allocates over every batch (expired included, `asOf = MinValue`); Loss and InternalUse explicit batches
  need no `Batches.OverrideAllocation` (no old equivalent); a SupplierReturn explicit batch may be expired (old ReturnItems).
- S2a-6: `Batches.OverrideAllocation` is checked when a line is saved (create/update), not again at submit (old
  AddDistributionItem / AddKitchenIssueItem); the source/batch rules ARE re-checked at submit.
- S2a-7: the list's `q` searches the number, family names and donor names (`ISupplierDirectory.ListDonorsAsync`); vendor
  names are not searched (the directory has no vendor search) - the web filters by supplier id instead.
- S2a-8: a Draft's type can't change on an edit (`StockEntry.TypeChangeNotAllowed`) - the type picks the number series.
- S2a-9: a Draft is discarded with DELETE (soft delete, BR-007); cancel applies to Submitted/InTransit entries only.
- S2a-10 (review P-10, recorded): the optional `BeneficiaryId` (a person of the family) is stored unchecked in S2a; the web
  picks it from the family's members.

- S2b-1 (P4): a Submitted kitchen issue, a received transfer, a kitchen return and an automatic transit Loss can't be
  cancelled (the old documents had no such cancel); a Draft is deleted, never cancelled.
- S2b-2: a family return's batches are taken from the linked issue, last issued first (latest line, then latest expiry).
- S2b-3: a proof attachment changes only while Draft; a signature/other file until the entry is cancelled.
- S2b-4: every reversal of a non-receipt refuses a lendable product (LR-FIX-2), transfers included (old CancelTransfer had
  no check; lendable products never travel, so it is unreachable in practice).

- S2b-5 (review note, conservative): a one-step transfer into a kitchen store also needs the store's own G5 write gate
  (managed-from mode included), since it is the store's receive; into a main warehouse the target only has to be visible
  (plan §2.7).

- S3-1: a count row with no counted quantity is left out at submit (not counted ≠ counted zero).
- S3-2: TransitLoss can't be chosen by hand for a count (INV-FIX-4/M4); the transit loss is the automatic Loss entry (P9).
- S3-3: a tracked opening row with no batch number gets `B-<yyMMdd>-<count digits>-<row id prefix>`; a number already used
  by the product is refused (`StockCount.BatchNumberTaken` - count that batch instead).
- S3-4: count routes admit `Kitchen.Store.Operate` like the old adjustment routes; the handler's G5 gate narrows it.

- S4-1: every consumer reads the NEW tables only (StockEntries / StockCounts). Old documents are invisible to them until
  S5 migrates them; the proof helpers (`lib.mjs` receipt/issue/distributionProof, se3, kw, kx, fix4, fam, bs, se1) were
  re-pointed to the new routes in S4 so the runners exercise the re-wired readers.
- S4-2: a kitchen material return (K6b) creates one system Draft Receipt/KitchenReturn entry per warehouse, linked by
  `ExternalRefType = KitchenMaterialReturn`; idempotent on (ref, id, target warehouse), live and not cancelled.
- S4-3 (P1): report/reader contracts keep their old status words through `StockEntryLedger`
  (Submitted → "Confirmed", InTransit → "Dispatched", a received transfer → "Received"; counts: Submitted → "Confirmed").
- S4-4: the adjustment report reads StockCounts; old reason names (PhysicalCountDifference, DataEntryError) are accepted
  as aliases of Periodic / DataEntry.
- S4-5: a person (`BeneficiaryId`) on a family entry must belong to its family (`StockEntry.BeneficiaryNotInFamily`); the
  person probe counts stock entries by BeneficiaryId (closes S2a-10 / P-10).

- S5-1: `GET /api/inventory/stock-entries/sources` and `/available-stock` (StockEntries.View) port the old distribution
  sources / available-stock reads unchanged - nothing else gives the Family issue's stock-source picker its options.
- S5-2: `ProductBatches.SourceReceiptId` / `LendableUnits.SourceReceiptId` keep their values (old receipt ids, rows in
  inv_legacy); the FKs go, the indexes stay in the model (no index churn in the migration).
- S5-3: `StockEntrySummary/Detail.CreatedByEmployeeId` is `Guid?` (was `Guid` with `Guid.Empty`): system and migrated
  entries have no creator (S1-4); an empty GUID would reach the web as a fake id.
- S5-4: old status enums removed; `TransferStatus` and `AdjustmentReason` stay as the reports' legacy filter words (P1).
- S5-5: the migration body is `scripts/inv2/s5-up.sql` / `s5-down.sql` embedded verbatim (generated scripts checked to
  contain them byte for byte). In the production idempotent script it runs inside `DO $EF$` - proved on scratch.
- S5-6: proof runners ported to the new routes (ds, rv2, rv3, rv6, da1, ks1, kxf6; lib `count`); DA-1 (the
  `/documents` union) and inv2 S1.3 (old routes still work) retired, replaced by inv2 S5.1. rv3 2: a lineless Draft can
  no longer exist (create needs a line), so the proof now shows a Draft return with lines blocking the cancel (old rule).
- A4 (recorded): the migration role is the `postgres` superuser that owns `inv."StockTransactions"` (dev and the
  production compose); a forced post-check failure through `deploy/migrate` leaves zero changes; Up → EF Down gives
  identical row-level hashes and an identical 49-line baseline.

- S5-7 (review M-4): an old document Cancelled with no original ledger row was a discarded Draft; it migrates as a Draft
  with IsActive = false and no submit stamp (S2a-9's shape), never as Cancelled (= submitted and reversed). 22 on dev.
- S5-8 (review M-5): the Down refuses on any change to a migrated document (status, active flag, UpdatedAtUtc - line edits
  touch the header - or attachments), and on new entries pointing at migrated ones.
- S5-9 (review M-9): `99-grants.sql` revokes INSERT/UPDATE/DELETE on `inv_legacy` from `ams_app` (read-only history).
- S5-10 (review R-1, P4): `GET /api/inventory/stock-entries/by-family/{familyId}` ports the org-wide FR-DST-011 history
  (StockEntries.View, no Drafts, Cancelled kept, optional paging; AMS0002 handler pragma, Inventory handler count 5).
- S5-11 (review R-2, P4): a family or supplier return needs a reason again (`StockEntry.ReasonRequired`).
- S5-12: the dev database was migrated twice: the first Up (9f8d51e) was rolled back with its own Down (applied clean -
  nothing migrated had changed), then the corrected Up ran. Both migrations verified against a baseline taken right
  before them; the corrected one was never run anywhere else (edited in place, the FC precedent).
- S5-13: a fresh database (empty, all 7 scripts through `deploy/migrate/run.sh`) migrates: 79 migrations, inv_legacy 15,
  inv 28, ams_app SELECT-only on inv_legacy. Scratch databases `ams_modular_s5`, `ams_modular_a4`, `ams_inv2_fresh`
  and the cluster role `ams_app` (random password) exist on the dev cluster only.

- S6-1 (A5): `Seed.InventorySimplifyV1` deletes the 29 old document permission names from role claims, user claims and
  overrides once, and only after `Seed.InventorySimplifyGrantsV1` exists (it copied every holder to the new names). Dev:
  83 role claims, 0 user claims, 0 overrides.
- S6-2: the frozen V1 Storekeeper list and the V3 kitchen lists name the mapped new permissions instead of the old ones
  (they only run on a fresh database; an existing one has the markers). Proved: dev and a fresh database (all 7 scripts +
  first boot) have identical permission sets for Admin, InventoryManager, Storekeeper, KitchenManager, Cook.
- S6-3: the five old error codes still returned (lending pledge content, opening-loan donor, retirement quantity, kitchen
  request not found) keep their code strings - moved to `LendingLegacyCodes` / `KitchenRequestErrors`. A lendable receipt
  line on a stock entry now answers `StockEntry.QuantityMustBeInteger` / `StockEntry.SerialCountMismatch` (it said
  `Receipt.*` since S2a). 105 resx entries removed (both files); check-resx 0 missing in all six modules.
- S6-4 (P7): no settings key removed - `RequireDistributionProof` and `AdjustmentApprovalThreshold` are read by the new
  model; the two keys unread before INV2 stay unread (S0 note).
- S6-5: counts: catalog 188, Inventory ExpectedCount 40; Admin 188, InventoryManager 61, Storekeeper 23 (KitchenManager 48,
  Cook 26 unchanged); `inv` 28 tables. Updated in lib.mjs, cloud-verify.sh, cloud-fresh-check.sh, expect.env.
- S6-6: AMS0002 handler-class pragmas per module unchanged by S6 (Inventory 5).

- S6-7 (review P-1): the removal step first carries every live DENY on an old permission to each new permission it maps
  to (narrower reading for the many-to-one names: a deny on any source denies the new name), unless the user already has
  an override on the new name; the carried ones are listed in the marker description.
- S6-8 (review P-2): the removal step re-runs the idempotent copy (`CopyToNewNamesAsync`, shared with the grants step)
  before deleting, so an old permission granted after the grants boot is never lost.
- S6-9 (review P-3/P-7, accepted - P6 widening): one `StockEntries.Cancel` covers every purpose, so the Storekeeper can
  now cancel a kitchen issue (D-KIT-13 withheld it); `StockEntries.View` opens the kitchen-requests list and the
  contribution-kind lookup to every former Adjustments/Returns/Transfers viewer (seeded roles unchanged).

## DEVIATIONS
- DV-1: `INVENTORY-SIMPLIFY-RECOMMENDATION.md` and `INVENTORY-WORKFLOW-REVIEW.md` were not provided (only the plan,
  the ERD-after and the prototype were uploaded). The plan wins over both anyway; current behaviour is read from the
  code (`git show master:<path>`).

- DV-2 (S2a): Kitchen issue submit re-checks the S5 own-store rule (old confirm did not, GATES gap 4) - stricter, so a
  kitchen with an active store can't be issued from a main warehouse even through an old draft.
- DV-3 (S2a): the stock rows of an issue are decremented in (product, batch) order, not line order (review D-7), so two
  concurrent issues never wait on each other in reverse order.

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

## REVIEW S2a
Two reviewers (plan & parity; data & security), round 1.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| P-1 | MAJOR | CONFIRMED | tracked receipt line needs an expiry path whatever its number; message updated; proof S2a.12 |
| P-2 / D-1 | MAJOR | CONFIRMED | submit takes the products FOR SHARE and reloads tracked products before any line rule; proof by code (race) |
| P-3 | MAJOR | CONFIRMED | SupplierReturn explicit batch may be expired; proof S2a.12 |
| P-4 | MAJOR | CONFIRMED | a hand-made Loss can't link an entry (`LinkNotAllowed`); proof S2a.12 |
| P-5 | MAJOR | CONFIRMED | update refuses a KitchenReturn purpose (`ReceiveOnly`) |
| P-6 / D-2 | MINOR/MAJOR | CONFIRMED | Draft/InTransit entries join `OpenDocumentsAsync`; proof S2a.12 |
| P-7 | MINOR | CONFIRMED | override permission checked when saved, not at submit (S2a-6) |
| P-8 | MINOR | CONFIRMED | season re-resolved only when the target warehouse or purpose changes |
| P-9 / D-6 | MINOR | CONFIRMED | type change refused (`TypeChangeNotAllowed`, S2a-8); proof S2a.12 |
| P-10 | MINOR | DEFERRED | person check recorded (S2a-10); the web picker narrows to the family's members |
| D-3 | MAJOR | CONFIRMED | write-off gate (S2a-4); proof S2a.12 |
| D-4 | MAJOR | CONFIRMED | kitchen-link lock, PO cancel and close-short see StockEntries; proof S2a.13 (PO cancel) |
| D-5 | MINOR | CONFIRMED | scope (404) before the inventory permission (403) on non-kitchen purposes; proof S2a.13 |
| D-7 | MINOR | CONFIRMED | (product, batch) decrement order (DV-3) |
| D-8 | MINOR | DEFERRED | seeder override copy: dev had 0 overrides to copy (marker); latest-expiry/expired-row/deny cases recorded for S6's runbook check |
No second round: every MAJOR is a direct code change with its proof.

## REVIEW S2b
Two reviewers (plan & parity; data & security), round 1. No BLOCKER; fixes in commit `INV2-S2b review fixes`.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| P-1 / D-3 | MAJOR | CONFIRMED | amend keeps an unlinked family-return line's chosen batch; proof S2b.10 |
| P-2 / D-4 | MINOR | CONFIRMED | duplicate "Attach" removed; proof S2b.10 |
| P-3 | MINOR | CONFIRMED | "Receive" also shown to a kitchen-store operator when the target is a kitchen store |
| P-4 | MINOR | CONFIRMED | receive reason limit 500 (old kitchen-return limit) |
| D-1 | MINOR | CONFIRMED | receive on an Issue: scope (404) before NotReceivable |
| D-2 | MINOR | CONFIRMED | one-step target rows in (product, batch) order |
| D-5 | MINOR | CONFIRMED | `TransitLossAsync` recorded in CLAUDE.md `### INV2-S2b corrections` |
| note (one-step into kitchen store) | - | CONFIRMED | decision S2b-5 |
No second round: every change is small and proved by the re-run (S1+S2a+S2b 27/27).

## REVIEW S3
One reviewer (count parity, data and security), round 1.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| C-1 | MAJOR | CONFIRMED | opening row's supplier checked through `ISupplierDirectory` → `StockCount.SupplierNotFound`; proof S3.6 |
| C-2 | MINOR | CONFIRMED | `AllowedActions` uses the kitchen side only when the count's warehouse is a kitchen store |
| C-3 | MINOR | CONFIRMED | lendable products left out of the create snapshot; the lendable check runs only for a counted row |
| C-4 | MINOR | CONFIRMED | update preloads products and batches once (no per-line queries) |
| C-5 | MINOR | CONFIRMED | Draft StockCounts join `OpenDocumentsAsync` and the kitchen-link lock |
No second round: every finding is a direct code change; S3 6/6 re-run.

## REVIEW S4
One reviewer (consumer parity), round 1.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| K-1 | MAJOR | CONFIRMED | `TransferStatusOf` maps the old TransferStatus (names or numbers, any case) first; proof S4.3 (reports with filters) |
| K-2 | MINOR | CONFIRMED | a transfer date filter needs `SubmittedAtUtc` (Drafts never matched before) |
| K-3 | MAJOR | CONFIRMED | person-in-family rule (S4-5) + person usage probe counts stock entries |
| K-4 | MINOR | CONFIRMED | recent activity keeps other ledger sources as «مستند مخزون» |
| K-5 | MINOR | CONFIRMED | store "last receipt" = Submitted Donation/Purchase only |
| K-6 | MINOR | CONFIRMED | adjustment report: old reason aliases accepted, status reads "Confirmed" (S4-3/S4-4) |
No second round: report fixes re-proved by the S4 runner and the broad regression.

## REVIEW S5
Two reviewers (migration safety; code removal parity, comparing to `git show master:`), round 1.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| M-1 | BLOCKER | CONFIRMED | supplier type read dynamically (sup or inv); fresh DB via run.sh migrates (S5-13) |
| M-2 | MAJOR | CONFIRMED | `(x AT TIME ZONE 'Africa/Cairo')::date`; KRR/TRF dates corrected (dev redo); KRR date post-check |
| M-3 | MAJOR | CONFIRMED | pairing on (receipt, product, quantity); post-checks: every ledger row paired, every old line used, serial count |
| M-4 | MAJOR | CONFIRMED | discarded drafts → inactive Drafts (S5-7) |
| M-5 | MAJOR | CONFIRMED | Down refusal widened (S5-8) |
| M-6 | MINOR | CONFIRMED | `NULLIF(BatchNumber,'(none)')` |
| M-7 | MINOR | CONFIRMED | only the current proof stays active |
| M-8 | MINOR | CONFIRMED | (a) CreatedAtUtc fallback; (b) symmetric per-document and per-line checks; (c) recorded: the old transit-loss record is a StockCount (reason 6), not a Loss entry |
| M-9 | MINOR | CONFIRMED | inv_legacy read-only for ams_app (S5-9) |
| R-1 | MAJOR | CONFIRMED | by-family history (S5-10); proof S5.5 |
| R-2 | MAJOR | CONFIRMED | return reason (S5-11); proof S5.5 |
| R-3 | MINOR | DEFERRED | old-permission gates on kitchen-requests / lookups move in S6 (the removal phase) |
| R-4 | MINOR | DEFERRED | R1 "StockReceipt" kind label kept (P1); the web links it to the stock entry page (S8) |
| R-5 | MINOR | CONFIRMED | HasDraftReceipts reworded "submit or delete" (ar/en) |
| R-6 | MINOR | CONFIRMED | stale comments corrected |
| R-7 | MINOR | CONFIRMED | CLAUDE.md INV2-S5: Inventory handler pragmas 5; non-handler list trimmed |
| R-8 | MINOR | PARTLY | sources reads use StockEntry.WarehouseIsKitchenStore now; the remaining old codes move in S6 |
| R-9 | MINOR | CONFIRMED | one SourceDocumentType constant |
No second round: every BLOCKER/MAJOR fix re-proved (scratch Up/Down row hashes, fresh DB run.sh, dev redo, inv2 S5.1-S5.5).

## REVIEW S6
One reviewer (permissions, seed order, codes), round 1.
| Id | Sev | Verdict | Fix / reason |
|---|---|---|---|
| P-1 | MAJOR | CONFIRMED | denies carried before the delete (S6-7); proved on a scratch copy: deny Adjustments.Confirm → deny StockCounts.Submit |
| P-2 | MINOR | CONFIRMED | copy re-run inside the removal (S6-8); proved: HR + Receipts.Create (added after the grants boot) → StockEntries.Create |
| P-3 | MINOR | ACCEPTED | P6 widening recorded (S6-9); doc comment corrected |
| P-4 | MINOR | CONFIRMED | `IAuditable` set-based list names Seed.NeedsCleanupV1 and Seed.InventorySimplifyV1 |
| P-5 | MINOR | CONFIRMED | dead `MapLendable` removed |
| P-6 | MINOR | CONFIRMED | stale comments / crefs / the V3 marker text updated |
| P-7 | MINOR | ACCEPTED | recorded (S6-9) |
No second round: the MAJOR fix is proved directly (scratch boot, marker text quoted in PROGRESS).

## REVIEW S7
One reviewer (read-only, web diff 7a676e6..e394b2c against the API contracts). Fixes in the web commit `INV2-S7: review fixes`.
| # | Finding | Verdict | Action |
|---|---|---|---|
| 1 | Proof attachment offered / removable after Draft → 409 (API `StockEntryAttachments.Allowed`) | CONFIRMED | kinds after Draft = Signature/Other (default Signature); «إزالة» hidden on a Proof after Draft |
| 2 | SupplierReturn batch list ignores the supplier → BatchNotFound | CONFIRMED | `available-stock` with `source=Supplier&supplierId=<header>`; no list until a supplier is chosen |
| 3 | Donation picker = Donor types only; SupplierReturn = Vendor only (API: Donation = any non-Vendor, return = any) | CONFIRMED | Donation searches all types minus Vendor; SupplierReturn has no type filter |
| 4 | Edit drops a Donation's PO link (P4 allows it) | CONFIRMED | `purchaseOrderId` kept for Purchase or Donation |
| 5a | PO prefill not gated, no status check | CONFIRMED | gated like the PO resource (link only without it); not Sent/PartiallyReceived → message, no lines |
| 5b | Kitchen request prefill in any status | CONFIRMED | only Submitted / PartiallyIssued |
| 5c | Return prefill ignores earlier returns → avoidable 409 | DEFERRED | the issue detail has no returned-quantity field; the API's 409 names the cap (P8: no new read in S7) |
| 6 | View keeps the previous entry's request / PO / error | CONFIRMED | reset on id change |
| 7 | Families-served metric capped at 200 | CONFIRMED | shows «n+» when the page did not hold every issue |

## REVIEW S8
Two reviewers (read-only, web diff 57af507..0073e74): counts + cross-links; removal + navigation. Fixes in the web commit `INV2-S8: review fixes`.
| # | Finding | Verdict | Action |
|---|---|---|---|
| A1 | Count 409s `DuplicateLine` / `StockChangedSinceCount` put a product GUID in the banner (API args = ids) | CONFIRMED | the count page maps both codes to the product name (args read, never rendered) |
| A2 | «إضافة صنف» on an opening count adds a (product, no batch) row the API refuses (DuplicateLine) | CONFIRMED | the picker blocks a product that already has a no-batch row or is already added |
| A3 | Batch number / expiry offered on untracked opening rows (API ignores them) | CONFIRMED | only tracked products get them |
| A4 | Family history: supplier source «—» without Suppliers.View; failed read shows the empty text | CONFIRMED | resolveSuppliers; an error state |
| A5 | List «إجمالي الفرق» (signed) vs page «إجمالي الفروق» (absolute) under one name | CONFIRMED | «صافي الفرق» = signed in both; an absolute total is named apart |
| A6 | Home draft row adds counts but links to entries only | CONFIRMED | entries and counts shown separately, each with its own link |
| A7 | Count page: no stale-response guard; filter/page carried between ids | CONFIRMED | guard + reset |
| A8 | Count list search timer not cleared on destroy | CONFIRMED | cleared |
| B1 | Old kitchen issue / kitchen return `?open=` links lose their record | CONFIRMED | legacy rules → the stock entry (same id after S5) |
| B2 | Reports warehouse picker now lists kitchen stores (kind=All reference load) | CONFIRMED | main warehouses only, as before |
| B3 | Family history rows link to entries a keeper can't open (by-family is org-wide, the view is scoped) | CONFIRMED | a link only for a warehouse in the reader's scope |
| B4 | `dEnt` counts Draft KitchenReturn entries twice (also `pendKrr`) | CONFIRMED | Draft total minus Draft KitchenReturn |
| B5 | 27 e2e/cloud scripts use removed screens / routes / permissions | CONFIRMED | ported (`// INV2-S8:`), results in PROGRESS |
| — | Stale comments naming removed permissions | CONFIRMED | updated |


(none)

## SKIPPED PROOFS
- Z: amend without `Batches.OverrideAllocation` (P3) was reasoned, not proved live: no seeded role holds `StockEntries.Amend` without the override permission.
- rd2 8 (SQL command count, Finance list) failed once inside the S6 broad run and passed alone: the count reads the shared API log while the web agent was calling the API - noise, not a regression.
- S5: the pre-fix M-1 failure on a fresh database was traced by the reviewer (SQL order), not re-run; the fixed version is proved.
- P10 production rehearsal: no `../backups/prod-latest.dump` in this container → release-runbook step.

## OPEN QUESTIONS FOR THE OWNER
(none yet)
