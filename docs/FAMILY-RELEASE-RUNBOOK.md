# Families release runbook (FC: rename, case study, needs, export)

The families work ships as **two coupled releases** because FAM (families + members) is already in production (A0
evidence: PR #34 `cf5c1fc` deployed, migrations 60 → 63; PROGRESS `## DEPLOY-FIX-1`). Rule P1 of the run plan: the rename
touches every module and goes first, on its own; the case study, needs and export follow.

| Release | API commit | Web commit | Migrations (in this order) | Catalog |
|---|---|---|---|---|
| **RELEASE 1** — rename, one-request registration, identity, statuses | `809361e` (A1 `6c4bf2c` + the `beneficiaryNumber` extension key) | `f246246` (W1) | `FamilyRenameV1` ×4 (Beneficiaries, Finance, Inventory, Kitchen) | 203 |
| **RELEASE 2** — case study, needs, waiting list, export | the head of API PR #36 (A2–A5 + Z) | the head of web PR #22 (W2–W4 + Z) | `FamilyCaseDataV1`, `ExportNumberSeqV1`, `FCFix2PersonRegisteredOn` (Beneficiaries) | 204 |

Production deploys from `master`: a merge in either repo deploys itself (`docs/DEPLOY-HOSTINGER.md` §5, §9). So:

- **merge out of hours, API first, then the web, with nobody using the app in between;**
- **never merge the full PRs before RELEASE 1 has been verified** — merging PR #36 / #22 as they stand ships both releases at once.

Every command below runs on the VPS from `/opt/ams` unless it says otherwise (`source ./lib.sh` gives `db_psql`).

---

## 0. Before either release (once)

1. **Read** `docs/RUN-STATE.md` (DECISIONS, DEVIATIONS, SKIPPED PROOFS, OPEN QUESTIONS) and `docs/FAMILY-RUN-REPORT.md`.
2. **Answer the open question on the address seed.** `FamilyCaseDataV1` seeds 27 governorates (with their national-id
   code) only. The centres and villages in `docs/ADDRESS-SEED-PROPOSAL.csv` are a proposal: enter the approved ones in
   «الإعدادات › البيانات الأساسية للأسر › المراكز / القرى» after RELEASE 2, or ask for a seed migration.
3. **Custom roles.** RELEASE 2 adds `Inventory.Beneficiaries.Export` and grants it once (`Seed.FamilyExportV1`) to every
   role that already holds `Inventory.Beneficiaries.Update` (Admin, InventoryManager on a standard install). A custom role
   that should export must get it by hand («الأدوار والصلاحيات»). The blank case-study form needs only `View`.
4. **The organisation block on every exported page** comes from four settings (empty = not printed):

   | `.env` key | ASP.NET setting |
   |---|---|
   | `ORGANIZATION_NAME` | `Organization__Name` |
   | `ORGANIZATION_ADDRESS` | `Organization__Address` |
   | `ORGANIZATION_PHONE` | `Organization__Phone` |
   | `ORGANIZATION_REGISTRATION_NO` | `Organization__RegistrationNo` |

   Add them to `/opt/ams/.env` before RELEASE 2 (`deploy/.env.example` shows the shape; `deploy/compose.prod.yml` maps
   them). The Rowad logo is compiled into the API (SHA-256 recorded in PROGRESS `## A4`); nothing to configure.

---

## RELEASE 1 — the rename (API `809361e` + web `f246246`)

### 1.1 Prepare two release branches (a developer, not on the VPS)

```bash
git -C association_api fetch origin && git -C association_api push origin 809361e:refs/heads/family-release-1
```

```bash
git -C association_web fetch origin && git -C association_web push origin f246246:refs/heads/family-release-1
```

Open a PR `family-release-1 → master` in each repo; CI must be green. These are the only PRs merged for RELEASE 1.

### 1.2 Read-only checks on production (before anything else)

Copy `tools/proofs/pre-release-1-checks.sql` from `809361e` to the VPS, then:

```bash
source ./lib.sh && db_psql ams_modular -X -A -t -v ON_ERROR_STOP=1 -f pre-release-1-checks.sql > pre-release-1-checks.txt
```

What each line means — none blocks by itself, but **line 3 must be 0** (`UX_Beneficiaries_IdNumber` would fail to build):

| Line | Meaning |
|---|---|
| 1 `heads per family = n` | `= 1` is normal; `= 0` families get no copied social status (kept in `FamilySocialStatusBackup` as `no-head`, see 1.5) |
| 2 no `IsHead`, has an active «رب الأسرة» | these get the status on the earliest such person (F6 fallback) |
| 3 duplicate `(IdType=1, NationalId)` groups | **must be 0** — fix the duplicates first (correct the wrong number with a PUT, never a delete) |
| 4 `families IsActive=` | becomes `Status` Active / Inactive |
| 5 persons already holding a social status | always 0 before RELEASE 1 |
| 6+ identity quality | counts only; a missing national id becomes «الهوية: ناقصة» on screen, never a refusal on read |

Keep `pre-release-1-checks.txt` with the release record.

### 1.3 The production dump (by hand, kept off the server)

`deploy.sh` takes its own dump, but take one first and copy it off the VPS:

```bash
docker compose -f compose.prod.yml exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -Fc "$POSTGRES_DB"' > backups/pre-family-r1-$(date +%Y%m%d_%H%M).dump
```

### 1.4 The kept-data snapshot, before

From `809361e`, copy `tools/proofs/A1-snapshot.sql` to the VPS:

```bash
source ./lib.sh && db_psql ams_modular -X -A -t -v ON_ERROR_STOP=1 -f A1-snapshot.sql > a1-before.txt
```

It prints, per table, the row count and an md5 of every **kept** column under the names of that moment, plus the
cross-module row counts (sponsorships, borrowers, payees, distributions, returns, meal lines). It writes nothing.

### 1.5 Deploy

Merge `family-release-1` in the **API** repo, wait for the `release` workflow (it deploys `809361e`), then merge the
**web** one. Manual alternative: `./deploy.sh <api-sha-of-the-merge> <web-sha-of-the-merge>`.

### 1.6 After — the data proofs

```bash
source ./lib.sh && db_psql ams_modular -X -A -t -v ON_ERROR_STOP=1 -f A1-snapshot.sql > a1-after.txt && diff a1-before.txt a1-after.txt && echo IDENTICAL
```

**`IDENTICAL` is required.** Then the two values the migration MOVES:

```bash
source ./lib.sh && db_psql ams_modular -X -A -c 'SELECT "Outcome", count(*) FROM ben."FamilySocialStatusBackup" GROUP BY 1 ORDER BY 1'
```

`copied` = the head now holds the family's social status; `no-head` = the family had no head (the value stays in the
backup only); `conflict` = the head already had a different one (never overwritten). Quote the four counts in the release
record. Every `Families.Status` must match the old `IsActive` (Active ↔ true): `IsActive` is now a generated column of
`Status`, so `SELECT count(*) FROM ben."Families" WHERE "IsActive" <> ("Status" <> 4)` must be 0.

