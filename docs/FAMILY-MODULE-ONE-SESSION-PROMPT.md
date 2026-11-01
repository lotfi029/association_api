# Claude Code prompt: the whole families module in one session

> **Plan:** `FAMILY-MODULE-ONE-SESSION-PLAN.md`. The design is in `FAMILY-FINAL-ERD.md` v4 and `CASE-STUDY-DB-SCHEMA.md` v5. Scope, endpoints, web and export are in `FAMILY-MODULE-PLAN.md` §1–§6.
>
> **Three parts:** the setup (1), the launch (2), and the prompt to paste (3).

---

## 1. Setup: `.claude/settings.json` in the parent folder (`…\repos\`)

This keeps the run from stopping on permission prompts, and still blocks the forbidden actions.

```json
{
  "permissions": {
    "defaultMode": "acceptEdits",
    "allow": [
      "Read", "Edit", "Write", "Glob", "Grep", "TodoWrite", "Task",
      "Bash(dotnet:*)", "Bash(npm:*)", "Bash(npx:*)", "Bash(ng:*)", "Bash(node:*)",
      "Bash(git status:*)", "Bash(git diff:*)", "Bash(git log:*)", "Bash(git add:*)", "Bash(git commit:*)",
      "Bash(git checkout:*)", "Bash(git switch:*)", "Bash(git branch:*)", "Bash(git worktree:*)",
      "Bash(git fetch:*)", "Bash(git pull:*)", "Bash(git stash:*)", "Bash(git rev-parse:*)", "Bash(git show:*)",
      "Bash(git push -u origin claude/family-module)", "Bash(git push origin claude/family-module)",
      "Bash(gh pr create:*)", "Bash(gh pr edit:*)", "Bash(gh pr view:*)", "Bash(gh pr checks:*)", "Bash(gh run:*)",
      "Bash(psql:*)", "Bash(pg_dump:*)", "Bash(pg_restore:*)", "Bash(createdb:*)", "Bash(dropdb ams_scratch:*)",
      "Bash(docker:*)", "Bash(soffice:*)", "Bash(libreoffice:*)", "Bash(pdftotext:*)", "Bash(pdfimages:*)",
      "Bash(pdftoppm:*)", "Bash(pip:*)", "Bash(python:*)", "Bash(python3:*)", "Bash(sha256sum:*)",
      "Bash(curl:*)", "Bash(ls:*)", "Bash(cat:*)", "Bash(mkdir:*)", "Bash(cp:*)", "Bash(mv:*)",
      "Bash(find:*)", "Bash(grep:*)", "Bash(wc:*)", "Bash(head:*)", "Bash(tail:*)", "Bash(sed:*)", "Bash(date:*)"
    ],
    "deny": [
      "Bash(git push origin master:*)", "Bash(git push origin main:*)", "Bash(git push --force:*)",
      "Bash(git push -f:*)", "Bash(git merge:*)", "Bash(git rebase:*)", "Bash(git reset --hard:*)",
      "Bash(gh pr merge:*)", "Bash(gh pr ready:*)", "Bash(dropdb ams:*)", "Bash(rm -rf:*)"
    ]
  }
}
```

**Adjust it to your machine:**
- If your dev database isn't called `ams`, change `dropdb ams:*` to your real name, so it can never be dropped.
- If you run in PowerShell, add `Bash(pwsh:*)`.

## 2. Launch

```bash
cd D:\Freelance\Association\repos
claude --permission-mode acceptEdits
```

Then paste the block in §3 as the first message. If the run is interrupted, start a new session in the same folder with:

> `Continue the families run: read accosiation_api/docs/RUN-STATE.md and accosiation_api/docs/FAMILY-MODULE-ONE-SESSION-PLAN.md, then resume from the recorded phase and step under the same rules.`

---

## 3. The prompt

