# R2-FIX-2: plan review + run prompt

## Review

**Verdict: approve, with 5 small corrections.**
- The file:line map, the shared F-2 helper used by preview, record and approval, and F-3 keeping `Paid` reversible are right.
- The F-4 repro is a real repro through the old code (a worktree at `e761607` on a scratch DB), not a manual UPDATE. That's the right approach.

**Why the review file was missing:** `FINANCE-R2-IMPLEMENTATION-REVIEW-2.md` and the two prompts are in your local `docs/` but weren't committed and pushed before the session started. The session correctly used the prompt's table as the spec. **Push them** (API: the review + FIX2 prompt; web: the review + FU prompt) before R2W-FU, because that prompt reads the review.

| # | Point | Correction |
|---|---|---|
| R1 | **E-4 copies `git ls-files` only.** Files the session creates are untracked until it stages them, so the format gate would skip exactly the new code. | Copy `git ls-files --cached --others --exclude-standard`. Proof: create an untracked badly formatted `.cs` file in the copy's source (then remove it) → exit ≠ 0. |
| R2 | **The F-2 proofs hard-code 2026-10-05 / 10-01.** If the session runs on another day, "as of today" moves. | Use the run's `today` (as `loanmath.mjs` does): asOf = today, the refused date = today − 4 days. |
| R3 | **F-6 adds a table nothing reads.** That's acceptable (owner: no endpoint), but C7 asked for parity where the API itself writes these words. | Grep the API's CSV and printed outputs (the statement, the collections register, payroll documents) for raw `State`/`Check`/`Kind` codes. Where one is written, write the label from the new table instead. If there are none, keep the table as is and record "no API output uses them". |
| R4 | **The F-4 scratch repro** must not touch dev. | Use a scratch DB name (`ams_modular_fix2_hole`) and port :5282, separate from the fresh-suite DB on :5281. Time-box it to 3 attempts, then quote the code. Drop only the scratch DBs this session created. |
| R5 | **E-2 `pgrep -f 'src/Api'`** can match the old worktree's API (R4) or other processes. | Use the pidfile first. Fall back to `pgrep` only on the `:5280` listener's pid (`ss -ltnp`/`lsof -i :5280`). |

## Run prompt

Paste everything below the line into the same session, as the reply to its plan.

---

Your R2-FIX-2 plan is **approved**. Run it in full, with these corrections. Where a correction and the plan differ, **the correction wins**.

1. **R1: E-4 copies untracked files too.**
   - `format-check.sh` copies `git ls-files --cached --others --exclude-standard`.
   - Add a proof: an untracked, badly formatted `.cs` file → exit ≠ 0. Remove the file afterwards, and show `git status` clean.
2. **R2: F-2 dates come from the run's today.**
   - asOf = today; the refused date = today − 4 days; the accepted date = today.
   - Quote the dates used.
3. **R3: F-6 labels where the API writes the codes.**
   - Grep the CSV and print outputs (statement, collections register, payroll) for raw `State` / `Check` / `Kind` codes. Wherever one is written for a person to read, use `FinanceEnumLabels.Code(…)`.
   - If there are none, record «no API output uses them» in «Decisions taken».
4. **R4: the F-4 scratch repro is isolated.**
   - DB `ams_modular_fix2_hole`, the old worktree API on :5282 (the fresh suite keeps :5281). Never point the old build at dev.
   - At most 3 attempts; otherwise quote the code.
   - Drop only the scratch DBs this session created, and say so.
5. **R5: E-2 finds the API process precisely.**
   - The pidfile first; otherwise the pid of the :5280 listener. Never a bare `pgrep -f 'src/Api'`.

Everything else stands:
- the gates and counts;
- the full suite on dev and on fresh;
- one commit `R2-FIX-2: …`, pushed;
- a **draft PR into `master`**; never push or merge `master`;
- no manual UPDATE and no deletes of user data (BR-007).

In the final summary, add the web contract notes delta, with these exact texts:
- `Loan.CollectionBeforeOpening` (400, Args = the asOf date);
- `Loan.ReverseWriteOffFirst` (409);
- A-3 `check` = `Ok` / `AmountDiffers`;
- `/lookups/employees` now also accepts `Finance.Assets.Manage`.