### 1.7 Smoke test (RELEASE 1)

`deploy.sh` already ran `checks.sh` (catalog 203, the three Finance money checks). Then, in the browser:

1. `/families` lists the families, with heads and members; an old `/beneficiaries/<id>` link opens `/families/<id>`.
2. «تسجيل أسرة جديدة»: one form, the national id shows date of birth / age / gender as typed; an invalid id is refused.
3. A family's «سجل الأسرة» still shows its history from before the release (audit names mapped on read, F2).
4. As the Accountant and the Storekeeper: their screens work (0 × 403) and the family pickers say «أسرة».

**Rollback (RELEASE 1):** `./rollback.sh <previous-api-sha> pre-<release-api-sha>-<stamp>.dump <previous-web-sha>`
(`docs/DEPLOY-HOSTINGER.md` §6). `FamilyRenameV1.Down()` also restores the family social status from the backup table,
but on production restore from the dump — it is the only path proved end to end.

---

## RELEASE 2 — the case study, needs and export (the full PRs #36 and #22)

Only after RELEASE 1 has run in production for at least a working day without a problem.

### 2.1 Settings

The four `ORGANIZATION_*` keys are in `/opt/ams/.env` (§0.4).

### 2.2 The dump and the snapshot, before

**First, the read-only release-2 check (FC-FIX-1, M1).** From the PR #36 head, copy `tools/proofs/pre-release-2-checks.sql`:

```bash
source ./lib.sh && db_psql ams_modular -X -A -t -v ON_ERROR_STOP=1 -f pre-release-2-checks.sql > pre-release-2-checks.txt
```