```
FAMILIES MODULE — ONE-SESSION RUN. You will implement the whole families / beneficiaries / case-study data / needs /
export change in BOTH repos (./accosiation_api — .NET 10 modular monolith + PostgreSQL; ./association_web — Angular)
from start to finish IN THIS SESSION, WITHOUT STOPPING to ask me anything. I am not watching. Decide by the rules
below, record every decision, and keep going until phase Z is done.

═══ SOURCES (read in full before anything else; they are in accosiation_api/docs/) ═══
 - FAMILY-MODULE-ONE-SESSION-PLAN.md — how this run works: phases, pre-made decisions P1–P9, fix-and-continue rules.
 - FAMILY-MODULE-PLAN.md — scope §1, decisions §2, migrations §3, API §4, web §5, export §6, gates §8, acceptance §9.
 - FAMILY-FINAL-ERD.md (v4) — the model, rules 1–17, the requirements check R1–R15.
 - CASE-STUDY-DB-SCHEMA.md (v5) — the DDL, seeds, enums, handler checks.
 - FAMILY-PROTOTYPE-DS.html — the UI to reproduce (open it with Playwright and click every view, tab, drawer and the
   Settings tree; take screenshots into docs/proto-shots/ for reference).
 - export-samples/ملف-أسرة-BEN_000101.pdf and .docx — the export layout. case-study-form.docx — the paper form.
 - Both repos' CLAUDE.md and the last sections of PROGRESS.md (conventions, suites, gates).

═══ RUN MECHANICS ═══
 1. Branch claude/family-module from an up-to-date master in EACH repo. All work goes there.
 2. Create a TodoWrite list with every phase (A0, A1, A2, A3, A4, A5, W1, W2, W3, W4, Z) and its numbered steps.
 3. Keep accosiation_api/docs/RUN-STATE.md current: phases done (with commit SHAs), current phase + step, ## DECISIONS,
    ## DEVIATIONS, ## BLOCKERS, ## SKIPPED PROOFS, ## OPEN QUESTIONS FOR THE OWNER, start/end time per phase.
    Update it at the end of every step that changes state, and ALWAYS before a long command.
 4. CONTEXT: when your context is compacted or you are unsure where you are, re-read RUN-STATE.md and the plan section
    of the current phase before doing anything else. Never redo a phase recorded as done; verify its commit exists.
 5. Per phase: implement → run the gates → write PROGRESS.md `## <phase>` (every proof quoted: commands, counts, md5,
    HTTP status + body excerpts, test totals, timings) → ONE commit "<phase>: <summary>" → push → update RUN-STATE.
    After the first API phase open a DRAFT PR in accosiation_api; after W1 open a DRAFT PR in association_web; update
    each PR body after every later phase (phase list, proofs summary, blockers). Check CI with gh after each push; if
    CI fails, fix it in the next commit of the same phase or record it.
 6. Use sub-agents (Task) for broad read-only searches (rename impact, web file inventory) to save context; do the
    edits yourself.

═══ ABSOLUTE RULES ═══
 - NEVER merge, push master/main, force-push, rebase shared branches, mark a PR ready, deploy, or connect to production.
 - NEVER widen an existing permission. The only new permission is Inventory.Beneficiaries.Export.
 - NEVER save credentials, connection strings or tokens to any file you commit.
 - NEVER commit a database dump, a CSV containing personal data, or personal data in PROGRESS/RUN-STATE (counts,
   hashes and synthetic test data only). Dumps go to ../backups/ (outside both repos).
 - Health data (medical roots, lines, documents, links, export section 5) only with Members.Health — on EVERY path.
 - UI text Arabic only; design tokens and existing ui/ components only; no new colours or fonts in the web.
 - Integration events are never renamed; new fields are added beside the old ones.

═══ NO-STOP POLICY ═══
 - Never ask me a question. For anything the docs don't settle: decide by plan P1–P9, else follow the ERD's intent
   with the smallest change (P8); write it under ## DECISIONS or ## DEVIATIONS with file:line; continue.
 - Red gate: up to 3 fix attempts. Still red → run the same check on a clean master worktree
   (git worktree add ../_master master). Red there too → "pre-existing", record, continue. Caused by us and
   unfixable → ## BLOCKERS (error, attempts, files), skip only what depends on it, continue with the rest.
 - Missing tool: install it if one command does it (pip, npm, apt/winget/choco if allowed); else skip only that
   proof, record it under ## SKIPPED PROOFS and in the runbook as a release check.
 - THE ONLY HARD STOP — data protection: if a migration proof fails (count, md5, EXCEPT ≠ 0, cross-module counts),
   restore dev from the phase dump, fix, retry (max 3). If it still fails: write RUN-STATE + docs/FAMILY-RUN-REPORT.md
   explaining exactly why, commit the docs only, and end the run. Never trade data for progress.

