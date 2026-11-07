# INV2 — Inventory simplification, one-session run (API + web)

## Context
Replace Inventory's nine per-action documents (receipts, distributions, returns, transfers, adjustments, kitchen
issues, kitchen return receipts, proof files) with one `StockEntry` (Receipt/Issue/Transfer + Purpose) and one
`StockCount`, keeping the stock engine, ledger, FEFO, warehouse scope and cross-module events. Spec =
`INVENTORY-SIMPLIFY-PLAN.md` (D1–D10, §2 model, §3 S0–S9), target ERD (bulk parts postponed), prototype HTML.
The user's run prompt adds P1–P11, review-agent rules R1–R7, the data-protection procedure and phase Z
(S9 without the `inv_legacy` drop). Run autonomously, no questions.

## Environment facts found (planning survey)
- Repos are `/home/user/association_api` and `/home/user/association_web` (prompt says `accosiation_api`).
  Both on `claude/festive-mayer-tn3amq` = master (API `4975cf1`, web `7a676e6`, LR merged).
- **Branch**: the harness designates `claude/festive-mayer-tn3amq` in both repos and the git proxy only allows
  that; the prompt asks for `claude/inventory-simplify`. Decision D-RUN-1: work and push on
  `claude/festive-mayer-tn3amq` (already cut from current master), record it in RUN-STATE.
- Only 3 of the 5 sources exist (uploads): PLAN, ERD-AFTER, PROTOTYPE. RECOMMENDATION and WORKFLOW-REVIEW are
  missing → copy the 3 into `association_api/docs/` in S0; record the two missing as DEVIATION (the plan wins anyway;
  current behaviour is read from the code). This corrected plan is copied to `association_api/docs/INV2-RUN-PLAN.md`
  in S0 and committed with INV2-S0; it is the run's source of truth alongside INVENTORY-SIMPLIFY-PLAN.md.
- No dotnet, Postgres down, no docker socket; network to dot.net/nuget OK; `AMS_*` env vars set. Bring-up =
  `scripts/cloud-setup.sh` (SDK, Postgres :5544 via apt cluster fallback, migrations by idempotent scripts, API
  :5280) → `cloud-seed-users.sh` → `cloud-kproof-data.sh` → `cloud-verify.sh`. The cloud dev DB is fresh, so
  "dev" has little document data: the fixture is built in S0 (A1/A2).
- No `../backups/prod-latest.dump` → P10 production rehearsal = SKIPPED PROOF + runbook step. Dumps go to
  `/home/user/backups/` (outside both repos).
- Inventory Application features: Lendings 2.7k lines, Distribution 1.3k, Receiving 1.1k, Reports, Returns,
  Transfers, Adjustments, KitchenIssues, Purchasing, Documents, KitchenReturns. Web: 20 feature folders,
  24 `data/inventory` services. Proof runner: `scripts/kproof/proofs/run.mjs` + per-runner `*.mjs`.

## Run mechanics (every phase)
1. Re-read `docs/INV2-RUN-STATE.md` → `docs/INV2-CONTEXT.md` → plan §3 of the phase → last PROGRESS `## INV2-*`.
2. Implement to the phase's Exit list; grow runner `inv2` (`scripts/kproof/proofs/inv2.mjs`, registered in run.mjs).
3. Gates: `dotnet build Ams.Modular.slnx -warnaserror`, `bash scripts/format-check.sh`, `node scripts/kproof/check-resx.mjs`,
   `check-nameen.sh`, `check-domain-throws.sh`, `check-readiness-lock.mjs`; web: `ng lint`, `ng build`, specs, gates
   (hex/date/nameen). Red gate: 3 attempts → compare on a clean master worktree → pre-existing / BLOCKER.
4. Review agents (S1–S8) in parallel per R1–R7 (read-only briefs with diff range, files to read, accepted
   decisions); verify each finding, fix CONFIRMED with a proof, log in RUN-STATE `## REVIEW <phase>`; max 2 rounds.
5. Update INV2-CONTEXT.md, PROGRESS `## INV2-<phase>` (quoted proofs), CLAUDE.md `## INV2`; one commit
   `INV2-<phase>: <title>`; `git push -u origin claude/festive-mayer-tn3amq`; RUN-STATE (SHA, times).
   Draft PR in API after S1, in web after S7 (mcp__github__create_pull_request, draft), body updated each phase;
   subscribe to PR activity; check CI with the GitHub MCP actions tools.