It must print `families with DeclaredHouseholdSize outside 1..50|0`. `FamilyCaseDataV1` adds `CK_Families_HouseholdSize`
and stops with «FamilyCaseDataV1: N families have a declared household size outside 1..50 …» on any such row (nothing
limited the size before). Correct each one with `PUT /api/families/{id}` first (BR-007: never delete, never null it by SQL).

```bash
docker compose -f compose.prod.yml exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -Fc "$POSTGRES_DB"' > backups/pre-family-r2-$(date +%Y%m%d_%H%M).dump
```

From the PR #36 head, copy `tools/proofs/A2-snapshot.sql`:

```bash
source ./lib.sh && db_psql ams_modular -X -A -t -v ON_ERROR_STOP=1 -f A2-snapshot.sql > a2-before.txt
```

`ben."FamilyExports"` (the export audit) is insert-only for `ams_app`: `99-grants.sql` revokes UPDATE and DELETE, like
the other ledgers (FC-FIX-1). `FamilyCaseDataV1` is additive (14 new tables, the governorate / income / expense / document-type / need-tree seeds with
fixed ids, `ON CONFLICT DO NOTHING`); `ExportNumberSeqV1` adds `ben.export_number_seq` and `ben."FamilyExports"`. Neither
rewrites an existing column — except the stored `MembersCount` backfill on `Families`, which the snapshot does not cover.

### 2.3 Deploy

Merge PR #36 (API) out of hours; wait for the deploy; merge PR #22 (web). `checks.sh` now expects **catalog 204**
(`deploy/migrate/expect.env`, shipped in the migrate image).

### 2.4 After — the data proofs

```bash
source ./lib.sh && db_psql ams_modular -X -A -t -v ON_ERROR_STOP=1 -f A2-snapshot.sql > a2-after.txt && diff a2-before.txt a2-after.txt && echo IDENTICAL
```

**`IDENTICAL` is required.** Then:

```bash
source ./lib.sh && db_psql ams_modular -X -A -c 'SELECT count(*) AS governorates FROM ben."Governorates"; SELECT count(*) AS roots FROM ben."NeedCategories" WHERE "ParentId" IS NULL; SELECT count(*) AS bad_members FROM ben."Families" f WHERE "MembersCount" <> (SELECT count(*) FROM ben."Beneficiaries" b WHERE b."FamilyId" = f."Id" AND b."Status" = 1)'
```

Expect 27 governorates, 6 seeded roots (طبي, زواج, أجهزة, نجارة, أثاث, صيانة) and `bad_members = 0`.

### 2.5 The export check (RELEASE 2)

1. Open a real family as an InventoryManager → «تصدير» → «ملف الأسرة — بي دي إف»: the file is named
   `ملف-أسرة-BEN_….pdf`, the Rowad logo and the organisation block (§0.4) are on every page, «سري · BEN · EXP · صفحة X من
   Y» in the footer.
2. «وورد» opens in Word with the same content, right-to-left.
3. «استمارة فارغة» from the families list as a Storekeeper downloads (View is enough).
4. As a user without `Members.Health`, the exported file has no «الاحتياجات الطبية» section and no medical line.
5. `SELECT "ExportNumber", "Format", "Template" FROM ben."FamilyExports" ORDER BY "CreatedAtUtc" DESC LIMIT 3` shows the
   three exports; each has its `shared.audit_logs` row.

### 2.6 The image check

CI builds `ams-api` with the Dockerfile on every PR. Before merging PR #36, confirm the PR's `release` (build) job is
green — the image must contain the fonts and run QuestPDF / OpenXml (PROGRESS `## A5`: proved in this run with a local
`docker build` and six exports made inside the container). If CI's image build is red, do not merge.

**Rollback (RELEASE 2):** images only if no migration ran; otherwise `./rollback.sh <release-1-api-sha>
pre-<release-2-api-sha>-<stamp>.dump <release-1-web-sha>`. The Down order would be `FCFix2PersonRegisteredOn`, `ExportNumberSeqV1`, then
`FamilyCaseDataV1` (it drops the new tables and every case-study row entered since — restoring the dump is the safer path).

---

## Release record (fill in)

| Item | RELEASE 1 | RELEASE 2 |
|---|---|---|
| Date / operator | | |
| API sha / web sha deployed | | |
| Pre-checks file kept | | n/a |
| Dump file (off-server copy) | | |
| Snapshot diff | IDENTICAL / … | IDENTICAL / … |
| Social status outcomes (copied / no-head / conflict) | | n/a |
| `checks.sh` | | |
| Smoke / export check | | |