═══ DATA PROTECTION PROCEDURE (every migration: A1, A2, A4) ═══
 a. pg_dump -Fc dev → ../backups/<phase>-<yyyyMMdd-HHmm>.dump; quote its size.
 b. Snapshot SQL (save it as tools/proofs/<phase>-snapshot.sql — the SQL is committed, its output is not): count + md5
    of every kept column of the family, person, case-type and attachment tables (under their names at that moment),
    and row counts of every cross-module table that references them. Quote the results.
 c. Apply the migration on dev; run the snapshot again; EXCEPT both ways over the kept columns = 0; quote.
 d. Restore the dump into ams_scratch, apply Up then Down there, compare with the pre-snapshot; quote; drop
    ams_scratch. Then dev stays on Up.

═══════════════════════════════ PHASES ═══════════════════════════════

── A0 · Reconnaissance (both repos, NO product code, NO migration) ──
Write PROGRESS ## A0 (in accosiation_api), quoting file:line for every claim:
 1. R1: is FAM (families + members) deployed to production? Evidence: tags, deploy runs, PROGRESS. Apply P1.
 2. Rename impact table "file → what changes" for every reference to ben."Beneficiaries" (the family),
    ben."FamilyMembers", BeneficiaryNumber, MemberNumber, BeneficiaryCaseTypes, BeneficiaryAttachments, every
    cross-module BeneficiaryId (Finance sponsorships/payee/loans, Inventory distributions/returns, Kitchen meal lines)
    and sponsorship MemberId: entities, EF configs, contracts (IBeneficiaryDirectory, BeneficiaryLinkGuard,
    IBeneficiaryUsageProbe, IFamilyMemberUsageProbe), events, routes, seeders, test data, CSV, global search, and the
    web data layer, routes and labels. Save it as docs/RENAME-IMPACT.md (committed).
 3. Conventions: enum storage; PostgreSQL version on dev (apply P4 if < 15); number sequences; the audit API; the
    current-user display name; the attachment upload/download pipeline (sniffing, limits, storage); rate limiter;
    Dockerfile base image; how the API is started locally for the web e2e; test users per role.
 4. Dev data (read-only SQL, counts only): CaseTypes / SocialStatuses vs the schema seeds; national-ID quality
    (missing, not 14 digits, invalid date, typed DOB ≠ derived); families with IsActive=false; governorate names found
    in the free addresses. Write docs/ADDRESS-SEED-PROPOSAL.csv (governorate, centre, village, count — place names
    only, no person data) per P2.
 5. Packages present (QuestPDF, DocumentFormat.OpenXml, SkiaSharp) and versions; tools present (docker, soffice,
    pdftotext, pdfimages, psql/pg_dump versions).
 6. Permission catalog count; roles with Inventory.Beneficiaries.Update and Members.Health.
 7. Risks/conflicts with ERD v4, each with the decision taken (P1–P9).
 8. Take the first dev dump (procedure step a). Create RUN-STATE.md. Commit "A0: reconnaissance" (docs only).

