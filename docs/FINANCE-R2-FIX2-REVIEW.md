# R2-FIX-2: implementation review

**I read the code itself**: commit `2114a3e`, merged into master as `f8110ac` (PR #22). I compared it against `FINANCE-R2-FIX2-PROMPT.md`, the plan review R1–R5 and the session's report.

## Verdict: accepted, move on to R2W-FU

| Item | In the code | OK |
|---|---|---|
| F-1 | `/lookups/employees` now uses `RequireAnyPermission(…, Assets.Manage)`. `wa 2` was updated to the new rule: both accountants get 200 and the LoansOfficer 403. | ✔ |
| F-2 | `LoanCollectionRules.BeforeOpening` is one rule, used by the preview arm (after FutureDate), the record map and `LoanLedger.CheckApproval`. That last one runs under the loan lock. The error has `Args` = `yyyy-MM-dd` (invariant), in ar and en. | ✔ |
| F-3 | `ReversalRules` and the approval re-check return `Loan.ReverseWriteOffFirst` for WrittenOff. Active and Paid still reverse; other statuses keep `Loan.NotActive`. | ✔ |
| F-4 | The seeder logs a Warning per repair (loan number, rows reversed / re-inserted, cause number), a Warning per skipped hole (no cause, or no change) and an Information summary. The logger comes from `ILoggerFactory`, with `NullLogger` as fallback. | ✔ |
| F-5 | A-3 `check` = `Ok` / `AmountDiffers`; the contract doc comment is updated. | ✔ |
| F-6 | A string-code table keyed by (group, code), with the web's words verbatim and a pass-through for unknown codes. No reader yet. The R3 grep found no output that writes these codes, and this is recorded. | ✔ |
| E-2 | `api_running_pid` (pidfile, then the :5280 listener) + `api_older_than_build` (dll mtime vs the process elapsed time) + `stop_api_pid` (waits for `/health` to drop). `stop_pidfile` moved into `cloud-common.sh`. | ✔ (see n1) |
| E-3 | The PGDG source is a shared helper; the 17 client tools come first on PATH. | ✔ |
| E-4 | `format-check.sh` copies tracked **and untracked** files (R1) into a temp dir, converts them to CRLF, runs `verify-no-changes`, and has a `FORMAT_CHECK_BREAK=1` control. It's called from `cloud-verify.sh`. The checkout is never touched. | ✔ |
| E-5 | `: "${VAR:=default}"; export`, so an existing value wins. | ✔ |

## Notes (none block R2W-FU)

| # | Note | Action |
|---|---|---|
| n1 | `api_running_pid`'s fallback uses `lsof`, which `ams-cloud-init.sh` doesn't install. Without the pidfile, an old API on :5280 would go undetected; the script would fall back to the old "already healthy" behaviour. | Next API session: add `lsof` (or `iproute2` + `ss -ltnp`) to the `need_pkgs` list. One line. |
| n2 | **No dev-database suite run.** The cloud API environment's admin password is unknown, so the suite ran on fresh only (336/336). That's acceptable here: there's no migration, and the change is small and fully covered on fresh. | Nothing to fix in code. See «Environment» below. |
| n3 | The two branches no API path reaches (F-2 at approval, F-3 for a status other than WrittenOff) are code-quoted, not run. | Accepted. |
| n4 | `RecordLoanCollectionHandler` now reads the loan before the blocked check, one query earlier than before. | Accepted. |

## Environment, before R2W-FU (correcting my earlier advice)

- **Only the API environment's `AMS_TEST_PASSWORD` lacked a digit.** The web environment's value worked through all of R2W0–R2W9.
- **Don't change the web environment's value:** its database's admin was set with it, and changing it would lock you out there too.
- **API environment:** add a digit to `AMS_TEST_PASSWORD` for future sessions. A new session there should then use a fresh database (as R2-FIX-2 did), because the old one's admin password is unknown.
- **The R2W-FU prompt is updated:**
  - the API target is `master` @ `f8110ac`;
  - step 0: if the admin login fails, bring up a fresh database instead of recovering the password;
  - the two new codes are mapped (`Loan.CollectionBeforeOpening` → the collect date field; `Loan.ReverseWriteOffFirst` → the reversal message).