6. Data-protection procedure (a–d) for S1 and S5 (and S6 seed step): pg_dump → baseline SQL → migrate → verify.sql
   identical checksums → scratch Up/Down. Migration-proof failure = the only hard stop (restore, retry ×3).

## Phases (summary of what each builds)
- **S0** Survey: Explore agents sweep old DbSets/types/routes/permissions/`SourceDocumentType` literals across all
  modules + web → `docs/INV2-TOUCHPOINTS.md` (file → reads/writes → owning session); old handler → gate list in
  INV2-CONTEXT (incl. old-handler paths for `git show master:` review); confirm no external reference to old item
  ids (A6); ContributionKinds consumers (D8/P3); settings read-map (P7). Bring-up + seeding, then the **A1/A2
  fixture through the OLD API** (KPROOF, synthetic, full coverage list) recorded in `docs/INV2-FIXTURE.md` with
  counts per table/status; Products.IsBatchTracked count (S4); THEN `scripts/inv2/baseline/*.sql` + `verify.sql`,
  first dump, baseline. Copy plan to `docs/INV2-RUN-PLAN.md`; RUN-STATE (A1–A7, S1–S7 in DECISIONS);
  CLAUDE.md `## INV2`. No product code.
- **S1** Additive schema + domain: `Inventory.Domain/StockEntries` (StockEntry, StockEntryItem, enums, errors —
  Result-only per DR), StockCount/Item, Attachment; configurations with §2.2 CHECKs, indexes, xmin;
  `Warehouse.RequireReceiving`, `Product.IsBatchTracked` default false (new rows), `ProductBatch.SourceEntryId`,
  `LendableUnit.SourceEntryId`; sequences + `DocumentNumbering` keys; migration `INV2_S1_StockEntries`; resx.
  Proofs: 3 CHECK violations in psql, one old-document smoke each.
- **S2** StockEntry commands/queries under `Features/StockEntries/*`; `StockEntrySubmitter` / `StockEntryCanceller`
  porting ConfirmStockReceipt, ConfirmDistribution+DistributionReallocator, ConfirmKitchenIssue, ConfirmReturn,
  Dispatch/ReceiveTransfer, ReceiveKitchenReturnReceipt, and the Cancel* handlers (keeping fix-id comments,
  lendable rules, PO receiving, VendorReceipt events, season stamping, DS source filter, kitchen-store rules —
  P4: old behaviour wins). New permission constants + `Seed.InventorySimplifyGrantsV1` (add-only, marker,
  storekeeper-of-one-warehouse proof — A5), scope overloads, allocation-preview, attachments. Committed as
  **S2a** (create/update/delete + submit of receipts and issues) and **S2b** (transfers, returns, kitchen-return
  receive, cancel, amend, attachments), review agents after each. All plan-S2 proofs; old runners still green.
  Runbook + PR bodies: "release API and web together; never merge one alone".
- **S3** StockCount (port ConfirmAdjustmentHandler compare-and-set, threshold rule 0=off, untracked oldest-first,
  opening variant, cancel reversal). Proofs from plan S3.
- **S4** Re-wire every touchpoint (kitchen return handler → Draft Receipt/KitchenReturn, kitchen readers, probes,
  family merge, search, documents alias, 13 reports + dashboard, PO receiving, Lending, ReturnableBatchResolver);
  contracts keep shapes (P1); Kitchen and Finance end-to-end flows; reports 200 with/without filters.
- **S5** `INV2_S5_MigrateDocuments` (one transaction, same ids/numbers, ledger SourceDocumentType remap with the
  trigger disabled for that one statement, backfill SourceEntryId, old tables → `inv_legacy`, in-migration
  post-checks) on the S0 fixture. A6 mapping (items from original non-reversal ledger rows; reversals remapped by
  type only; Draft receipts from StockReceiptItems with BatchId null; ProofFileId → Attachments same id). A4: real
  Down (tables back, migrated rows removed, SourceDocumentType restored in the same trigger window, backfill
  cleared) proved Up→Down→baseline identical; forced post-check failure via production's mechanism on scratch
  leaves zero changes; migration DB role/ownership recorded. A3: delete all old features/endpoints/contracts/report
  fragments/probes on the removed DbSets (build green, old routes 404). Prove no number collision with
  IN-/OUT-/TRF-/CNT-. verify.sql diff; re-run S2–S4 proofs; reviewers compare to `git show master:`;
  `deploy/INV2-MIGRATION.md`; P10 rehearsal skipped (no prod dump).
