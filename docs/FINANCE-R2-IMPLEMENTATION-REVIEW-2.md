# Finance rev. 2: implementation review 2 (API R2-FIX-1 + web R2W0–R2W9)

**Read from the code** on `master` of both repos, after the merges:

| Repo | master | Merged |
|---|---|---|
| association_api | `75175f1` | #18 `finance-r2`, #19 `finance-r2-fix1` (`000a6df`), #20 `api-polish` |
| association_web | `bbc1ef4` | #10 `finance-r2-web` (R2W0 → R2W9, last commit `a9ed7d2`) |

## Verdict

**API R2-FIX-1: accepted.**
- Every item of the prompt (I-1…I-6, A-1…A-5) is done, with its proof.
- **All of B1–B6 and S1–S7 are applied.**
- The suite passes 328/328 on dev and 328/328 on fresh; the money and loan checks return 0 rows.
- Four small API items remain (§2).

**Web R2W0–R2W9: accepted, but it ran on the old API.**
- The web session started before R2-FIX-1 was pushed. It found no `finance-r2-fix1` branch, so it built **every screen on the fallback path**.
- The work itself is clean: the 10-role sweep found 1,458 / 0 problems, every gate passes, and amendments N1–N8 are applied.

**What this means for master today:** the API has the new reads, but the web doesn't use them yet.
- Nothing breaks: the API changes only add fields and routes. The web never offers the refused places (C18), and it shows the server's Arabic text for any error code it doesn't know.
- But the web's proofs **never ran against R2-FIX-1**, and the R2W-FU follow-up session is now unblocked and due.

---

## 1. API R2-FIX-1: what was checked

| Item | In the code | OK |
|---|---|---|
| I-1 opening loans | `POST /loans/opening`, `PUT /{id}/opening`. An opening loan has no payout and no `MoneyLedger` row. The lock covers document collections and E5 (B5). Cancel or reject clears the schedule and the opening allocations (B1). | ✔ |
| B2 / B3 | `OpeningAsOfDate` + `CK_Loans_OpeningAsOf`. `LoanBalances.OpeningAsync` counts opening loans from that date. «قروض قائمة عند البدء» appears in the position report (per fund, the total, the CSV) and in the fund summary; the totals tie (proof 1). | ✔ |
| I-2 / B6 | `LoanRepack` is pure: opening rows first, then documents by `ApprovedAtUtc` and number; a layout that doesn't change writes nothing. The causing reversal marks every re-laid row. Every `LoanAllocations` reader is listed, on live rows. | ✔ |
| I-3 / B4 | The new code `Entry.SystemPlaceNotAllowed` (400), ar + en. The infrastructure has one message per code, so a code was the right choice. `Entry.InvalidPlaces` is unchanged. | ✔ |
| I-4 | Refused both at create and at approval, with the count read after the lock. | ✔ |
| I-5 | `PaidBefore`; «يغطي باقي القسط 5 (600) و 300 من القسط 6». | ✔ |
| A-1…A-5 | The shapes are in PROGRESS «Web contract notes». A-2 has `null` sections, `canApprove`, `otherPendingOnLoan` (S1) and a count of actionable rows only. A-3 `check` is a code (S2). | ✔ |
| Migration `FinanceR2b` | 4 columns, 2 CHECKs, no table. There are still 30 tables, 12 sequences and 39 / 200 permissions. | ✔ |

### Findings

| # | Sev. | Finding | Fix |
|---|---|---|---|
| **F-1** | Medium | **A-6 is missing.** `FinanceLookupAndSettingEndpoints.cs:65` still requires `Funds.AssignAccess` or `Accounts.Manage`. The prompt copy pushed in `e761607` predates A-6, so the session never saw it (its PROGRESS says "no A-6 is defined"). The Accountant still can't pick a new custodian («نقل عهدة»). | Add `FinancePermissions.Assets.Manage` to the `RequireAnyPermission` list. Proof: Accountant 200; a role with none of the permissions 403. |
| **F-2** | Medium | **A document collection can be dated before an opening loan's `OpeningAsOfDate`.** It's one of the session's own known gaps. Money collected before that date is already in `collectedToDate`, so such a document counts twice. As-of reads between the two dates are also wrong. | Refuse it: 400 **`Loan.CollectionBeforeOpening`** «تاريخ التحصيل قبل تاريخ إدخال القرض القائم ({date})». This is a guard, not a new money rule: it stops double counting. **Owner to confirm.** |
| **F-3** | Low | Reversing a collection of a **written-off** loan returns 409 `Loan.NotActive` with the borrower's text «بدون نوع تمويل — لا يوجد قرض نشط للمستفيد.» (proof 8). The behaviour is right, but the text is wrong for this case. | A dedicated code `Loan.ReverseWriteOffFirst` (409), with the message «القرض معفى — اعكس الإعفاء أولًا ثم اعكس التحصيل.». Use it in `ReversalRules` and in the approval re-check. |
| **F-4** | Low | `LoanRepackSeeder` repairs data at **every boot**, silently. It also skips, silently, a hole that has no collection reversal. On the local dev DB, the first boot of master may repair holes the old code left. | Log each repair at Warning (the loan number and the cause number), and log every skipped hole with no cause at Warning. Add `docs/FINANCE-DEPLOY.md`: "first boot of rev. 2b: run `fin_loan_check.sql` before and after; `pg_dump` first". |
| **F-5** | Low | The same idea has two code sets: the preview's `Check` is `Ok`/`AmountDiffers` (the web map `loanPaymentCheck`), and A-3 uses `Match`/`DiffersFromInstallment`. | Make A-3 use the preview's codes (`Ok` / `AmountDiffers`), so the web keeps one map. Add both to `FinanceEnumLabels`, with the rest of the C7 labels (F-6). |
| **F-6** | Low | The C7 follow-ups are still web-only: installment `State`, payment `Check`, borrower `NoFunding`, payroll document `Kind`. | Add them to `FinanceEnumLabels.cs` with the web's exact words (web PROGRESS R2W9). |