── A1 · API: rename, registration, identity, statuses (migration FamilyRenameV1) ──
 1. Migration FamilyRenameV1 exactly as plan §3, with the data-protection procedure:
    - renames: ben."Beneficiaries" → "Families" (+ "FamilyNumber"); "FamilyMembers" → "Beneficiaries"
      (+ "BeneficiaryNumber"); "BeneficiaryCaseTypes" → "FamilyCaseTypes"; "BeneficiaryAttachments" → "Attachments"
      (+ nullable "BeneficiaryId" FK); cross-module "BeneficiaryId" → "FamilyId" and sponsorship "MemberId" →
      "BeneficiaryId" (RENAMES only — no drop/re-create; prove per-table row counts unchanged);
    - each family's SocialStatusId copied to its head (prove EXCEPT = 0); export (FamilyId, FamilyNumber,
      SocialStatusId) to ../backups/ (quote the row count only); then drop the family column;
    - IsActive=false → Status=4 Inactive (prove), drop IsActive; add Status / StatusSince / StatusReason;
    - Beneficiaries: IdType (=1 for all existing rows), IsWaiting / WaitingSince / WaitingReason +
      CK_Beneficiaries_Waiting; UX_Beneficiaries_IdNumber on (IdType, NationalId) replacing the FAM NID index;
    - seed only the missing SocialStatuses and CaseTypes (P3).
 2. Code rename across ALL modules from docs/RENAME-IMPACT.md: entities, configs, contracts (IFamilyDirectory with
    GetBeneficiariesAsync; FamilyLinkGuard; IFamilyUsageProbe; IBeneficiaryUsageProbe for persons), DTOs, handlers,
    validators, routes (/api/families…; /api/beneficiaries/{id} for persons; the old family routes kept as aliases),
    seeders, test data, CSV, search. Permission CODES unchanged; Arabic labels «الأسر / المستفيدون».
 3. POST /api/families {family, head} in one transaction (head IsHead=true, Relation=رب الأسرة; a head error rolls
    back the family); POST /api/families/{id}/beneficiaries.
 4. Identity (ERD rule 3): NID normalised + validated for IdType 1 → 400 Beneficiary.NationalIdInvalid naming the
    failing part (length, century digit, date); DOB + gender derived, read-only; ageYears on read; duplicate
    (IdType, NationalId) → 409 with the FAM message; IdType 2/3 need number + typed DOB + gender; old incomplete rows
    readable, any update → 400 «أكمل بيانات الهوية»; filter missingIdentity.
 5. Statuses: POST /api/families/{id}/status {status, reason} (reason required unless Active); POST
    /api/beneficiaries/{id}/waiting {isWaiting, reason}; POST /api/beneficiaries/{id}/status (Deceased/Left clears
    IsWaiting). Other modules' pickers: Inactive refused; Suspended returned with a warning flag.
 6. resx (both files) for every new code and label.
 Proofs (suite fc1): the migration procedure; social-status copy; per-table cross-module counts; registration
 rollback; NID cases (too short, bad century, 30 Feb, future, duplicate 409 text, passport with typed DOB); old row
 read-but-not-update; waiting set then cleared by Deceased; old routes via the aliases. Gates; re-run fam, bs, fin5
 and every module touched. PROGRESS ## A1 with a web hand-off (every changed route and DTO shape). Commit, push,
 open the API draft PR.

── A2 · API: case data and money (migration FamilyCaseDataV1 — ADDITIVE, creates EVERY new table) ──
 1. FamilyCaseDataV1 per schema v5 §1–§5, with the data-protection procedure: address lookups (27 governorates
    seeded; NO centres/villages — P2) + Families address columns + CK_Families_AddressChain; FamilyHousing;
    FamilyResearch; IncomeTypes / ExpenseTypes (seeded) + FamilyIncomes / FamilyExpenses (with NeedLineId);
    NeedCategories (seeded tree, CK_NeedCategories_RootRules, _Parent, sibling UX) + need_number_seq + Needs
    (+ UX_Needs_OneOpenPerRoot, P4 fallback if needed) + NeedLines (+ CK_NeedLines_Total) + DocumentTypes (seeded) +
    NeedDocuments; the Families totals columns. MonthlyIncome untouched (prove). Entities/configs for the need tables
    now, behaviour in A3.
 2. Lookups CRUD (FAM lookup shape; deactivate, never delete): governorates, centres (?governorateId), villages
    (?centerId), income types, expense types, document types — under the existing lookup permission.
 3. Address (rule 4): 400 Family.AddressMismatch; parent required; governorate required on create only (D6);
    inactive refused on new writes; FAM split prefill carries it; CSV + search include it; filter noStandardAddress.
 4. Housing and research GET/PUT (all optional, enums per schema §6).
 5. Incomes / expenses GET/PUT (replace the list), rule 5; needLineId accepted only from A3 (400 «غير متاح بعد» now);
    totals (rule 6) recomputed in the same transaction on line changes, person status changes and moves;
    MonthlyIncome = TotalIncome; a moving person carries his lines.
 6. Family list filters available now (address, status, money, researcher opinion).
 Proofs (fc2): migration procedure; seeded tree (quote roots and per-level counts); centre/village mismatch 400;
 create without governorate 400 / old family update without one OK; sample money (father 2000 + son 1000; rent 1500 +
 school 800 + medicine 700 + debts 500 → net −500, per person −100); duplicate line 400; son Left → excluded; son split
 to a new family → his line moves, both totals recomputed; housing/research round-trip; the BS-A4 delete removes the new
 rows and the audit snapshot keeps them. Gates. PROGRESS ## A2 + web hand-off. Commit, push, update PR.

