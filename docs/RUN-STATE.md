# Families module — one-session run state

> Re-read this file and `docs/FAMILY-RUN-CLOUD-PLAN.md` after any context compaction before doing anything else.
> Never redo a phase listed as done; check its commit exists (`git log --oneline`).

- **Run started:** 2026-11-01 (cloud session, Linux container)
- **Repos / branch:** `association_api` and `association_web`, both on `claude/zen-tesla-fhzde4` (owner override of
  `claude/family-module`)
- **Database:** "dev" = Postgres on localhost:5544 in this container (`scripts/cloud-setup.sh`), database `ams_modular`
- **Dumps:** `/home/user/backups/` (outside both repos, never committed)

## Phases

| Phase | Repo | Status | Commit | Start | End |
|---|---|---|---|---|---|
| A0 | both (docs) | done | ec1fc0a | 2026-11-01 15:45 | 16:06 |
| A1 | api | done | 6c4bf2c | 16:06 | 17:20 |
| W1 | web | done | f246246 (web) | 17:20 | 18:18 |
| A2 | api | done | 562be44 | 18:00 | 18:45 |
| A3 | api | done | 14904d7 | 18:46 | 19:15 |
| A4 | api | done | 570c5ca | 19:16 | 19:55 |
| A5 | api | done | 7f00945 | 19:56 | 20:15 |
| W2 | web | done | 2dd8e80 (web) | 20:16 | 20:40 |
| W3 | web | done | a5cd50c (web) + API fix 66d05db | 20:40 | 21:55 |
| W4 | web | done | aab088e (web) | 20:55 | 21:56 |
| Z | both | done | (the Z commits) | 21:56 | 22:50 |