### Environment (both sessions hit these)

| # | Problem | Fix |
|---|---|---|
| **E-1** | **`AMS_TEST_PASSWORD` has no digit.** The forced password change returned 400 `Auth.PasswordRequiresDigit`, and the session worked around it in memory. | Change the value in **both** environments' settings: at least 10 characters, with upper case, lower case, a digit and a symbol. Don't paste it anywhere else. |
| E-2 | `ams-up` keeps an API that already answers `/health`, so after a rebuild the old binaries go on serving (one fin15 run hit them). | In `cloud-setup.sh`, restart the API when the build output is newer than the running process, or always run `cloud-stop.sh` before starting it. |
| E-3 | The host's `pg_dump` 16 refuses the Postgres 17 server. | `ams-cloud-init.sh` installs `postgresql-client-17` (PGDG). |
| E-4 | `dotnet format --verify-no-changes` flags every file on a Linux (LF) checkout, because `.editorconfig` sets `end_of_line = crlf`. | Add a `scripts/format-check.sh` that runs the gate on a CRLF copy, as the session did, and call it from `ams-verify`. |
| E-5 | The proof runners need `PGPASSWORD=postgres` and `AMS_API_LOG`. | `cloud-common.sh` exports both by default. |

---

## 2. Web R2W0–R2W9: what was checked

| Area | Result |
|---|---|
| IA | `floan` (dashboard, loans, pending, setup), `fasset`, `fpay`; `ftx` gains «التسويات البسيطة» and «المستحقات المفتوحة»; Settings gains «فئات الأصول». 28 nav items, 74 tabs, catalog 200. |
| Variants | G1-B to G9-B as chosen, with G6-A. |
| N1–N8 | All applied: the fin10/fin11 data, the route-list baseline, own KPROOF borrowers, write-off then reversal, the N5 choice, the payroll hint, the Home card gated on Loans.View and cached, the PR note. |
| C18 | The entry form never offers the Assets or Loans place, so the API's new I-3 refusal can't be reached from the web. |
| Errors | `ENTRY_WAY_OUT` falls back to the server's Arabic `detail`, so the new codes (`Entry.SystemPlaceNotAllowed`, `Loan.HasPendingCollections`, `Loan.OpeningLocked`) show readable text even before R2W-FU. |
| Gates | lint 0, tests 191/191, prod build 0, hex 0, secret 0. d9: 1,458 / 0 over 10 roles. All r2w0–r2w8 proofs pass. |

### Findings

| # | Sev. | Finding | Fix |
|---|---|---|---|
| **W-1** | High | **The whole rev. 2 UI is on fallbacks.** `r2-baseline.ts` has every flag set to `false`. Missing today: «التحصيلات», «قرض قائم», the payout and collection sections of «تنتظر اعتمادك», the real loan / settlement / payroll links, the purchase picker, the payroll "available" balance and «نقل عهدة» for the Accountant. | **R2W-FU now**: API master has A-1…A-5, I-1 and I-5 (A-6 after R2-FIX-2). |
| **W-2** | High | The web proofs **never ran against R2-FIX-1**. The coverage wording changed (I-5), a payout reversal can now return 409 (I-4), and the normal PUT refuses opening loans. | First step of R2W-FU: re-run r2w2–r2w8 + d9 on API master **before** changing code, and quote any failure. |
| W-3 | Medium | «ما نملكه وما علينا» and «صندوق القرض الحسن» don't show the new `openingLoans` line. The totals are still right, because it's inside Loans, but the reader can't see it. | Show «منها قروض قائمة عند البدء» under Loans, per fund and in the total, plus the CSV column the API already has. |
| W-4 | Medium | An opening loan has no web look: no «قرض قائم» badge on the list, no `openingLine` on the loan page or the printed sheet, no edit of the opening figures, and no lowest allowed collection date. | Part of R2W-FU (I-1). |
| W-5 | Low | `docs/WEB-CHAIN-CONTRACTS.md` says "0 to build", which was stale once fix1 merged: there are 6 new routes. | Re-generate it in R2W-FU. |
| W-6 | Low | «+ أصل» and «قرض جديد» show twice, as the hub action and the tab's own button (a known gap). | Keep the hub action and drop the tab button. |
| W-7 | Low | The depreciation run history is deferred (C14). | Do it in R2W-FU only if the API already has a read for it; otherwise leave it. |
| W-8 | Info | The w1 (3) and d8 (2) failures come from the cloud dev inventory data, not from rev. 2. | No action. |

---

## 3. Next sessions (in order)

| # | Session | Repo | Scope | Prompt |
|---|---|---|---|---|
| 1 | **R2-FIX-2** (short) | api | F-1…F-6 and E-2…E-5 | `FINANCE-R2-FIX2-PROMPT.md` |
| 2 | **R2W-FU** | web | W-1…W-6 against API master (with R2-FIX-2) | `FINANCE-R2W-FU-PROMPT.md` |

**Before both sessions:** fix **E-1** (the password variable) in the environment settings. In the web environment, set `AMS_API_BRANCH=master`, since fix1 is merged.

**Owner decision needed:** F-2, refusing a collection dated before an opening loan's entry date. I recommend yes; the prompt assumes yes.