── A3 · API: needs ──
 No migration unless a need table must change (then additive + procedure).
 1. Tree (rule 7): GET /api/need-categories/tree (inactive flagged; sensitive roots only with Members.Health); POST
    root {name, target, isSensitive, minAge, socialStatusFilter} or child {parentId, name, isSelectable, defaultUnit,
    defaultUnitCost}; PUT; POST /{id}/active. Depth ≤ 3; sibling names unique; rule fields on a child → 400; a used
    node can't be deleted or moved across roots.
 2. Needs and lines (rules 8–11): POST /api/families/{id}/need-lines validates root, person vs Target / MinAge
    (derived DOB) / SocialStatusFilter (400 naming the rule), category = active selectable node under the root,
    quantity > 0, unitCost ≥ 0 (defaults from the node); joins the open need for (family, person, root) or creates it
    with the next NED_ (unique-index race → retry once, join the winner); returns {needId, needNumber, created}.
    PUT /api/need-lines/{id} (Fulfilled/Cancelled: notes only); DELETE (rule 16: 409 when money is linked);
    PUT /api/needs/{id} (priority, notes). Derived need status; stored OneTimeCost / MonthlyCost (monthly + yearly/12);
    family totals (TotalNeedsCount, OpenNeedsCount, WaitingLinesCount, OpenNeedsOneTimeCost, OpenNeedsMonthlyCost) —
    all in the same transaction.
 3. Line status (rules 10, 12): POST /api/need-lines/{id}/status {status, note, markBeneficiaryWaiting?,
    markFamilyWaiting?} — marks only when sent true. GET /api/waiting-list?kind=family|beneficiary|line (priority,
    then date; daysWaiting).
 4. Documents (rule 14): POST /api/needs/{id}/documents (multipart through the EXISTING attachment pipeline — same
    sniffing, limit, storage; FamilyId/BeneficiaryId from the need; documentTypeId, needLineId?, documentDate, note);
    DELETE; included in the need read; deleting the attachment removes the link.
 5. Money link: enable needLineId (line belongs to the family; a person's need sets the money line's beneficiary,
    400 if another was sent).
 6. Sensitivity (rule 13) on EVERY read path: needs, lines, documents, tree, waiting list, summary labels, list filters
    (sensitive root filter without Health → 403), CSV, search; linked money lines return needLineId: null without
    Health, amounts still counted.
 7. Lifecycle (rule 15): moves carry open needs + lines + documents; Deceased/Left cancels the person's open lines
    («وفاة / ترك الأسرة») and clears IsWaiting; the merge summary lists the source's open needs.
 8. List filters needRootId, needCategoryId (any level), hasOpenNeeds, hasWaitingLines, hasOpenMarriageNeed; sort by
    open needs cost.
 Proofs (fc3): plan §9 item 4 in full; the wife's medical need (monthly 700 under باطنة › متابعة مرض مزمن, one-time
 350 under باطنة › أشعة وتحاليل) + a «تقرير طبي» document → need 350 / 700, family totals quoted; second appliance
 line joins the fridge's NED (created=false); زواج for the married son → 400, for the 12-year-old → 400; child rule
 field → 400; depth 4 → 400; delete a line with a linked expense → 409; Waiting + markFamilyWaiting → family Waiting
 and in the waiting list; the Health matrix (with/without) on every rule-13 path; son Deceased cancels his lines.
 Gates. PROGRESS ## A3 + web hand-off. Commit, push, update PR.

