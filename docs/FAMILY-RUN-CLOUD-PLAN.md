# Families module: the one-session run (A0 → Z), adapted to this cloud session

## Context
The owner wants the whole families change built in both repos in one run, following
`FAMILY-MODULE-ONE-SESSION-PLAN.md` and its prompt. The specification is `FAMILY-MODULE-PLAN.md`, `FAMILY-FINAL-ERD.md`
v4 and `CASE-STUDY-DB-SCHEMA.md` v5. The UI is `FAMILY-PROTOTYPE-DS.html`, and the export layout is the BEN_000101 PDF/DOCX
samples. The Needs v2 review is settled: H1–H6 are accepted exactly as schema v5 writes them.

The work: the family table becomes `ben.Families` and the person table becomes `ben.Beneficiaries`. On top of that come
registration in one request, identity rules, statuses and waiting, the case-study data (address, housing, research,
income and expenses), the needs tree, needs, lines and documents, and a PDF/DOCX export with the Rowad branding.

## Owner answers and session overrides (recorded in RUN-STATE ## DECISIONS)
- Run every phase: A0, A1–A5, W1–W4, Z, without stopping. Apply the prompt's absolute rules, the no-stop policy and
  P1–P9.
- **Branch `claude/zen-tesla-fhzde4`** in both repos, not `claude/family-module`. Each repo gets one draft PR, which is
  never merged and never marked ready.
- **Database:** Postgres on localhost:5544 in this container, set up by `scripts/cloud-setup.sh` (it also installs the
  .NET 10 SDK and dotnet-ef, which are missing now), with test data from `cloud-seed-users.sh` and
  `cloud-kproof-data.sh`, plus `scripts/fam/seed-pre-a1.mjs` for FAM data. "dev" means this database. Dumps go to
  `/home/user/backups/`, outside both repos.
- The paths are `association_api` and `association_web` (the prompt misspells the first). The source documents are
  copied into `association_api/docs/`, with the samples under `docs/export-samples/`.
- **`case-study-form.docx` was not provided.** The form template follows the prototype's «طباعة الاستمارة» tab and ERD
  §2 (plan §5 already names that tab as the layout reference). This is recorded as a deviation.

## What A0's groundwork already found (to be quoted with file:line in PROGRESS ## A0)
- **FAM is in production** (PR #34 `cf5c1fc` deployed, migrations 60→63; PROGRESS DEPLOY-FIX-1). P1 applies: the
  runbook splits the release into two, rename (A1 + W1) first and the rest second.
- **Current shapes:**
  - `Beneficiary` (the family) has a required `SocialStatusId`, a single-string `Address` and a live `IsActive`.
  - `FamilyMember` uses `MemberNumber` (prefix BEN_FAM, 6 digits) and has `NationalId`/`DateOfBirth`/`Gender`, health
    fields, `Status`, and relations 1..12.
  - The sequences are `ben.ben_number_seq` (BEN, 4 digits) and `ben.ben_fam_number_seq`, through `DocumentNumbering`.
  - The latest Beneficiaries migration is `FamiliesV1`. QuestPDF and OpenXml are absent. Central package management is
    on.
- **Impact counts:**
  - Finance: 31 files using `BeneficiaryId` and 9 using `MemberId` (Sponsorship, SponsorshipEvent, Borrower,
    `FinancialTransaction.PayeeBeneficiaryId`).
  - Inventory: 20 files (Distribution, StockReturn).
  - Kitchen: 12 files (MealDistributionLine).
  - The web: data/beneficiaries plus about 20 consumer files.
  - These all go into `docs/RENAME-IMPACT.md`.
- **Pinned counts:** catalog 203 → 204 with `Inventory.Beneficiaries.Export`. It is pinned in `scripts/kproof/proofs/lib.mjs`,
  `scripts/cloud-verify.sh`, `deploy/migrate/expect.env`, the web's `core/permissions/permissions.ts` and
  `BeneficiariesPermissionSource.ExpectedCount` (9 → 10).

## Review revisions F1–F12 (owner, applied)
`docs/FAMILY-RUN-CLOUD-PLAN-REVIEW.md` is not in the repo or in the uploads, so I am applying the F1–F12 summary from the
owner's message. RUN-STATE records that the file was missing.

- **F1 Order:** A0 → A1 → **W1** → A2 → A3 → A4 → A5 → W2 → W3 → W4 → Z. RELEASE-1 = the API A1 SHA + the web W1 SHA,
  recorded in RUN-STATE and in both PR bodies. W1 runs against the A1 API build only.
- **F2 Audit names:** an `AuditEntityNames` mapping applied when history is read. Every history query uses it, so audit
  rows written before the release show in the family history and the person history. Stored rows are never rewritten.
- **F3 Routes:** `/api/families/*` is canonical. Persons are nested under
  `/api/families/{familyId}/beneficiaries[/{id}[/status|/waiting]]`. `/api/beneficiaries/*` and `/members` are
  family-only aliases. This differs from the plan's `/api/beneficiaries/{id}` for persons and is recorded as a P8
  deviation.
- **F4 Health:** rule 13 is extended.
  - Without `Members.Health`, the attachment list AND the download hide documents of sensitive needs (the download
    returns 404).
  - History and audit reads redact sensitive need entities («بيانات صحية مخفية»).
  - Search, CSV and notifications never carry sensitive line text.
- **F5 Seeds and checks:**
  - a) `scripts/fc/seed-edge-pre-a1.mjs` seeds every edge case: a family with no head, a family with two heads (if
    possible), `IsActive=false`, no NID, an invalid NID, a typed DOB that differs from the NID, attachments, case types,
    and one row in EVERY renamed cross-module table (sponsorship `MemberId`, borrower, payee, distribution, return, meal
    line). A0 quotes a count ≥ 1 per case.
  - b) The snapshot SQL is read-only and holds no hard-coded numbers.
  - c) `tools/proofs/pre-release-1-checks.sql` checks: heads per family, NID duplicates under (IdType, NationalId),
    `IsActive` counts, and persons who already hold a `SocialStatusId`.
