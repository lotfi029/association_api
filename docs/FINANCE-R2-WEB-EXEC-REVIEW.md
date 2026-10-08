# Review: Finance rev. 2 web execution plan (R2W0 → R2W9)

**Verdict: the plan is good. Its facts check out against the code.**
- Corrections C1–C19 are right, and several fix my web plan:
  - C8: WhatsApp needs `20` + the number without its 0, i.e. `wa.me/2` + `01…`;
  - C9: the preview returns 200 with `Check` as a code;
  - C11: the nested `loan.number`;
  - C17: the tab name clash with «التسويات والجرد».
- The primary/fallback split never fakes data.

**One decision before running: the order.** I recommend running **R2-FIX-1 (API) first**, then this plan with every primary. The reasons are below. If you still want to start the web now, the plan can run as written, with notes N1–N8 below and a short follow-up session R2W-FU after R2-FIX-1.

---

## 1. Why R2-FIX-1 should run first

| On today's `finance-r2` @ `2f45c62` | Effect on the web |
|---|---|
| **A-2 is missing.** | G9-B «تنتظر اعتمادك» loses its two main sections, loan payouts and collections, which are pushed to the general approvals tab. That is the variant you chose minus its point. |
| **A-3 is missing.** | No «التحصيلات» tab (the sheet's register). |
| **I-1 is missing.** | No «قرض قائم». The association can't enter today's loans at go-live. |
| **I-2, I-3 and I-4 are open.** These are API bugs (a hole after a reversal; places nobody reads; payout reversal stranding pending collections). | The web would show and prove behaviour that R2-FIX-1 changes. |
| **Fallback code is temporary.** It covers the lnAppr sum, the Kind badge, the "from a purchase" path and payroll balances without the pending reservation. | It is written now, and R2W-FU rewrites it. |

R2-FIX-1 is one API session with a ready prompt (`FINANCE-R2-FIX1-PROMPT.md`), and the web PR can't merge before the API PR anyway. **Run it first, then rerun R2W0 here.** The flags in `r2-baseline.ts` will all be `true`, and §6 becomes the "primary" column.

**One addition to R2-FIX-1** (from this plan's C12): **A-6**. `GET /api/finance/lookups/employees` also accepts **`Finance.Assets.Manage`**, so the Accountant can do «نقل عهدة», the custody change. `FINANCE-R2-FIX1-PROMPT.md` is updated.

---

## 2. Notes on the plan (apply in either order)

| # | Where | Note |
|---|---|---|
| **N1** | R2W0, environment | **Your session uses the old `ams-web-chain` environment** (`AMS_API_TARGET_BRANCH=master`, API at `/home/user/association_api`), not `ams-web-r2` from `FINANCE-R2-CLOUD-ENV.md`. That's fine. Keep the command-line override (C1) and record the API commit in `FINANCE-R2-WEB-BASELINE.md`. **After `cloud-setup.sh`, run the API's `node scripts/kproof/proofs/run.mjs fin10 fin11`** (`AMS_KPROOF_CONFIRM=ams_modular`) so the fin11 loans that R2W2 and R2W5 use exist on the fresh cloud DB. On a fresh DB, a failure there is a stop. |
| **N2** | R2W0, live check of I-1 | Don't probe `POST /loans/opening` with an empty body. Read the route list instead: `GET /openapi/v1.json` if the API serves it, or `grep MapPost("/opening"` in `../association_api`. A 400 from the validator proves nothing about writes on other branches. **No write calls in the baseline.** |
| **N3** | R2W2–R2W5, the fin11 data | The fin11 loans belong to the API proof's own tag. Read them by that tag, never by position, and **never act on them** (no collections, approvals or contacts on them). Every write goes to the session's own `KPROOF-R2W*` borrowers. The fin11 rows stay valid for the API suite. |
| **N4** | R2W5, write-off | «FinanceManager requests → Admin approves» writes off the loan for good (reversal only). Use the **R2W3 KPROOF loan**, never a fin11 loan. After approval, assert «معفى», then also **reverse the write-off entry** (`/entries/{id}/reverse` → approve as FinanceManager). That proves the round trip and leaves the loan Active for R2W8's reports. |
| **N5** | R2W7, deletes | Agreed: no successful delete in proofs (BR-007). But «إلغاء آخر تشغيل» undoes a run the proof itself just created, which is app behaviour, not deleting user data. **Allowed**, if the run is for a month only the proof's tagged assets fall in. Otherwise keep the plan's "confirm, then cancel". Record the choice. |
| **N6** | R2W8, payroll year | 2097 plus the next free year is fine. Also assert that **step 2's account list = the fund's active loan/general accounts** returned by the read used (A-5 or the fallback). With the fallback, show the hint «الرصيد لا يشمل المصروفات المعلقة». |
| **N7** | Home, late borrowers | Calling `/loans/dashboard` on every Home load is a heavy read: 3 queries over all loans. Use it only when the user holds Loans.View, and **cache it for the session** (the `NavBadgeService` TTL pattern). Never call it for other roles. |
| **N8** | R2W9, merge order | The PR body says: "depends on association_api PR #18 (+ R2-FIX-1); merge the API first". The contract inventory marks the fallback-only reads as "temporary" when the fallback path ran. |

**Small points:**
- C6 (local pills, `STATUS_MAP` untouched): agreed.
- C7: the web-only labels must also go into the web PROGRESS «follow-ups for the API» list, so the API's `FinanceEnumLabels` can gain them later (the both-repos rule).
- C18: keep it even after R2-FIX-1 (I-3 refuses them anyway).
- The `lnAppr` fallback must call each of its two reads only with its own permission (as written). A role with only `Transactions.Approve` gets a badge of 0 from the fallback. That's correct, since its items are in `fAppr`.

---

## 3. If you start the web now: R2W-FU (after R2-FIX-1)

| Adds | Replaces |
|---|---|
| A-2: the payout and collection sections in «تنتظر اعتمادك», «تمت المراجعة», `canApprove`; `lnAppr` from `/count` | the approvals link and the fallback badge sum |
| A-3: the «التحصيلات» tab (+ the ia entry) | — |
| A-1: real badges with links | the category-Kind badge |
| A-4: the purchase-candidate picker | the «سجّل الأصل»-only path |
| A-5: balance less pending in payroll step 2 | the lookup balance |
| A-6: «نقل عهدة» for the Accountant | the C12 gate |
| I-1: «قرض قائم» + the wizard's opening mode | — |
| I-5: nothing (the server sentence changes by itself) | — |

Proofs: the plan's primary cases for each, plus re-run r2w2–r2w8. Gates as usual. One commit and push on `finance-r2-web` before its PR is merged.
