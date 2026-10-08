# `/loans/readiness` — web contract note (LOAN-DELIVERY-API)

For the web session (`LOAN-DELIVERY-WEB-PROMPT.md`), review `docs/LOAN-DELIVERY-REVIEW.md` rev. 2.1 §2.1 and §2.3.

## Route

`GET /api/finance/loans/readiness`. Requires `Finance.Loans.View`; without it the response is 403 with an empty body. The
route is read-only and has no query parameters. Contract: `Finance.Contracts.Loans.LoanReadiness` (OpenAPI tag
`Finance.Loans`, the same group as `/loans/dashboard`).

```jsonc
{
  "loanFundId": "guid | null",           // null → the loan fund is missing or inactive
  "inScope": true,                       // AllFunds, or a FundAccess row on the loan fund (FundScopeGuard's rule)
  "activeAccounts": 0,                   // active accounts in the loan fund; 0 when !inScope
  "availableBalance": 0.00,              // Σ (balance − pending outflow) over those accounts; null when !inScope
  "largestAccountAvailable": 0.00,       // max (balance − pending outflow) of one account; null when !inScope
  "activeProducts": 0,                   // not fund-scoped
  "centersWithActiveVillage": 0,         // not fund-scoped
  "activeProjects": 0                    // not fund-scoped
}
```

## How the web reads it

| Condition | Show |
|---|---|
| `loanFundId === null` | «صندوق القرض الحسن غير مفعّل». **Not** the access message, even though `inScope` is false. (C-3) |
| `loanFundId !== null && !inScope` | «ليس لديك وصول إلى صندوق القرض الحسن» — the only case where the access message is right. |
| `inScope`, `activeAccounts === 0` | ① ⚠️ an account in the loan fund. |
| `inScope`, `availableBalance === 0` (or ≤ 0) | ② ⚠️ a balance: an approved «تبرعات للقرض الحسن» income, or an opening balance. |
| `activeProducts === 0` / `centersWithActiveVillage === 0` / `activeProjects === 0` | ③ / ④ / ⑤ ⚠️. |
| a payout of amount X | It can only succeed if `X ≤ largestAccountAvailable`. A payout draws from **one** account, so the sum can mislead: two accounts with 25,000 each can't pay a 30,000 loan. (C-4) |

Never infer "no access" from an empty `/loans/lookups/accounts` again. That empty list is exactly the W-1 ambiguity this route
removes.

The money figures are the same pending-outflow reservation the payout request checks. They are an early warning, not a
guarantee: two concurrent requests can both see the same money, and approval is the definitive check.

`loanFundId: null` doesn't occur on a seeded database: the seeder creates the system loan fund, and a system fund can't be
deactivated. It is defensive, so the web should still handle it.

## Exact JSON per role

All values below were captured on a pristine fresh install (`ams_modular_fresh`, 2026-10-08) with the D-LD-1 seed applied:
one account «خزينة القرض الحسن», balance 0, no products, centers or projects yet. The fund id differs per database.

### Admin
HTTP 200
{
  "loanFundId": "01a11b0f-cb06-7474-a674-2adf600100de",
  "inScope": true,
  "activeAccounts": 1,
  "availableBalance": 0,
  "largestAccountAvailable": 0,
  "activeProducts": 0,
  "centersWithActiveVillage": 0,
  "activeProjects": 0
}

### FinanceManager
HTTP 200
{
  "loanFundId": "01a11b0f-cb06-7474-a674-2adf600100de",
  "inScope": true,
  "activeAccounts": 1,
  "availableBalance": 0,
  "largestAccountAvailable": 0,
  "activeProducts": 0,
  "centersWithActiveVillage": 0,
  "activeProjects": 0
}

### Accountant
HTTP 200
{
  "loanFundId": "01a11b0f-cb06-7474-a674-2adf600100de",
  "inScope": true,
  "activeAccounts": 1,
  "availableBalance": 0,
  "largestAccountAvailable": 0,
  "activeProducts": 0,
  "centersWithActiveVillage": 0,
  "activeProjects": 0
}

### LoansOfficer, no FundAccess
HTTP 200
{
  "loanFundId": "01a11b0f-cb06-7474-a674-2adf600100de",
  "inScope": false,
  "activeAccounts": 0,
  "availableBalance": null,
  "largestAccountAvailable": null,
  "activeProducts": 0,
  "centersWithActiveVillage": 0,
  "activeProjects": 0
}

### LoansOfficer, FundAccess on the loan fund
HTTP 200
{
  "loanFundId": "01a11b0f-cb06-7474-a674-2adf600100de",
  "inScope": true,
  "activeAccounts": 1,
  "availableBalance": 0,
  "largestAccountAvailable": 0,
  "activeProducts": 0,
  "centersWithActiveVillage": 0,
  "activeProjects": 0
}

### Cook (no Finance.Loans.View)
HTTP 403
null

After the review's §4 script runs on the same pristine database (`ld1` 6–9), the Admin response is:
`activeAccounts 1, availableBalance 38900, largestAccountAvailable 38900, activeProducts 2, centersWithActiveVillage 1,
activeProjects 1`. `activeProducts` is 2 there because `ld1` 8 adds a second, larger type to prove the 409. While the 12,000
payout is still pending, both money figures read 38,000.

Sign out and in again after a role or FundAccess change: permissions are read at sign-in, and the fund scope is computed per
request from the current access rows.