- **S6** Only: `Seed.InventorySimplifyV1` (removes old claims from role claims/user claims/overrides, marker),
  old permission constants, old error codes + resx, unread settings keys, permission table per role, grep proof,
  AMS0002 counts, per-role login. Plus receive the fixture's Dispatched transfer and Pending kitchen return through
  the NEW API.
- **S7** Web (start API from the branch): `data/inventory/stock-entries-api.service.ts` + models from the S2–S6
  contracts; list / full-page form / view per prototype (Playwright screenshots of the prototype into
  `docs/inv2-proto-shots/`, results into `docs/inv2-shots/` at 1440/768/390); IA tab in `core/nav/ia.ts`, routes
  with permission guards; reuse `ams-pager`, `ams-field`, drawers, `ReferenceStore`, error display. Web permission
  mirror: add the new `StockEntries.*` / `StockCounts.*` permissions (A7). Draft PR.
- **S8** Count page, cross-links (family «صرف», kitchen request → issue, kitchen returns receive dialog, PO «استلام»,
  warehouse RequireReceiving toggle, dashboard links), nav, delete old feature folders/services + legacy redirects,
  report registry; permission mirror REMOVES the old permissions (new ones added in S7, A7); lint/build/specs/axe.
- **Z** Full regression both repos; acceptance dry run per role through the web; whole-branch review agents (4 fresh
  lenses); decision check D1–D10/P1–P11; `docs/INV2-RELEASE-RUNBOOK.md` (incl. the later inv_legacy drop SQL, not
  built); `docs/INV2-RUN-REPORT.md`; final PROGRESS/CLAUDE.md/README; PR bodies (stay draft); RUN COMPLETE.

## Owner amendments (override the above; record in RUN-STATE ## DECISIONS as A1–A7, S1–S7)
- A1/A2 Fixture built in S0 through the OLD API right after bring-up + seeding, before any code change, full
  coverage list (receipts incl. PO/ClosedShort/lendable; distributions incl. proof/FEFO split/override/DS source;
  returns; transfers incl. short + TransitLoss; adjustments; kitchen issue/return; merged family if possible),
  listed in `docs/INV2-FIXTURE.md` with counts per table/status; THEN dump + baseline. Not built in S5.
- A3 Old code removal (features/endpoints/contracts/report fragments/probes on removed DbSets) moves to S5 (build
  green, old routes 404 = S5 Exit). S6 = removal seed, constants, error codes + resx, settings, grep, AMS0002 counts.
- A4 Migration safety: prove via production's migration mechanism (deploy/migrate) on scratch that a forced
  post-check failure leaves zero changes; real Down for INV2_S5 proved Up→Down→baseline identical; record the
  migration DB role / ownership of inv."StockTransactions" (else runbook pre-check).
- A5 S2 adds `Seed.InventorySimplifyGrantsV1` (adds mapped permissions only, marker), proved with a storekeeper;
  S6 `Seed.InventorySimplifyV1` only removes old claims.
- A6 Item rows from original ledger rows only (non-reversal); reversals remapped by SourceDocumentType only; Draft
  receipts from StockReceiptItems (BatchId null); ProofFileId → Attachments same id; new item ids after S0 confirms
  no external reference to old item ids.
- A7 Web permission mirror adds new permissions in S7; S8 removes old ones.
- S1 Reviewers from S5 compare against `git show master:<old path>`; S2 runbook + PR bodies: release together;
  S3 commit S2 as S2a (receipts + issues submit) and S2b (rest), reviews after each; S4 IsBatchTracked count
  unchanged across S1; S5 prove no old number collides with IN-/OUT-/TRF-/CNT-; S6 receive the fixture's Dispatched
  transfer and Pending kitchen return through the NEW API after S5; S7 INV2-CONTEXT < 400 lines.

## Absolute limits honoured
No merge/rebase/force-push/master push/ready PR/deploy/prod; no drop of old tables or `inv_legacy`; no Stock or
ledger quantity change (only SourceDocumentType in S5); no permission or integration-event rename; no secrets or
personal data committed; no bulk/packages; Arabic UI only; no tests (proof runner only).

## Verification
Per phase: the plan's Exit list proved by the `inv2` runner against the cloud dev DB (HTTP status + body excerpts
quoted in PROGRESS), psql checks (CHECKs, trigger enabled, checksums identical, row-count mapping), existing
Inventory/Kitchen/Finance/Beneficiaries/Lending runners re-run at S2, S4, S5, S6, Z; web Playwright walkthroughs
with screenshots; CI checked after every push.
