# Lending & Retirement «الإعارة والتكهين» — run report

One session, L0 → Z, from `docs/LENDING-RETIREMENT-PLAN.md` and `docs/LENDING-RETIREMENT-ERD.md`, with the owner's review
R1–R12 (`docs/LENDING-RETIREMENT-EXEC-PLAN-REVIEW.md`, a transcription). Decisions, deviations and every quoted proof are in
`docs/LENDING-RETIREMENT-RUN-STATE.md`; this report is the summary.

## Where it is

| Repo | Branch | Draft PR | Commits |
|---|---|---|---|
| association_api | `claude/lending-retirement-inventory-crd699` | lotfi029/association_api#40 | LR-L1, LR-L2..L5, LR-L6..L7, LR-L7b, LR-Z, LR-FIX-1a..1d |
| association_web | `claude/lending-retirement-inventory-crd699` | lotfi029/association_web#25 | LR-W1..W2, LR-W4, LR-W3, LR-W3b, LR-Z, LR-FIX-1c..1d |

**Coupled release:** the two PRs merge and deploy together. Migrations: `InvLendingRetirement` (Inventory: 10 tables, 4
sequences, 2 insert-only ledgers), `BenLendingTimeline` (Beneficiaries: the `FamilyEvents` kind CHECK 1..13), and from LR-FIX-1
`LRFix1Opening` (`inv.Lendings.IsOpening`) and `LRFix1FoundKind` (kind CHECK 1..14). Additive only.
Take a `pg_dump` before deploying. Counts after deploy: catalog **208**, Admin 208, InventoryManager 81, Storekeeper 42,
`inv` tables 38 (`deploy/migrate/expect.env`, `scripts/cloud-verify.sh`).

## What was built

**API (Inventory + Beneficiaries)**
- Lendable products (`Products.IsLendable`, `DefaultLoanDays`), numbered units `AST_` with one write path
  (`LendableUnitWriter`, compare-and-set + an insert-only event row per change, R5), register-from-stock, maintenance,
  condition, receipt serials, receipt cancel → units Voided (R4). D12: lendable products are never distributed,
  transferred, returned, adjusted or issued to a kitchen.
- Lendings `LND_` (Draft → handover → returns → Returned / Cancelled), Fixed or Open periods, period changes (insert-only),
  pledge PDF + signed upload, returns `LRT_` with per-line outcome (to stock / maintenance / retirement / lost), historical
  entry for managers (R2), suspended household = warning only (R3), D7 stock invariant on every move.
- Retirement `RTR_`: unit and quantity lines, approve ≠ requester, reject restores, cancel by the requester.
- Beneficiaries: need-line check (`INeedLineDirectory`), timeline events (handover, period, return, retired, member died
  with a lending, moved by merge), member move blocked while holding units (R1), death never blocked (200 + warning), merge
  moves open lendings to the survivor (R6), household reads (summary, items, events, pledges, need links, member counts,
  CSV with Export, «كشف عهد المستفيد» PDF), list facet + columns.
- Reports: RP1 dashboard, RP2 lendings, RP3 unit history, RP4 utilisation, RP5 retirement, RP6 by donor, RP7 product
  history, RP8 household history, donor section. 4 new permissions only (`Inventory.Lending.View/Manage`,
  `Inventory.Retirement.Request/Approve`), Arabic resx entries for every new code (both files).

**Web (Angular, redesign v2)**
- Page «الإعارة» in Inventory: لوحة الإعارة · الإعارات · الأجهزة · طلبات التكهين; the lending page inline; M1 dialogs
  (period, return, cancel, handover, register, maintenance, condition, retirement request / decision).
- «إعارة جديدة» M6 wizard (household › units › purpose & period › pledge › review), presets from the beneficiary pages,
  «سجل الالتزام» strip, «لديه عهدة متأخرة» warning.
- Beneficiary pages: «العهد المعارة» tab, header chips, history category «الإعارة», «عهدة» badge, need-line links and
  «إعارة» action, list facet + column, status / death warnings.
- Donor profile «أجهزة معارة»; reports RP2, RP4, RP5, RP6, RP7 in the reports hub with CSV; product «قابل للإعارة»; receipt
  serials. Arabic only, dates dd/mm/yyyy, codes LTR, phone / tablet / desktop.

## LR-FIX-1 — the two implementation reviews

A blind review (code only) and a business review (plan, ERD, R1–R12, run state) found 18 items; every one is fixed (table in
the run state, «LR-FIX-1»). The ones that mattered most:
- **D7 could break** around the «قابل للإعارة» flag (drafts holding the product, fractional receipt lines, cancelling a receipt
  whose stock had been registered as units) — the toggle now refuses with open documents, every confirm re-checks, and a
  receipt cancel never leaves stock under the counted units.
- **A lost device could add phantom stock** when its request was cancelled or rejected — a lost line is final; a device found
  later comes back through «عُثر عليه» (stock +1, a household timeline row).
- **Historical lending was impossible** for registered units and there was no way to enter devices already with households —
  units take an acquired date; «قرض قائم» creates them directly on loan with no stock movement (the acceptance walk now uses it
  instead of the SQL date move).
- **Health leak**: a medical need category reached the free-text purpose — never prefilled, and hidden without Members.Health.
- **The wizard's household search ignored the text** (`search` instead of `searchText`), and a select fallback could pick the
  first person silently — both fixed and proved.

`fix1` (12 API proofs) failed 0/12 against the unfixed API and passes 12/12; the final gates ran on a fresh database
(`ams_modular_lrfix`, LR-DEV-F1).

## LR-FIX-3 — the final review before release

