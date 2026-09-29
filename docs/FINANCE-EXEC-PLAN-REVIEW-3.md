# Review 3: final Finance execution plan (O1–O9, R1–R12, S1–S4)

**Verdict: accepted — execute F0 → F9 in one run, without stopping.**
Every earlier correction is in the plan. The notes below (N1–N7) are small and are folded into `FINANCE-EXEC-RUN-PROMPT.md`. The main change is **how the run behaves at decision points**: the owner wants no pauses, so every "stop and ask" becomes "apply the default, record it, continue".

---

## 1. Correction check

| Set | Status | Evidence in the plan |
|---|---|---|
| O1–O9 owner decisions | ✅ | Decisions table; tables = 15; events `VendorReceipt*`; `RequireDifferentApprover=false` |
| R1 no partial post | ✅ | F0 quotes the decorator; one-transaction opening balance; F4 proof |
| R1/R10 lock-all-accounts-first | ✅ | `LockAccountsAsync` single ordered `FOR UPDATE` |
| R2 document lock first | ✅ | `TransactionApproval` step 1; F3 same-transaction race |
| R3 reversal exempt from reservation | ✅ | reversal moved into F3; race set-up works |
| R4/S1 check order | ✅ | doc lock → scope 404 → status → self-approval → installments → accounts → active → period lock → post |
| R5, R6, R11 | ✅ | engine re-read; CLAUDE.md rules; `OrganizationCalendar.Today` |
| R7 credit | ✅ | Resume + Amend; check script; F5 proofs |
| R8, R9 | ✅ | no backfill; handlers never throw, `NeedsReview` |
| R10 | ✅ | zero 40P01 |
| R12 | ✅ | FileValidation in F3, CSV in F8 |
| S1 | ✅ | engine split; reconciliation recompute after account lock; F7 race proof ("never both 200" is right: txn first → recon 409 `SnapshotChanged`; recon first → txn 409 period lock) |
| S2 | ✅ | global lock order; F5 Y-approve / X-reverse race |
| S3 | ✅ | no engine fallback; F0 records the case |
| S4 | ✅ | F3 exit wording |

Counts are consistent everywhere: 15 `fin` tables, 8 sequences, 7 contexts, catalog 184, Admin 184 / FinanceManager 23 / Accountant 17, other roles 39/78/45/25/27/7/3.

---

## 2. Remaining notes (non-blocking)

| # | Note | Handling |
|---|---|---|
| **N1** | **Stop points conflict with "don't stop".** Step 0 (O1 gate), "stop and ask before F5" (R7) and "anything the plan doesn't cover: stop and ask". | O1: try to fix the environment (install the SDK from the allow-listed hosts, read the two vars); stop **only** if the SDK genuinely can't be installed or the database can't start — nothing can be built then. R7: apply the default (credit stays, «رصيد دائن», no refund, Complete refused while credit > 0 unless waived). Anything else: choose the plan's default or the closest existing precedent (Kitchen/Inventory), record it under "Decisions taken" with the reason, continue. |
| N2 | **Permission changes need a new token.** The kitchen-only accountant's deny override (and any `FundAccess` change) only reaches the JWT on the next login/refresh. | `kproof-data.mjs` sets the override and `FundAccess` **before** `finlib.mjs` logs that user in; re-login after any change in a proof. |
| N3 | **Reconciliation adjustment through `TransactionApproval`.** The adjustment document is created inside the same transaction, so step 1 (`FOR UPDATE` on the document) has no committed row to lock. | `TransactionApproval` accepts an already-owned new document (skip step 1, keep the rest); the reconciliation row lock is the serialising lock. |
| N4 | **Reconciliation date.** A reconciliation dated in the future would block today's reversals (the period lock). | `AsOfDate ≤ OrganizationCalendar.Today` → else 400. |
| N5 | **Other paths that undo a confirmed receipt.** F6 publishes the cancel event from `CancelStockReceipt`'s Confirmed branch only. | F0 greps every handler that changes a Confirmed receipt's status (PO-linked cancel included) and lists them; each one publishes `VendorReceiptCancelled`. |
| N6 | **Season ↔ kitchen check** needs the season's kitchen id. | F0 confirms `IKitchenSeasonReader.GetAsync` returns `KitchenId`; if not, add it (additive, nullable-safe). |
| N7 | **Concurrency exception on account edits.** An account rename loaded before an engine post fails on `xmin` at save. | Confirm `DbUpdateConcurrencyException` maps to 409 in `GlobalExceptionHandler` (INV-FIX-7 precedent); record it. |

---

## 3. Run instructions

Use `FINANCE-EXEC-RUN-PROMPT.md`. It tells Claude Code to run Step 0 and F0 → F9 back to back: one commit per session, push after each, PROGRESS as the resume point, no pauses.