- **F6 Head rule for social status:** the active `IsHead` person, else the earliest active «رب الأسرة», else the value
  stays in the backup and is counted. A person's non-null value is never overwritten. `Down` restores the family column.
- **F7 NID index:** `UX_Beneficiaries_IdNumber` is partial (`WHERE "NationalId" IS NOT NULL`), with a duplicate
  pre-check before it is created.
- **F8 Totals:** always recomputed from the source rows in the same transaction, under the family advisory lock 0x424C.
  fc2 proves that 10 parallel line writes leave the stored totals equal to a fresh SUM.
- **F9 Seed IDs:** the seeds use fixed GUIDs, inserted by SQL with `ON CONFLICT DO NOTHING`. Governorates carry the NID
  governorate code. fc2 proves the GUIDs are identical after Up/Down/Up on `ams_scratch`.
- **F10 Pins per release:** after A1, `expect.env` and `cloud-verify.sh` hold the release-1 values. A4 sets the final
  values: catalog 204, `ExportNumberSeqV1`, `FamilyCaseDataV1`, in `expect.env`, `cloud-verify.sh`, `lib.mjs`,
  `permissions.ts` and `ExpectedCount`. Z checks the pins both at RELEASE-1 and at HEAD.
- **F11 Sample family:** `scripts/fc/seed-sample-family.mjs`, idempotent and through the API. It grows with each
  phase: people (A1), money (A2), needs (A3).
- **F12 Runtime proof:** if Docker can't run, `dotnet publish -c Release -r linux-x64` for the Dockerfile's OS family,
  then run it and produce a PDF and a DOCX through the endpoint. Any native assets the base image needs (musl /
  NoDependencies) are added and recorded. `docker build` stays a runbook check.
- **Additional fc1 proofs:**
  - audit rows written before the migration show in both histories;
  - the old web's family GET/PUT works through the aliases;
  - the four social-status counts are quoted (copied / no head / conflicts / backup).
- **W3 e2e:** without Health, no medical document appears in the Attachments tab, and the history shows the redaction
  label.
- **Z runbook:**
  - RELEASE 1: run `pre-release-1-checks.sql` on production, take a production `pg_dump`, run the snapshot proofs,
    deploy the API, then the web, then smoke-test.
  - RELEASE 2: the rest, with its migration proofs, the `Organization__*` settings and an export check.
  - Also: grant `Inventory.Beneficiaries.Export` to custom roles; CSV column order unchanged; the audit-name note;
    a `docker build` check.
- **Decisions to write first in RUN-STATE ## DECISIONS:** F1, F2, F3 (P8), F6, F7, F9, F10; `Settings.View`/`Update` is
  the plan's lookup permission; `case-study-form.docx` was not provided, so the form follows ERD §2 and the prototype
  tab (a deviation).
- **The API is restarted from the latest build before every web e2e.**

## Rename design (A1), taking the A0 risks into account
- **One migration per DbContext, all named `FamilyRenameV1`**: Beneficiaries (`ben` renames plus the data moves); Finance,
  Inventory and Kitchen (column renames only, `RenameColumn` and never drop/add). They are applied in `SchemaOrder`.
  The FK and index names are renamed too, so EF reports no pending model changes.