── A4 · API: Documents building block, PDF dossier, endpoint (migration ExportNumberSeqV1 — sequence only) ──
 1. src/BuildingBlocks/BuildingBlocks.Documents (referenced by module Application/Infrastructure only; add to the
    solution and CLAUDE.md):
    - Assets/brand: copy ../association_web/public/brand/rowad-mark.png and rowad-logo.png BYTE-FOR-BYTE as
      embedded resources; quote SHA-256 of both originals and both copies (must match).
    - Assets/fonts: Tajawal 400/500/700/800 + Inter 400/600/700 TTF from the official OFL sources, with OFL.txt (P6
      fallback); registered once at startup; QuestPDF Community licence (P5).
    - OrganizationBranding: Organization:Name = «رواد للأعمال الخيرية», Address, Phone, RegistrationNo (printed only
      when set).
    - ArabicFormat (money "1,500 ج.م" / "-500 ج.م", dd/MM/yyyy Africa/Cairo, age); PdfLayout (A4, margins
      14/12/18 mm; header: logo ≈18 mm, name in #0B3F52, contact line, «ملف الأسرة» + family number in #0E7C86, 2 pt
      navy rule; footer «سري — للاستخدام الداخلي · BEN · EXP · صفحة X من Y»); PdfBlocks (section title, key-value
      grid, data table with repeating header and unsplittable rows, badge, note, need block).
 2. Export/FamilyDossierQuery + FamilyDossier DTO (plan §6 sections 1–10; needs grouped by need with lines + documents;
    medical only with Health; Deceased/Left marked; cancelled lines last; history newest 50). AsNoTracking, one query
    per section, no N+1.
 3. FamilyDossierPdfRenderer reproducing export-samples/…pdf section by section.
 4. GET /api/families/{id}/export?format=pdf&template=dossier (docx/form → 400 «غير متاح بعد» until A5); new permission
    Inventory.Beneficiaries.Export seeded to the roles holding Inventory.Beneficiaries.Update + Admin (catalog count
    before/after; label «تصدير ملف الأسرة» in both resx + catalog); includeHealth from Members.Health; EXP-YYYY-NNNNNN;
    audit FamilyExported (family, template, format, sections, includeHealth, number); Content-Disposition filename +
    filename* (RFC 5987); Cache-Control: no-store; rate limit.
 Proofs (ex1): pdftotext contains the family name, every beneficiary, «رواد للأعمال الخيرية», the head NID,
 «3,000 ج.م», «-500 ج.م», every NED_, the researcher — as correct Arabic words; pdfimages -list shows the logo on every
 page; «صفحة X من Y» on every page; role without Health → no section 5, no disease text, linked lines «—», audit
 includeHealth=false; without Export → 403; empty family → «لا توجد بيانات»; 20 beneficiaries + 50 lines < 2 s (quote).
 Render page 1 to PNG (pdftoppm) into docs/proof-shots/ and compare with the sample; note differences. Gates. PROGRESS
 ## A4. Commit, push, update PR.

── A5 · API: DOCX, the form template, the blank form, Docker ──
 1. DocxBuilder (RTL section w:bidi, A4; header with rowad-mark + name + title + family number; footer PAGE/NUMPAGES;
    KeyValueTable; DataTable with w:bidiVisual, tblHeader, cantSplit, fixed widths; SectionTitle) + BidiRuns (Arabic
    runs rtl, Latin/digit runs ltr so BEN_/NED_/EXP_ codes, IDs, dates, money keep their order). Font Arial.
 2. FamilyDossierDocxRenderer reproducing export-samples/…docx.
 3. CaseStudyFormPdfRenderer + CaseStudyFormDocxRenderer: the paper form's 7 sections in its order and wording with the
    logo header — members; income/expense by type (members summed) + totals; food bank / ration card / members / net;
    medical table from طبي lines (Health only); marriage table from the زواج need; housing ✓ grid; needs ✓ boxes from
    open lines under أجهزة/نجارة/أثاث/صيانة; «تصنيف الخدمة» from case types; research block with signature lines.
    Blank mode (no family).
 4. Enable template=form and format=docx; GET /api/families/export/blank-form?format= (Inventory.Beneficiaries.View);
    sections= with 400 Export.InvalidSections.
 5. Docker: build the production image; generate a PDF and a DOCX INSIDE it (P7 if Docker is missing); add
    Organization__* to the deploy env template.
 Proofs (ex2): OpenXml validator 0 errors; DOCX has the same strings as the PDF, the header image and w:bidi;
 LibreOffice renders of pages 1–2 into docs/proof-shots/ compared with the samples (P7); form filled + blank in both
 formats (page 1 renders); Health matrix on the form; the Docker run. Gates; re-run fc1–fc3, ex1. PROGRESS ## A5 with
 the web hand-off (routes, params, permission, file names). Commit, push, update PR.

