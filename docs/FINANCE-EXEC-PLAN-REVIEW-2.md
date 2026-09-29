# Review 2: revised Finance execution plan (O1–O9 + R1–R12)

**Verdict: accepted. Start Step 0.** Apply S1–S3 while building (they are small ordering rules, not re-planning).

## 1. R1–R12 check

| # | Applied? | Note |
|---|---|---|
| R1 | ✅ | F0 quotes the decorator; opening balance in one transaction; F4 proof. |
| R1/R10 conflict | ✅ **Good catch by the session** | Locking every touched account up front in Id order (one `FOR UPDATE` statement) is the right fix — better than my "negatives first", which alone would deadlock A→B vs B→A. |
| R2 | ✅ | Tracked `FromSql … FOR UPDATE` first; same-transaction race proof in F3. |
| R3 | ✅ | Reversal creation exempt; pending reversals count in other reservations; reversal moved to F3. The set-up now works (1000 → pending 1000 → reversal 300 → balance 700 → race). |
| R4–R6 | ✅ | — |
| R7 | ✅ | Stop-and-ask before F5, default recorded, new check script. |
| R8–R12 | ✅ | — |

## 2. Remaining points

| # | Severity | Finding | Change |
|---|---|---|---|
| **S1** | MEDIUM | **Checks that depend on account state run before the account lock.** `TransactionApproval` checks the period lock *before* the engine locks the accounts. Race: a transaction dated ≤ D passes the period-lock check → a reconciliation of the same account at D approves and commits → the transaction's engine then locks the account and posts into the reconciled period. Same gap in F7: "Approve recomputes the balance" happens before the engine's lock, so a posting can slip in between the recompute and the adjustment. | Split the engine into `LockAccountsAsync` (the one ordered `FOR UPDATE`) and `PostAsync`. Order in `TransactionApproval`: lock document → fund scope 404 → status 409 → self-approval 409 → **lock accounts** → active account/fund 409 → **period lock** 409 → post. Reconciliation approve: lock reconciliation → lock account → **recompute snapshot** (409 `SnapshotChanged`) → post adjustment. `PostAsync` may re-issue the lock (re-entrant in the same transaction). |
| **S2** | MEDIUM | **Lock order across document types isn't fixed.** Payment approval locks installments then accounts; a payment *reversal* reaches the accounts (engine) and then un-allocates installments. Approving payment Y while reversing payment X on the same sponsorship and account can deadlock. | One global lock order, written in CLAUDE.md and followed everywhere: **document row → sponsorship installments → accounts**. A payment reversal locks the installments of the original payment's sponsorship *before* calling the engine. F5 proof: approve payment Y and reverse payment X concurrently → both 200, zero 40P01, both check scripts 0 rows. |
| **S3** | MINOR | **Engine fallback transaction.** "Opens its own transaction if none is current" can't work from inside the engine: the engine can't commit, because the caller's `SaveChangesAsync` comes later. | If F0 confirms the decorator transaction rolls back on a failure `Result` (expected, per CLAUDE.md H3), drop the fallback. If it does not, the fix goes in `TransactionApproval` / the opening-balance handler (begin → engine → `SaveChangesAsync` → commit, rollback on failure), not in the engine. Record which. |
| S4 | NOTE | F3 exit "expense > balance → 409 at approve": submit's reservation blocks the set-up — reach it with the R3 path (a reversal lowering the balance), the same as the race proof. | Wording only. |

## 3. Counts

Unchanged and consistent: 15 `fin` tables, 7 contexts, catalog 184, Admin 184 / FinanceManager 23 / Accountant 17, other roles 39/78/45/25/27/7/3, 8 sequences.
