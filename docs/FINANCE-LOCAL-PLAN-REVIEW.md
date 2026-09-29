# Review 4: Finance local execution plan (Windows, `D:\Freelance\Association\repos\accosiation_api`)

**Verdict: accepted — run it now, F0 → F9, without stopping.** Design, sessions, proofs and decisions are unchanged from the approved plan (O1–O9, R1–R12, S1–S4, N1–N7), and the §2 facts are real findings with file:line (the S3 case — `DomainEventDispatchDecorator` rolls back on a failure `Result` — removes the last open design question). Six local-mechanics notes (L1–L6) below; apply them while running.

---

## 1. Checks

| Item | Result |
|---|---|
| O1–O9, R1–R12, S1–S4, N1–N7 carried over | ✅ all present (§3, §4, §6) |
| S3 resolved | ✅ decorator commits / rolls back (`DomainEventDispatchDecorator.cs:45-62, 78-95`) → no engine or handler transaction |
| N5 / N6 / N7 resolved | ✅ only `CancelStockReceipt` Confirmed branch; `SeasonRef.KitchenId` exists; 40P01/concurrency → 409 (so R10 checks **both 200 and** zero 40P01 in the log — correct) |
| Counts | ✅ catalog 161 = 38+57+49+8+9 → 184; Accountant 17 = 8 Views + AllFunds + 4 Transactions + 2 Sponsorships + Prepare + Export; 15 tables; 8 sequences; 7 contexts |
| `fix5.mjs:139` count trap | ✅ good catch — without it the baseline suite breaks at F1 |
| Seeder order | ✅ Finance's permission source is registered before Hr seeds, so `FinanceRoleSeeder` sees it |
| Stop rule | ✅ one stop only (Postgres won't start after 3 retries) |

---

## 2. Local-mechanics notes

| # | Severity | Finding | Change |
|---|---|---|---|
| **L1** | MEDIUM | **Shell and encoding.** The command table mixes Git Bash (`MSYS_NO_PATHCONV`, `< file`) and PowerShell (`Get-NetTCPConnection`, `$env:`). PowerShell has no `<` input redirection, and piping a file into a native command in Windows PowerShell uses `$OutputEncoding` (ASCII in 5.1) — **Arabic in SQL files or seed text would be corrupted**. | Run every `docker exec … psql` / `pg_dump` / `docker cp` / SQL-file command in **Git Bash** (`bash -lc`), never piped from PowerShell. In bash, read User-scope vars with `powershell -NoProfile -c "[Environment]::GetEnvironmentVariable('AMS_ADMIN_USER','User')"` in the same command. Use PowerShell only for the port/process commands. Proof after F1: `SELECT "NameAr" FROM fin."Funds"` shows «صندوق الخير العام» correctly. |
| **L2** | MEDIUM | **How the new finance users get a password locally.** `financeFixture` creates employees via `POST /api/employees` and logs in via `userToken`, but locally there is no `AMS_TEST_PASSWORD`, and `seed-users.mjs` must not run on dev. The plan doesn't say how the new users' password is set. | Use **exactly the mechanism `lib.mjs` `roleUser`/`userToken` already uses** for the existing local kproof users (read it in F0 and quote it). If that mechanism is "grant access + reset password to a per-run secret held in memory", do the same through `GrantAccess`/`ResetPassword`; never write a password to disk or print it. Record the choice in F1. The fixture is idempotent: find by email first. |
| L3 | MINOR | Other hard-coded counts besides `fix5.mjs:139` and the cloud scripts. | F1: `grep -rn "161\|Admin.*161\|KitchenManager" scripts/` and update every catalog / role-map expectation found (record the list). |
| L4 | MINOR | Step 0.3 says "confirm the dev DB is at FIX-6" but not what to do if it isn't. | If migrations are pending: take the dump first, apply the pending migrations per context, re-check `has-pending-model-changes`, record it — don't stop. |
| L5 | MINOR | Starting the dev API "in the background" from a tool call: a plain `dotnet run` blocks the call. | Use the shell's background run (or `Start-Process -NoNewWindow -RedirectStandardOutput`), then poll `GET /health` until 200 (max 60 s) before running proofs. Stop it before every build (locked DLLs). |
| L6 | MINOR | Branch creation assumes no remote `finance` exists. | `git ls-remote --heads origin finance` first. If it exists and isn't an ancestor of the plan, stop-free rule: create `finance-local` instead, record it, and use that branch for pushes and the PR. |

---

## 3. Next step

Paste `FINANCE-LOCAL-RUN-PROMPT.md` into the Claude Code session opened at `D:\Freelance\Association\repos\accosiation_api`.