A last code-only review and a release-readiness review found one High and two Medium gaps around the stock/units rule and
Health redaction, all fixed with proofs that failed on the previous build: a pending retirement request now blocks the
«قابل للإعارة» switch (and is re-checked at approval), cancelling a household return checks the flag, and a deleted medical
need line no longer reveals the lending's purpose. The wizard no longer lets a normal lending be dated in the past. Eight
smaller follow-ups are listed in the run state («LR-FIX-3»); none breaks the stock rule or shows Health text. Whole LR set
58/58 on a fresh database; web proofs all pass.

## LR-FIX-2 — the second review

A second pair of reviews found 12 more items; all are fixed (table in the run state, «LR-FIX-2»):
- **D7 through reversals**: cancelling a distribution or a return to a supplier, or receiving a kitchen return, could put
  stock back for a product that had become lendable - now refused (400 `Product.IsLendable`).
- **«عُثر عليه»** reads the unit within the caller's warehouses and refuses a product that is no longer lendable.
- **Health**: the signed pledge of a medical lending is hidden from readers without Members.Health, like its purpose; a
  purpose can't be typed as the redaction text.
- **Web**: «الكل» filters can be chosen again; the opening-loan dialog offers the donor and «تغيير» really starts over; the
  found button follows the API's rule; retirement lines are named by product and donor.

`fix2` (7 API proofs) failed on the LR-FIX-1 build for every fix it targets and passes on the fix; the whole LR set is 54/54
on a fresh database (`ams_modular_lrfix3`).

## Proofs (Z re-run)

| Gate | Result |
|---|---|
| API LR runner `tools/proofs/lending/run.mjs` | **35/35** → LR-FIX-1: **47/47** (+ `fix1` 12/12; 0/12 on the unfixed API) |
| D7 invariant / history replay over the whole DB | **0 / 0 rows** (131 units, 292 events) → LR-FIX-1 fresh DB: 0 / 0 (30 units, 73 events) |
| `dotnet build -warnaserror`, `format-check`, `check-resx` (6 modules), `check-ledgers` | clean / exit 0 / 0 missing / OK |
| Web `ng lint`, `ng test`, `ng build`, date / hex / NameEn / secret gates | clean / 566 passed / clean / 0 |
| Web live proofs `lrw` · `lrw4` · `lrw3` | **21/21 · 17/17 · 12/12** → LR-FIX-1: 23/23 · 18/18 · 12/12, `lrfix` 18/18 |
| Acceptance walk `e2e/cloud/lrz.mjs` (4 roles) | **32/32** (LR-FIX-1 re-run 32/32, no SQL date move) |
| p95, 2,107 families | 10–30 ms on every lending read (budget 300 ms) |
| Regression `rv3 ds fam fc2` | pass, except `ds C1` after `rv3` in one process (shared fixture; `ds` alone 12/12) — LR-DEV-Z1 |

## Acceptance (plan §14) — per item

| # | Item | Result | Proof |
|---|---|---|---|
| 1 | 3 wheelchairs from the donor → 3 `AST_` units with the donor, stock 3 | ✓ | lrz A1 |
| 2 | From the need line → wizard → pledge printed → signed upload → handover; unit «لدى المستفيد», stock 2, line «تم», ledger «إعارة» | ✓ | lrz A2.0–A2.2 (Storekeeper) |
| 3 | Past expected date → dashboard and profile «متأخرة» with the phone | ✓ (an opening loan «قرض قائم», LR-FIX-1) | lrz A3.1–A3.2 |
| 4 | Extend with a reason → old/new dates; Open bed never overdue, returned → من/إلى + days | ✓ | lrz A4.1–A4.2 |
| 5 | 2 crutches: 1 good → PartiallyReturned (+1), 1 damaged → Returned, RTR pending, not lendable | ✓ | lrz A5 |
| 6 | Storekeeper can't approve; InventoryManager approves → «مُكهَّن», in the retirement report | ✓ | lrz A6.1–A6.3 |
| 7 | 5 blankets as a quantity line → stock −5 | ✓ | lrz A7 |
| 8 | Donor «أجهزة معارة»: 3 units, on loan, households served | ✓ | lrz A8 |
| 9 | Unit history in order; product «سجل إعارات الصنف» lists every loan | ✓ | lrz A9.1–A9.2 |
| 10 | Profile chips, «العهد المعارة» (now + history), events, «عهدة» badge, statement | ✓ | lrz A10.1–A10.4, lrw4 |
| 11 | Facet «متأخرة» → only overdue households; wizard warns «لديه عهدة متأخرة» | ✓ | lrz A11.1–A11.2 |
| 12 | Beneficiaries-only user: read-only, no values, no actions, no inventory menu | ✓ | lrz A12.1–A12.6 (`kproof.benviewer`) |

## Screenshots

`docs/proof-shots/LR-*.png` (23): the four «الإعارة» tabs and «العهد المعارة» at 390 / 768 / 1100 / 1440, the Storekeeper's
lending page, the Admin's history filter, the Beneficiaries-only view. KPROOF data only.

## Known gaps and notes

- BEN integration I1 (`BeneficiaryTarget`, `INeedDirectory`, `IBenefitSource`, `ams-beneficiary-picker`) is not on any
  branch; the plan §7.1 fallbacks are used (D-L1…D-L4). `IBenefitSource` is skipped — «العهد المعارة» covers the need.
- `AMS_TEST_PASSWORD` in this environment fails the password policy (no digit); the proofs derive a compliant one in memory
  (LR-DEV-ENV). Fix the environment value.
- `ds C1` / `rv3` share a fixture warehouse (LR-DEV-Z1) — run `ds` on its own or in a fresh process.
- Nothing merged, nothing deployed, no production touched; no data dumps or personal data committed.
