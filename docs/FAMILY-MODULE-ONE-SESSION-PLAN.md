# Families module: the one-session run plan

> **What this is:** the same work as `FAMILY-MODULE-PLAN.md`, rearranged so that **one Claude Code session runs it from start to finish without stopping for the owner**.
>
> **What does not change:** scope, design and rules. `FAMILY-MODULE-PLAN.md` §1–§6 and §9, `FAMILY-FINAL-ERD.md` v4 and `CASE-STUDY-DB-SCHEMA.md` v5 stay the source of truth.
>
> **What changes:**
> - the owner's stop points are replaced by **pre-made decisions** (§2);
> - a red gate is replaced by a **fix-and-continue rule** (§4);
> - the 11 sessions become **10 phases on one branch per repo** (§3).
>
> **The prompt:** `FAMILY-MODULE-ONE-SESSION-PROMPT.md`.

---

## 1. How the run works

| Item | How |
|---|---|
| **Start** | one Claude Code session, opened in the folder that holds both repos (`…\repos\`, with `accosiation_api` and `association_web` inside) |
| **Branches** | `claude/family-module` in each repo, from `master` |
| **Commits** | one commit per phase (10 in all), pushed straight away. A draft PR in each repo is opened after its first phase and updated after every later one. |
| **Checkpoints** | `docs/RUN-STATE.md` in the API repo: the phases done, the current phase and step, the open blockers, and the decisions taken. It is updated after every phase. **After a context compaction, the run re-reads RUN-STATE.md and continues from there.** |
| **Report** | `PROGRESS.md` gets one `## <phase>` per phase with every proof quoted, as before |
| **Order** | the API first (A1–A5), then the web (W1–W4): one switch between repos, and the web always builds on a finished API |
| **End** | both PRs are green and ready for review, plus `docs/FAMILY-RELEASE-RUNBOOK.md`. **The production release stays manual** (merging and deploying are never automated). |

## 2. Decisions made in advance (they replace the owner's stops)

| # | Was a stop for | Decision for the run |
|---|---|---|
| P1 | **R1:** is FAM in production? | Build everything anyway. A0 records the evidence. If FAM is in production, the runbook splits the release in two: first the rename (A1 + W1), then the rest. |
| P2 | Centres and villages to seed | **Seed none.** A0 writes `docs/ADDRESS-SEED-PROPOSAL.csv` (governorate, centre, village, count) from the old addresses, for the owner to approve later. |
| P3 | Missing `SocialStatuses` / `CaseTypes` | Insert only the missing values. Never update or delete existing ones. |
| P4 | PostgreSQL older than 15 (no `NULLS NOT DISTINCT`) | Use a unique index on `COALESCE("BeneficiaryId", '00000000-0000-0000-0000-000000000000')`, with the same partial `WHERE`. Recorded as a deviation. |
| P5 | Packages missing | Add QuestPDF and DocumentFormat.OpenXml through central package management, at the latest stable versions. |
| P6 | Fonts can't be downloaded | Fall back to `@fontsource` woff2 converted to TTF with `fonttools`, with OFL.txt. Recorded. |
| P7 | No Docker / LibreOffice on the machine | Skip only that proof, and list it in the runbook as a release check. The OpenXml validator is still required. |
| P8 | The code differs from the plan | Follow the ERD's intent with the smallest change. Record it under `## DEVIATIONS` in RUN-STATE.md, and continue. |
| P9 | Anything listed in plan §2 | Applied as written. Nothing is reopened. |

## 3. Phases

| Phase | Repo | Content (the detail is in the prompt) | Old sessions |
|---|---|---|---|
| **A0** | both, read only | reconnaissance, the decisions in §2, the risk list, the address proposal, a dev `pg_dump` | FC-A0 + EX-A0 |
| **A1** | api | `FamilyRenameV1`; the rename across all modules; registering a family with its head; identity; statuses; route aliases | FC-A1 |
| **A2** | api | `FamilyCaseDataV1` (all new tables); lookups; address; housing; research; income and expenses; totals; filters | FC-A2 |
| **A3** | api | needs: the tree, needs, lines, documents, line status and waiting, health on every path, lifecycle, the needs filters, the money link | FC-A3 |
| **A4** | api | `BuildingBlocks.Documents`, the dossier query, the PDF, the endpoint, `ExportNumberSeqV1`, the new permission | EX-A1 |
| **A5** | api | DOCX, the form template (filled and blank), sections, Docker | EX-A2 |
| **W1** | web | follow the rename; registering; identity; statuses; members tab; pickers | FC-W0 |
| **W2** | web | Settings (lookups + needs tree), the address block, income and expenses, housing, research, stat cards | FC-W1 |
| **W3** | web | needs tab, line and document drawers, the waiting prompt, the waiting-list page, the families list | FC-W2 |
| **W4** | web | the «تصدير» menu and the blank form | EX-W1 |
| **Z** | both | full regression of every suite, the acceptance dry run on dev (plan §9 items 1–6), the release runbook, the final report | REL (prep only) |

## 4. Fix-and-continue rules (no stopping)

1. **A red gate:** fix it, up to **3 attempts**.
   - If it is still red, check whether it is **already red on master** (run the same check on a master worktree).
   - If it is, record it as pre-existing and continue.
   - If the change caused it and it can't be fixed, record it under `## BLOCKERS` (the error, what was tried, the files), skip only the items that depend on it, and continue with everything else.
2. **A missing tool** (Docker, LibreOffice, pdftotext): install it if one command can. Otherwise apply P7.
3. **A question for the owner:** never asked during the run. Decide by §2 or P8, record the decision, and continue. All the questions go to the final report.
4. **The only hard stop is protecting beneficiary data.** If a migration's proof fails (a count, an md5, `EXCEPT` ≠ 0, a cross-module count):
   - restore the dev database from the phase's dump;
   - fix the migration and retry, up to 3 times;
   - if it still fails, **stop the run**, with RUN-STATE.md and the final report written.
   Data is never risked to keep going.
5. **Never, at any point:**
   - merge, push to master, deploy, or touch production;
   - widen an existing permission;
   - save credentials;
   - commit a dump, a CSV with personal data, or personal data in PROGRESS (counts and hashes only).

## 5. Data protection (every migration)

1. Before the migration: `pg_dump -Fc` of dev to `../backups/<phase>-<timestamp>.dump`, outside both repos.
2. A snapshot: count + md5 of every kept column of `Families`, `Beneficiaries`, `FamilyCaseTypes` and `Attachments` (under their names at that moment), plus the row counts of the cross-module tables.
3. After the migration: the same snapshot, and `EXCEPT` both ways = 0.
4. `Down` is run once on a scratch copy (restored from the dump into `ams_scratch`) and the snapshot is compared again. Then the migration is re-applied on dev.

## 6. Gates per phase

As in `FAMILY-MODULE-PLAN.md` §8, run at the end of every phase:
- **API:** `dotnet build -warnaserror`, format, resx (0 missing), ledger, no pending model changes, and the suites fam, bs, fin5, every module touched, plus the phase's suite (fc1, fc2, fc3, ex1, ex2).
- **Web:** lint, production build, specs, axe, the responsive sweep at 390 / 768 / 1440, w12 for all roles, and the phase's e2e (fcw0, fcw1, fcw2, exw1). The web e2e runs against the API on the branch, started locally against dev.

## 7. What you get at the end

- `claude/family-module` in both repos: 6 API commits (A0 docs + A1–A5) and 4 web commits, two draft PRs with green CI (or the blockers listed);
- `PROGRESS.md` with `## A0` … `## Z`, every proof quoted;
- `docs/RUN-STATE.md` with the final state, `## DECISIONS`, `## DEVIATIONS` and `## BLOCKERS`;
- `docs/ADDRESS-SEED-PROPOSAL.csv`;
- `docs/FAMILY-RELEASE-RUNBOOK.md`: the production steps from plan §7 REL, adapted to R1 and to any skipped proof (Docker, LibreOffice);
- `docs/FAMILY-RUN-REPORT.md`: what was done, the acceptance dry run, the open questions for the owner, the time per phase.

## 8. Before you start it (your part)

1. Both repos are on a clean `master`, pulled.
2. The dev database and its connection string work, and the test users for every role exist (w12 needs them).
3. Copy into `accosiation_api/docs/`:
   - `FAMILY-MODULE-PLAN.md`, `FAMILY-MODULE-ONE-SESSION-PLAN.md`, `FAMILY-FINAL-ERD.md`, `CASE-STUDY-DB-SCHEMA.md`;
   - `FAMILY-PROTOTYPE-DS.html`, `case-study-form.docx`;
   - `export-samples/` (both files).
4. Put `.claude/settings.json` (from the prompt file) in the **parent folder**, so the run isn't stopped by permission prompts.
5. Start Claude Code in the parent folder and paste the prompt. Expect a long run, several hours. Context compactions are handled by RUN-STATE.md.