**RELEASE-1:** API `809361e` (A1 `6c4bf2c` + the `beneficiaryNumber` extension key) · web W1 `f246246` — recorded in both PR bodies (API #36, web #22).

## Current step

**RUN COMPLETE** (2026-11-01), **then FC-FIX-1** (2026-11-02, the review's fixes - PROGRESS `## FC-FIX-1`; owner decisions: M3 keep D-9, H2 fixed reason for sensitive lines). Both PRs stay draft: API #36, web #22. Next: the owner reads `docs/FAMILY-RUN-REPORT.md` and
follows `docs/FAMILY-RELEASE-RUNBOOK.md`.

## DECISIONS

- **F1** (review): the order is A0 → A1 → W1 → A2 → A3 → A4 → A5 → W2 → W3 → W4 → Z. RELEASE-1 = the API A1 SHA plus the
  web W1 SHA.
- **F2** (review): history reads map audit entity names through `AuditEntityNames`. Audit rows written before the release
  with `EntityName='Beneficiary'` mean the family, and `'FamilyMember'` the person. Stored rows are never rewritten.
- **F3** (review, P8 deviation from plan §4): `/api/families/*` is canonical. Persons are nested under
  `/api/families/{familyId}/beneficiaries[/{id}[/status|/waiting]]`. `/api/beneficiaries/*` and `/members` remain as
  family-only aliases for one release.
- **F6** (review): a family's `SocialStatusId` is copied to its active `IsHead` person; failing that, to the earliest
  active «رب الأسرة»; failing that, it stays only in the backup and is counted. A person's non-null value is never
  overwritten. `Down` restores the family column.
- **F7** (review): `UX_Beneficiaries_IdNumber` is a partial index on (`IdType`, `NationalId`) WHERE
  `"NationalId" IS NOT NULL`, with a duplicate check before it is created.
- **F9** (review): seeds use fixed GUIDs and are inserted by SQL with `ON CONFLICT DO NOTHING`. Governorates carry the
  NID governorate code.
- **F10** (review): pins are set per release. After A1, `expect.env` and `cloud-verify.sh` hold the release-1 values;
  A4 sets the final ones (catalog 204, plus `FamilyCaseDataV1` and `ExportNumberSeqV1`).
- **Lookup permission:** `Settings.View` / `Settings.Update` (`BorrowedSettingsPermissions`) is the plan's "lookup
  permission" for Settings CRUD, including the needs tree.
- **case-study-form.docx:** not provided by the owner (not in uploads, not in the repo). The form template follows
  ERD §2 and the prototype's «طباعة الاستمارة» tab (see DEVIATIONS).
- **Review file:** `docs/FAMILY-RUN-CLOUD-PLAN-REVIEW.md` is not in the repo or the uploads. F1–F12 are applied from the
  owner's approval message, as recorded in `docs/FAMILY-RUN-CLOUD-PLAN.md`.
- **P1:** FAM is in production (PR #34 `cf5c1fc` deployed; PROGRESS DEPLOY-FIX-1). The runbook therefore splits the
  release in two: RELEASE 1 (rename = A1 + W1), then RELEASE 2 (everything else).

## DEVIATIONS

- **D-3 (P8):** the family `IsActive` becomes a stored generated column (`"Status" <> 4`), read-only, instead of being dropped. Every existing reader (other modules' link guards, filters) keeps working, and `Status` is the only thing written.
- **D-4:** this container's `AMS_TEST_PASSWORD` has no digit (the policy refuses it). It is derived in memory (the value plus a digit) by `/home/user/runenv.sh`, outside both repos; no value is stored.

- **D-1** (F3): person routes are nested under the family, not `/api/beneficiaries/{id}` as plan §4 has them.
- **D-5 (A1):** the alias routes keep the FAM JSON only on the family GET/PUT/POST (what F3 names); `/members`, restructure, attachments and lookups under `/api/beneficiaries/*` serve the NEW person shapes (RELEASE 1 ships API and web together).
- **D-6 (A1):** a malformed national id is now a 400 (ERD rule 3), no longer a FAM warning; proofs fam A2.4 and rv3 11 updated.
- **D-2:** `case-study-form.docx` is missing, so the form wording comes from ERD §2 and the prototype tab.

- **D-7 (W1):** the web keeps its internal TS folder and class names from the FAM era (`features/beneficiaries`,
  `BeneficiariesApiService`, …); every route, body key and label a user or the API sees is the families naming. Renaming the
  folders buys nothing and would double the review diff.
- **D-8 (A2):** D6 (governorate required on create) is enforced on the canonical `POST /api/families` only; the one-release
  FAM alias `POST /api/beneficiaries` and its PUT keep working without the address (the alias PUT keeps the stored address).
- **D-9 (A2/A3):** when people move (move / split / merge) their own needs and money lines follow them; family-level ones stay
  where they were recorded (a merge's inactive source keeps them as history). Aggregate counts/costs of sensitive needs are
  part of the family totals (numbers only, never the text) — F4's list (attachments, download, history, search, CSV,
  notifications) is applied in full.

- **D-10 (A4):** the export is audited by a `ben."FamilyExports"` row (`IAuditable`, its insert writes the
  `shared.audit_logs` row), created by `ExportNumberSeqV1` together with the sequence. The plan names the migration
  "sequence only", but the audit trail records entity changes only (B18: `AuditLog.Record` is internal by design).
- **D-11 (A4, P6):** fonts from `@fontsource` woff2 → TTF (fonttools), Arabic + Latin subsets merged; the Google Fonts
  repository was blocked (403) from this environment.

- **D-12 (A5):** the case-study form marks a box with «[×]» / «[  ]» and a plain section with «•»: the embedded OFL font
  subsets have no ☑/☐/■ glyph, and QuestPDF (2026.9) refuses text with a missing glyph rather than substituting.
- **D-13 (A5):** the PDF and the DOCX are drawn from ONE format-neutral `DocumentModel` (two renderers in
  `BuildingBlocks.Documents`) instead of four template-specific renderers - the "same strings" requirement holds by
  construction.

- **D-14 (Z, a fix):** ERD rule 6 was not applied by A2's totals (a Deceased / Left person's money lines and needs were
  counted). Fixed in `66d05db` (`FamilyTotalsService`), proof `fc2 2.8`.
- **D-15 (W3):** «قائمة الانتظار» is a tab of «الأسر والمستفيدون» (`/families?tab=waiting`, with the bell badge), not a
  `/waiting-list` page — the web's IA rule: a new screen is a tab, never a new top-level route.
- **D-16 (W4):** the export format names are written «بي دي إف» / «وورد» so the Arabic-only rule holds with no exception.
- **D-17 (W2):** the needs-tree card shows each node's rules and children but not «مستخدمة في بنود» (a usage count): the
  tree contract has no such field.
- **D-18 (W3):** a line's status is changed from a «الحالة» button that opens the need drawer (with the waiting prompt),
  not an inline select in the table — the prompt needs a reason and the two marks.
- **D-19 (FC-FIX-2, owner decision):** a Fulfilled or Cancelled need line MAY be reopened (ERD rule 10 says "locked except
  the notes"). When the person already has another open need under the same root, the reopened line moves into it and the
  emptied need goes (its documents follow), so `UX_Needs_OneOpenPerRoot` never fires.
- **D-20 (FC-FIX-2):** the person foreign keys of needs, money lines and attachments stay `ON DELETE RESTRICT` (schema v5
  writes NO ACTION). Safe because every delete path now removes the dependents first (the family delete, rule 16) or
  refuses with a usage list (the person delete).
- **D-21 (FC-FIX-2):** list and family-page layout follow the web's hub IA rule, not the prototype pixel for pixel: no
  avatar / address / per-person columns or five KPI cards in the list; «تغيير حالة الأسرة» and «تصدير» stay on the
  «البيانات العامة» tab; tab names and order unchanged. Recorded, not built.
- **D-22 (FC-FIX-2d):** no `pg_trgm` index for the family search yet. Tested in a rolled-back transaction with GIN trigram
  indexes on `Families.NameAr` / `Beneficiaries.FullNameAr`: the planner keeps the sequential scan (3 ms on 1,314 families) -
  the search's OR + EXISTS shape doesn't use them. The extension is available (dev PG16, prod `postgres:17`); add it with a
  search rewritten to a UNION of per-column matches when the volume needs it.
- **D-23 (FC-FIX-2d):** no new `shared.audit_logs` index and no UNION ALL history query. `EXPLAIN ANALYZE` of the history
  query shows a BitmapOr of four index scans on the existing `ix_audit_logs_entity (entity_name, entity_id)` - the `LIKE`
  case-type prefix included (rewritten to a range) - 0.9 ms. `take` stays the fixed 500.

## PRE-EXISTING (red on master too)

- `bs A6.1`: `/api/kitchen/reports/production//csv` returns 404 on a fresh database with no production order (data-dependent). Master `964f60a`: 93/94.

## PRE-EXISTING (continued)

- **w12 (W1):** 3 «Arabic-only» failures on one purchase-order drawer (PO_000007): its stored cancel reason is proof text
  («RV3 legit», «discard, draft») written by the rv3 runner without a KPROOF prefix — stored data, not the families change.

- `ds C1` fails only when another runner first receives vendor stock into the same fixture warehouse (rv3 before ds); `ds` alone 11/11. Ordering data, not code.

- **fin11 8 (Z), date-dependent:** the proof picks k ≥ 2 days back with a day ≤ 28 and assumes k < 5 (the grace). On the
  2nd of a month after a 31-day month (Cairo date — the run crossed midnight Cairo at 22:00 UTC) the loop reaches k = 5,
  so the «grace 5 → Regular» literal reads Late. A test-design edge in the loans proofs, not touched by the families work.
  **Fixed (DR):** the «Regular» check now uses grace `max(5, k + 1)`, always above k; checked over every date of
  2026–2027 (the old rule failed on 14 of them) and passed live on 2026-11-02 (k = 5, grace 6).
- **bsw0 (web):** the calendar dialog on `/finance/transactions` — pre-existing since DF-W1 (recorded at FAM-W4).

## BLOCKERS

_none yet_

## SKIPPED PROOFS

_none yet_

## OPEN QUESTIONS FOR THE OWNER

- Approve `docs/ADDRESS-SEED-PROPOSAL.csv` (centres and villages), written in A0.
