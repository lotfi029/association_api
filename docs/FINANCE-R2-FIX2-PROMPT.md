# Claude Code prompt: R2-FIX-2 (API, one short session)

Paste everything below the line into a cloud session on **association_api** (environment `ams-api-r2`, with `AMS_TEST_PASSWORD` fixed). Start in **plan mode**.

---

You are closing the API findings of `docs/FINANCE-R2-IMPLEMENTATION-REVIEW-2.md` §1 (F-1…F-6, E-2…E-5).

**Branch:** `finance-r2-fix2` from `origin/master` @ `75175f1` or later, which includes R2-FIX-1 and api-polish.

**Read first:**
- the review §1;
- PROGRESS `## FINANCE R2-FIX-1`, with its web contract notes;
- CLAUDE.md «Finance rev. 2».

`FINANCE-R2-PLAN.md` §7 "After every step" applies.

## Owner decision

- **F-2 = yes.** A document collection dated before an opening loan's `OpeningAsOfDate` is refused.

## Scope

| # | Change | Proof (attempt the forbidden thing; quote the status, the code and psql) |
|---|---|---|
| **F-1** | `GET /api/finance/lookups/employees`: add `FinancePermissions.Assets.Manage` to its `RequireAnyPermission`. | Accountant 200 (403 before). A role with none of the three permissions: 403. |
| **F-2** | `LoanCollectionRules` (preview and record): when the loan is an opening loan and `date < OpeningAsOfDate` → 400 **`Loan.CollectionBeforeOpening`** «تاريخ التحصيل قبل تاريخ إدخال القرض القائم ({date}).» (ar + en). The approval re-check uses the same rule. | An opening loan as of 2026-10-05; collect dated 2026-10-01 → 400. Dated 2026-10-05 → 200. The preview gives the same codes. |
| **F-3** | `ReversalRules` + the approval re-check: reversing a collection of a WrittenOff loan → 409 **`Loan.ReverseWriteOffFirst`** «القرض معفى — اعكس الإعفاء أولًا ثم اعكس التحصيل.» (instead of `Loan.NotActive`). Other non-active cases keep `Loan.NotActive`. | fin15 case 8 now quotes the new code and text. |
| **F-4** | `LoanRepackSeeder` logs each repair at Warning, with the loan number and the cause number, and each skipped hole with no cause at Warning. `docs/FINANCE-DEPLOY.md`: "first boot on an existing rev. 2 DB: `pg_dump`, then `fin_loan_check.sql` before and after". | The log lines are quoted from a run where the hole is set up by the proof's own pre-fix path, or with a unit-level call in the proof harness. If neither can be done without editing data by hand, say so and quote the code instead. **No manual UPDATE.** |
| **F-5** | A-3 `check` uses the preview's codes, **`Ok` / `AmountDiffers`** (one code set). Record it in the web contract notes as a breaking change for R2W-FU only (no web code uses A-3 yet). | `check ∈ {Ok, AmountDiffers}`; needsReview rows = AmountDiffers. |
| **F-6** | `FinanceEnumLabels.cs` gains the C7 labels with the web's words (web PROGRESS R2W9 «Follow-ups for the API»): <br>• installment `State`: مدفوع / جزئي / متأخر / مستحق هذا الشهر / قادم; <br>• payment `Check`: «✔ سليم» / «⚠ المبلغ يختلف عن القسط»; <br>• borrower `NoFunding` «بدون تمويل»; <br>• payroll document `Kind`: مصروف الصافي / مستحقات علينا. | The labels endpoint returns them (quote it). |
| **E-2** | `scripts/cloud-setup.sh` / `ams-up`: stop the running API before starting it after a build, whenever the build output is newer than the process start. | Build → `ams-up` → `/health` shows the new build's start time. |
| **E-3** | `docs/ams-cloud-init.sh` installs `postgresql-client-17`. | `pg_dump --version` → 17. |
| **E-4** | `scripts/format-check.sh`: `dotnet format --verify-no-changes` on a CRLF copy of the tree. `ams-verify` calls it. | Exit 0 on a clean tree; exit ≠ 0 after a deliberate format break in the copy (then reverted). |
| **E-5** | `scripts/cloud-common.sh` exports `PGPASSWORD` (the compose default) and `AMS_API_LOG=$HOME/ams-api.log` when they are unset. | The proof runners pass with no extra variables. |

## Rules

- **Gates:**
  - build `-warnaserror`, format (via E-4), `has-pending-model-changes` ×7 (no migration expected);
  - the balance, loan and sponsorship checks = 0 rows; resx parity; lock order;
  - the secret grep = 0; no test projects.
- **Counts:** permissions 39 / 200 unchanged; 30 tables; new codes `Loan.CollectionBeforeOpening`, `Loan.ReverseWriteOffFirst`.
- **Proofs:** extend `fin15`; then the **full suite on dev and on fresh**, with every exit quoted.
- **Git:** one commit `R2-FIX-2: …`, pushed, then a **draft PR into `master`**. Never push or merge `master` yourself.
- **Never invent a business rule**; list every choice under «Decisions taken». BR-007: no deletes.

## Final summary

- the commit and the PR;
- the proof table;
- the gates and counts;
- «Decisions taken» and «Known gaps»;
- the **web contract notes delta**: A-6 access, the two new codes, the A-3 `check` codes, the labels.