── Switch to association_web. Start the API from the branch against dev for the e2e (as found in A0). ──

── W1 · Web: rename, registration, identity, statuses ──
 Step 0: read accosiation_api PROGRESS ## A1–## A5 hand-offs; quote every route and shape you use.
 1. Data layer + every feature using the old shapes: families/beneficiaries models and services; routes /families
    (+ /beneficiaries/* redirects); labels «الأسر / المستفيدون / رقم الأسرة / رقم المستفيد» — list every label change
    (old → new, file:line) in PROGRESS.
 2. «تسجيل أسرة جديدة» (prototype view register): family part + head part, ONE form, ONE request; the NID field shows
    «تاريخ الميلاد … — السن … — النوع …» live or the error; IdType 2/3 shows typed DOB + gender; server 400/409 inline.
 3. Family header (avatar, name, status pill, address line, «تغيير حالة الأسرة» drawer with reason); المستفيدون tab
    (number, name + head pill + nickname, relation, age · gender, social status, education, work, identity or
    «ناقصة», health only with Members.Health, status + waiting pill + orphan); actions edit, waiting on/off with reason,
    set as head, death/leave with reason.
 4. Other modules' family pickers say «أسرة» and show the Suspended warning.
 Proofs (e2e fcw0): register a family + head; invalid NID message; duplicate NID message; add a son; waiting on/off;
 old /beneficiaries links redirect; families list for every role, 0 × 403, no GUIDs. Re-run famw1–3, bsw1–2, w12;
 lint, build, specs, axe, responsive 390/768/1440. PROGRESS ## W1 (in association_web). Commit, push, open the web
 draft PR.

── W2 · Web: Settings, address, money, housing, research ──
 1. Settings → «الأسر»: address lists (cascading), income/expense/document types; the NEEDS TREE (prototype view
    settings): expand/collapse; select a node → inherited rules, children, «مستخدمة في بنود»; add a root (name,
    target, sensitive, min age, social statuses) or a child (name, unit, default cost, selectable); deactivate; depth 3
    in the UI; sensitive roots hidden without Health.
 2. Shared standard-address block (family form, register, split wizard): governorate → centre → village (changing a
    level clears those below) → «العنوان التفصيلي»; profile line «القرية، المركز، المحافظة — التفاصيل».
 3. «الدخل والمصروفات»: two lists grouped by beneficiary + «الأسرة»; each line type / «مرتبط ببند احتياج» / amount /
    note; live totals, net (red when negative), per person; excluded lines greyed «لا تُحتسب».
 4. «السكن» (segmented buttons) and «رأي الباحث والمراجع».
 5. Family stat cards (members, income, expenses, net, per person, needs, one-time and monthly needs cost).
 Proofs (e2e fcw1): sample money → −500 / −100; son Left → excluded; new child «أنسولين» under طبي › باطنة appears in
 the item list; new root «تعليم» (Beneficiary); address cascade and the D6 rule. Re-run fcw0, famw1–3, w12; lint,
 build, specs, axe, responsive. PROGRESS ## W2. Commit, push, update PR.

── W3 · Web: needs, waiting list, families list ──
 1. «الاحتياجات» tab: one card per need (root, for whom, NED_, status pill, «بيانات صحية» pill for sensitive roots,
    one-time + monthly cost, open/total lines, «+ بند», «+ مستند»); lines table (item path without the root,
    description + linked monthly expense, quantity × unit cost, total, frequency, since / needed by, place, status
    select); document chips; hidden-count note without Health.
 2. «إضافة بند احتياج» drawer: root → beneficiary (eligible only; «مستبعَد n …» with the rule) → item (optgroups by
    level 2) → description, quantity, unit + unit cost (prefilled), frequency, since, needed by, place, priority,
    status (Open/Waiting), notes. Toast says joined NED_x or created it. «+ بند» on a card presets root and person.
 3. Status select → Waiting opens the waiting prompt (reason; «نقل المستفيد…» / «نقل الأسرة كلها…» never pre-ticked)
    and sends the marks.
 4. «+ مستند» drawer: type, line (optional), file, date, note → multipart; progress; server errors inline.
 5. «قائمة الانتظار» page + nav badge (families + beneficiaries + visible waiting lines): three tables with days waited.
 6. Families list: columns and all filters from plan §4 (needs filters included); numbered pages.
 Proofs (e2e fcw2, screenshots into docs/proof-shots/): wife's medical line joins NED (created=false) + report
 document; married son and 12-year-old not offered for زواج; fridge Waiting with «نقل الأسرة» → family pill «قائمة
 انتظار» and listed on the waiting page; user without Health sees no medical card, root, link or label (0 × 403, no
 medical request in the network log). Re-run fcw0, fcw1, famw1–3, bsw1–2, w12; lint, build, specs, axe, responsive.
 PROGRESS ## W3. Commit, push, update PR.

── W4 · Web: the «تصدير» menu ──
 On the family header: «تصدير» menu gated by Inventory.Beneficiaries.Export — «ملف الأسرة PDF», «ملف الأسرة Word»,
 «استمارة بحث الحالة PDF / Word», «اختيار الأقسام…» (dialog with the 10 sections; section 5 hidden without Health).
 Blob download through the data layer using the server's filename*; spinner; the server's Arabic error. Remove any web
 print view of the form. Families list: «استمارة فارغة» (View).
 Proofs (e2e exw1): each download as Admin (names and sizes quoted); menu hidden without Export; no section 5 option
 without Health; fcw*, famw*, w12 (0 × 403); lint, build, specs, axe. PROGRESS ## W4. Commit, push, update PR.

── Z · Final verification and hand-over (both repos) ──
 1. Full regression: every API suite and every web e2e/spec from a clean build; quote totals. Fix or record.
 2. Acceptance dry run on dev — plan §9 items 1–6 walked end to end through the web with real roles (Admin, a role
    without Health, Accountant, Storekeeper); quote each result; screenshots into docs/proof-shots/.
 3. Requirements check: for each of R1–R15 in ERD v4 §1, quote the commit + proof that delivers it, or the blocker.
 4. docs/FAMILY-RELEASE-RUNBOOK.md: plan §7 REL step by step, adapted to the R1 finding (split release if FAM is in
    production), with every SKIPPED PROOF as a release check, the production pg_dump, the production migration
    proofs (the snapshot SQL files from tools/proofs), the Organization__* settings, and the rollback (Down order,
    restore from dump).
 5. docs/FAMILY-RUN-REPORT.md: phases with commits and durations; what was built; acceptance results; DECISIONS,
    DEVIATIONS, BLOCKERS, SKIPPED PROOFS; OPEN QUESTIONS FOR THE OWNER (incl. the address seed proposal).
 6. Final PR bodies in both repos (summary, phases, proofs, blockers, link to the runbook). PRs stay DRAFT.
 7. RUN-STATE.md: "RUN COMPLETE". Commit "Z: final verification and release pack" in each repo; push.
 Then print a short final summary: the two PR links, CI status, acceptance results, blockers, open questions.

START NOW with A0. Do not ask me anything; I will read RUN-STATE.md, PROGRESS.md and the run report when you finish.
```

---

## 4. After the run (your part)

1. Read `docs/FAMILY-RUN-REPORT.md` first, then `## BLOCKERS` and `## DEVIATIONS` in RUN-STATE.md.
2. Approve or edit `docs/ADDRESS-SEED-PROPOSAL.csv`. Seeding it is a small follow-up migration.
3. Review the two draft PRs.
4. Release with `docs/FAMILY-RELEASE-RUNBOOK.md`. Merging and deploying stay manual.