- **What is not renamed:**
  - the events `FamilyMembersMoved`/`FamilyMerged` (K0 rule), which only gain new fields beside the old ones;
  - the advisory-lock tags: 0x424C stays the family link key, 0x464D the person link key;
  - `ben."FamilyEvents"`, so `99-grants.sql` and `check-ledgers.sh` stay valid;
  - existing `StoragePath` values;
  - the sequence names (only the C# constants move).
- **Audit trail:** `shared.audit_logs.EntityName` is the CLR name, so `Beneficiary` would mean two different things.
  Decision: the person entity class becomes `Beneficiary` and the family class `Family`. A0 records the cut-over date,
  and the runbook says rows older than the release with `EntityName='Beneficiary'` mean the family. No history is
  rewritten (BR-007).
- Permission codes stay as they are. Only their Arabic labels change («الأسر / المستفيدون»).
- **Old routes** (`/api/beneficiaries`, `/members`, …) stay as aliases mapped onto the same handlers for one release.
  `/api/beneficiaries/{id}` resolves to a person first; a family id is still answered by the alias.

## Phases (the detail is in the prompt; each phase = implement → gates → PROGRESS → one commit → push)
| Phase | Key files / reuse |
|---|---|
| A0 | Install the env (cloud-setup), seed data, take the first dump. Write `docs/RENAME-IMPACT.md`, `docs/ADDRESS-SEED-PROPOSAL.csv` and `docs/RUN-STATE.md`. Docs-only commit. |
| A1 | `Beneficiaries.Domain` (Family, Beneficiary), configs, `BeneficiariesDbContext`, contracts (`IFamilyDirectory`, `FamilyLinkGuard`, `IFamilyUsageProbe`, `IBeneficiaryUsageProbe`), the 3 other modules' entities and DTOs, endpoints, `InventoryRoleSeeder`. Reuses `EgyptianNationalId` (SharedKernel) and `FamilyMemberWriter`'s NID lock. Suite `fc1.mjs`. |
| A2 | `FamilyCaseDataV1` (every new table plus the seeds from schema v5), lookup CRUD in the existing FAM lookup shape (`Settings.View`/`Update`), address, housing, research, incomes/expenses, and a totals recomputer service. Suite `fc2.mjs`. |
| A3 | The need tree, needs, lines, derived status, costs, waiting, documents through the existing attachment pipeline (`Attachments.cs`, `FileSignatures`, `AttachmentUploadState`), health gating on every path, lifecycle hooks in `FamilyMembers`/`Restructure`, list filters. Suite `fc3.mjs`. |
| A4 | `BuildingBlocks.Documents` (QuestPDF via `Directory.Packages.props`, the logo copied byte-for-byte with SHA-256 recorded, Tajawal and Inter TTF + OFL), the dossier query and PDF, `ExportNumberSeqV1`, the export endpoint (`Cache-Control: no-store`, RFC 5987, rate limit, audit). Suite `ex1.mjs`. |
| A5 | DOCX (OpenXml, Arial, `BidiRuns`), the form template filled and blank, sections, a PDF and DOCX produced inside the Docker image, the OpenXml validator, LibreOffice renders. Suite `ex2.mjs`. |
| W1 | The data layer moves to `data/families`, routes `/families` with legacy redirects (`core/router/legacy-map.ts`), `ia.ts`/`app.pages.ts`, a one-form registration replacing the 3-step `family-create`, the status and waiting drawers, pickers saying «أسرة». e2e `fcw0.mjs`. Web draft PR. |
| W2 | Settings «الأسر» (the lookups plus a new tree component in `ui/`), the shared address block, the income and expense lists, housing, research, stat cards (`ui/stat-card`). e2e `fcw1.mjs`. |
| W3 | The needs tab (cards, lines, the line drawer and document drawer via `ui/drawer`, `ui/file-drop`), the waiting prompt, the waiting-list page with a nav badge, the families list's filters (`PagingQuery`). e2e `fcw2.mjs`. |
| W4 | The «تصدير» menu (`ui/menu-button`, `core/http/download.ts` `downloadFile`), the section dialog, the blank form. e2e `exw1.mjs`. |
| Z | Full regression, the plan §9 dry run, the R1–R15 matrix, `FAMILY-RELEASE-RUNBOOK.md` (a split release), `FAMILY-RUN-REPORT.md`, final PR bodies, RUN-STATE "RUN COMPLETE". |

## Data protection (A1, A2, A4): the prompt's procedure a–d
`tools/proofs/<phase>-snapshot.sql` (committed) records the count and md5 of every kept column, plus the per-table
cross-module counts. EXCEPT both ways must be 0. Up/Down is run on `ams_scratch`. On a failure: restore, fix and retry
three times, then hard-stop.

## Verification
- **API gates:** `dotnet build Ams.Modular.slnx -warnaserror`, `bash scripts/format-check.sh`,
  `node scripts/kproof/check-resx.mjs Beneficiaries Finance Inventory Kitchen`, `deploy/migrate/check-ledgers.sh`,
  `dotnet ef migrations has-pending-model-changes` per context, and `node scripts/kproof/proofs/run.mjs fam bs fin5 …`
  plus each phase's suite. `cloud-verify.sh` counts are updated to 204.
- **Web gates:** `npm run lint`, `npm run build`, `npm test`, the hex/date/nameen gates, and the e2e in `e2e/cloud`
  (axe, `responsiveSweep` at 390/768/1440, `w12.mjs` per role), run against the branch API on :5280 and `ng serve`
  on :4200.
- **Export:** `pdftotext`/`pdfimages`/`pdftoppm`, the OpenXml validator, a `soffice` headless render, a Docker
  production image build.
