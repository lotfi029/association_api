# Interest-free loans «القرض الحسن»: delivery review (rev. 2.1)

**Date:** 2026-10-08 (rev. 2 replaces rev. 1 from the same day; rev. 2.1 applies the API plan review C-2…C-4)
**Complaint:** the loan feature "was not delivered at all".
**Method:** I read:
- the git refs of both local repos, after your pull;
- the web loan code on `origin/master` `8dcad4d`;
- the API loan handlers (`7a792f6`, the R2-L4 commit) and the working-tree files (`master` `76a7b5d`).

**Nothing was run**, because the shell on your computer didn't start. Every finding was read in the code and is quoted with file:line.

---

## 0. Your pull did not land ❌

| | Value |
|---|---|
| web `HEAD` | `master` @ **`12648a6`** (PR #9, 10-04): **unchanged** |
| web `FETCH_HEAD` | `8dcad4d` (PR #11), fetched today at 12:13 |
| `logs/HEAD` | `checkout: moving from master to master`, then **no merge entry** |
| `src/app/features/finance/` | still has **no `loans` folder** |

The fetch worked, but the merge was refused. The usual cause is local changes or untracked files that the merge would overwrite. Git prints the reason, and that output is easy to miss. Fix:

```powershell
cd D:\Freelance\Association\repos\association_web
git status                      # read what is modified or untracked
git stash push -u -m "before-loans"   # keeps your local changes safely
git pull --ff-only origin master
git log -1 --oneline            # must print 8dcad4d (or later)
dir src\app\features\finance\loans
git stash list                  # "before-loans" is there if you need it back (git stash pop)
```

The API is fine: local `master` = `origin/master` = `76a7b5d`.

---

## Verdict

1. **The loan feature is complete on GitHub**: 31 web files, ~40 API endpoints, the sheet math, and the proofs.
2. Your local web never received it (§0).
3. **Even after the pull, a fresh install opens the loans and shows only «ليس لديك وصول إلى صندوق القرض الحسن», for every user, Admin included.** That one message hides the dashboard and the list. This is the main defect (W-1), and the most likely reason it looks "not delivered".

---

## 1. Findings

| ID | Sev. | Where | Defect | Scenario |
|---|---|---|---|---|
| **W-1** | **High** | web `loans/dashboard/loan-dashboard.ts:103-106` + `.html:15`; `loans/list/loans-list.ts:145-147` + `.html:44`; API `Loans/BorrowerFeatures.cs:186-199` (`GetLoanAccountLookupHandler`) | The web decides "no access" from an **empty account lookup with 0 loans**. The API returns `[]` both when the user has **no `FundAccess`** and when the loan fund simply has **no account yet**. The seeder creates no account (W-2), so on a fresh install this is always true. | Admin (with `AllFunds`) opens «القرض الحسن» → both tabs show the access message, which tells them to ask the Finance Manager; the Finance Manager sees the same. No KPI, no list, and nothing explains the real next step. |
| **W-2** | High | API `Seeding/FinanceSeeder.cs:31-34` | Only the fund `LOAN` is seeded, with no account. K-1 says an account belongs to one fund, and payouts and collections refuse other funds (`LoanLifecycle.cs:377` `Loan.AccountNotInLoanFund`). | The payout and collect pickers are empty. Combined with W-1, the user never reaches a working screen. |
| **W-3** | Medium | API `LoanLifecycle.cs:398-405` | A payout needs `balance − pending outflow ≥ amount` in the chosen loan-fund account. Money gets there in one of three ways: <br>• the account's **opening balance** (`CreateAccount.cs:32-33`); <br>• an approved income «تبرعات للقرض الحسن»; <br>• a transfer. <br>No screen says so. | A first payout gets 409 `Finance.InsufficientBalance` with no guidance. |
| **W-4** | Medium | web `loans/wizard/loan-wizard.html:43-55`, `drawer/loan-drawer.html:81`, `collect-dialog/collect-dialog.html:61-64` | The pickers for center/village, funding type, project and account have **no empty state**. They render an empty select. | The wizard can't be finished, and nothing links to «أنواع التمويل والإعدادات». |
| **W-5** | Low | API `Hr…/Seeding/FinanceRoleSeeder.cs:150-157` | «مسؤول القروض» has no `Funds.AllFunds`, so it needs a per-employee `FundAccess` row on `LOAN`. That is by design (R3), but it isn't documented for the owner. | A new officer sees the access message. After W-1 is fixed, that message is **correct** for them. |
| **W-6** | Low | web `core/nav/ia.ts:432-441` | The menu needs `Finance.Loans.View`. Custom roles get nothing, and a user stays on their old claims until they sign in again. | «القرض الحسن» is missing from the menu. This is a guide item, not a code change. |

**Already covered elsewhere, not repeated here:**
- WEBF-1: duplicate loan on a retry;
- WEBF-9/10: the collect dialog;
- WEB-5: `LoanSetupStore` after sign-out;
- FIN-2: `canApprove`;
- FILE-2: the write-off file.

These are in `CODE-REVIEW-FIX-API-PROMPT.md` and `CODE-REVIEW-FIX-WEB-PROMPT.md`.

---

## 2. Fix design

### 2.1 API: one new read, `GET /api/finance/loans/readiness` (`Finance.Loans.View`)

It writes nothing and adds no business rule. It returns the facts the web currently guesses:

```jsonc
{
  "loanFundId": "guid | null",       // null → the fund is missing or inactive
  "inScope": true,                   // AllFunds, or a FundAccess row on the loan fund
  "activeAccounts": 0,               // active accounts in the loan fund (0 when !inScope)
  "availableBalance": 0.00,          // Σ (balance − pending outflow) of those accounts; null when !inScope
  "largestAccountAvailable": 0.00,   // max (balance − pending outflow) of one account — a payout draws from one; null when !inScope
  "activeProducts": 0,
  "centersWithActiveVillage": 0,
  "activeProjects": 0
}
```

The setup counts are **not** fund-scoped (the lists aren't).

`loanFundId: null` (the fund is missing or inactive) → `inScope: false`, and the web shows «صندوق القرض الحسن غير مفعّل», **not** the access message.

### 2.2 API: D-LD-1, seed «خزينة القرض الحسن»

- Seed one cash box in `LOAN`, opening balance 0, **only when the fund has no account at all** (active or inactive). There is no marker: accounts are never deleted (BR-007), so an existing account, even a deactivated one, means the fund is already set up. It is never re-asserted.
- **Default: yes.** If the owner says "no", nothing is seeded and the readiness panel shows the step instead.

### 2.3 Web

| Change | Rule |
|---|---|
| **Replace both `noAccess` heuristics** with `readiness.inScope === false`. | The access message shows **only** when the user lacks the fund. |
| **«ابدأ هنا» panel** at the top of «اللوحة» (and a one-line banner on «المستفيدون والقروض»), built from `readiness`. Each line is ✅ or ⚠️ with a link: <br>① an account in the loan fund → «الحسابات» (`Accounts.Manage`), otherwise «اطلب من المدير المالي إضافة خزينة»; <br>② an available balance > 0 → a new income with category «تبرعات للقرض الحسن», or an opening balance; <br>③ a funding type, ④ a center with a village, ⑤ a project → the «أنواع التمويل والإعدادات» tab. | The panel hides when ①–⑤ are ✅. When `!inScope`, only the access message is shown. |
| **Empty states** on the wizard pickers, the payout account and the collect account. | They use the same sentences and links as the panel. |

### 2.4 Docs

`docs/LOANS-START-AR.md`: one page in Arabic covering:
- the five steps;
- granting `FundAccess` on «صندوق القرض الحسن» to each «مسؤول القروض»;
- "sign out and in again after a role change".

---

## 3. Steps

| Step | Repo | Content | Exit proof |
|---|---|---|---|
| **LD-0** | local | §0 commands | `8dcad4d`; the `loans` folder exists |
| **LD-1** | api | `GET /loans/readiness` (contract §2.1) | Fresh DB as Admin: `inScope` true and every count 0. LoansOfficer without `FundAccess`: `inScope` false. With `FundAccess`: true. A custom role without `Loans.View`: 403. |
| **LD-2** | api | D-LD-1 seeder | Fresh DB: 1 account in `LOAN`. A restart: still 1. A deactivated account plus a restart: still deactivated. Dev DB with an existing account: nothing added. |
| **LD-3** | web | `readiness` client and model; both `noAccess` heuristics replaced | Fresh DB as Admin and as FinanceManager: **no** access message. LoansOfficer without `FundAccess`: the message. |
| **LD-4** | web | «ابدأ هنا» panel + the list banner + the picker empty states | Each ⚠️ line, its link and the role variant. RTL at 390 px. axe serious = 0. |
| **LD-5** | both | **End-to-end, fresh + dev** (§4) | All numbers equal `FINANCE-R2-ANALYSIS.md` §3.2/§4 |
| **LD-6** | api docs | `docs/LOANS-START-AR.md` + PROGRESS / CLAUDE.md lines | — |

## 4. The end-to-end script (LD-5)

1. Fresh DB as Admin: the panel shows ① ✅ (seeded) and ②–⑤ ⚠️.
2. Admin:
   - sets up a type «تمويل 12,000» (10 %, 12 months), one center with a village, and one project;
   - records an income of 50,000 «تبرعات للقرض الحسن» into «خزينة القرض الحسن»;
   - a second user approves it.

   → The panel hides.
3. LoansOfficer without `FundAccess`: the access message. Grant the access, then sign in again: the workspace opens.
4. LoansOfficer registers a loan of 12,000 and requests the payout. FinanceManager approves it → Active, 12 installments; N = 900, last = 900, net 10,800.
5. LoansOfficer collects 900. FinanceManager approves it → collected 900, remaining 9,900, available balance 38,900. The dashboard, statement, «التحصيلات» and fund summary all agree (UI + psql).
6. A custom role without `Loans.View`: no «القرض الحسن» in the menu.

## 5. Prompts: two sessions, API first

| Order | Repo | Plan mode | After approval | Steps |
|---|---|---|---|---|
| **1** | association_api | `LOAN-DELIVERY-API-PROMPT.md` | `LOAN-DELIVERY-API-RUN-PROMPT.md` | LD-1, LD-2, the API half of LD-5, LD-6 |
| **2** | association_web | `LOAN-DELIVERY-WEB-PROMPT.md` | `LOAN-DELIVERY-WEB-RUN-PROMPT.md` | LD-3, LD-4, the web half of LD-5 |

The web session starts once the API draft PR exists, because it needs `GET /loans/readiness` and the API's web contract note.
