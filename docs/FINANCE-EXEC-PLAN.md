# Finance module (F0–F9): local execution plan

## Context

The owner's Finance execution plan is final and approved. It covers O1–O9, R1–R12, S1–S4 and N1–N7
(`D:\Freelance\Association\docs\FINANCE-EXEC-PLAN-REVIEW-3.md`) and is run under `FINANCE-EXEC-RUN-PROMPT.md`.
- It adds a module `Finance`, with schema `fin`, specified in `FINANCE-MODULE-PLAN.md`:
  - funds, plus cash and bank accounts whose balance changes only through an insert-only money ledger;
  - fund scope;
  - income, expenses and transfers, with maker-checker approval and reversal;
  - sponsorships, with a schedule and FIFO allocation;
  - a vendor-receipt event from Inventory that creates a Draft expense;
  - reconciliation with a period lock;
  - reports.
- It was written for a **cloud** session: port :5544 via `cloud-setup.sh`, SDK installed from allow-listed hosts, `AMS_TEST_PASSWORD`.
- This session runs **locally on Windows** instead, in `D:\Freelance\Association\repos\accosiation_api`.

The design, sessions, proofs and decisions stay exactly as approved. This file adds three things:
1. the local way to run each step;
2. the facts already re-confirmed in the code while planning;
3. the plan itself, so it survives context compaction.

F0 saves this file as `docs/FINANCE-EXEC-PLAN.md`.

**Run rule:** Step 0 → F0 → … → F9 in one continuous run. After each session:
1. gates;
2. PROGRESS `## FINANCE F<n>`;
3. CLAUDE.md `### F<n> corrections to the plan, made while building it`;
4. one commit `F<n>: <summary>`, ending `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`;
5. `git push origin finance`;
6. the next session.

PROGRESS and `git log` are the resume point; never redo a committed session. A failed gate or proof is work to fix, not a reason to stop.

**Decision rule when something is uncovered:** use the plan's default. Failing that, the closest Kitchen/Inventory precedent. Failing that, the most conservative option (reject rather than allow; never lose money data). Record it under "Decisions taken" with the reason and the alternative.

**The only allowed stop:** Postgres cannot start after 3 retries. The .NET SDK is already installed here. Then report exactly what failed and write nothing.

---

## 1. Step 0, run locally (replaces the cloud O1 gate)

Checked while planning:
- .NET SDK 10.0.400 is installed.
- `node` is v24.
- The container `ams-modular-postgres` exists, but is **Exited**; its volume `accosiation_api_ams_modular_pgdata` exists.
- User-secrets hold `AMS_SEED_ADMIN_PASSWORD`, `JwtSettings:Key` and `ConnectionStrings:DefaultConnection`.
- Windows User env holds `AMS_ADMIN_USER` and `AMS_ADMIN_PASSWORD`.
- `psql` and `pg_dump` are not on PATH; always go through `docker exec`.
- `origin/master` is `3389e01`, the merge of PR #9. Its tree is identical to `kitchen-fix6` `b4051c0`.

Steps:
1. `docker compose up -d`, then `docker exec ams-modular-postgres pg_isready -U postgres -d ams_modular`. Retry at most 3 times.
2. `git fetch origin`, then `git ls-remote --heads origin finance` (L6), then `git checkout -b finance origin/master`.
3. Confirm the dev DB is at the FIX-6 state: `has-pending-model-changes` is clean for the 6 current contexts, and the last rows of `public."__EFMigrationsHistory"` match. If not, apply L4.
4. Build, start the dev API, and run the **baseline suite** (86 proofs: kw 13, ds 11, ks1 8, ks2 6, se1 5, se2 5, se3 4, fix1 9, fix2 5, fix4 5, fix5 7, fix6 8). Quote the table.
5. Take `docs/finance-baseline/F0-pre.dump`.

### Local commands (use these everywhere the approved plan says "cloud")

| Need | Local command |
|---|---|
| psql | `docker exec ams-modular-postgres psql -U postgres -d ams_modular -v ON_ERROR_STOP=1 -c "…"` |
| SQL file | `docker exec -i ams-modular-postgres psql -U postgres -d ams_modular -At -v ON_ERROR_STOP=1 < scripts/kproof/sql/fin_balance_check.sql` |
| Dump before a migrating session | `MSYS_NO_PATHCONV=1 docker exec ams-modular-postgres pg_dump -Fc -U postgres -f /tmp/F<n>-pre.dump ams_modular`, then `MSYS_NO_PATHCONV=1 docker cp ams-modular-postgres:/tmp/F<n>-pre.dump docs/finance-baseline/F<n>-pre.dump`. Check the size is > 0. |
| Dev API (:5280) | Stop it before every build: running DLLs are locked. Stop with `Get-NetTCPConnection -LocalPort 5280 -State Listen \| % { Stop-Process -Id $_.OwningProcess }`. Start it in the background with `dotnet run --project src/Api --no-build > <scratchpad>\api-dev.log 2>&1`. The launch profile gives :5280 and Development. The log is `AMS_API_LOG`, grepped for 40P01. |
| Suite | In one PowerShell call, copy `AMS_ADMIN_USER`/`AMS_ADMIN_PASSWORD` from User scope into `$env:`, set `AMS_KPROOF_DB=ams_modular`, `AMS_KPROOF_CONFIRM=ams_modular` and `AMS_API_LOG`, then run `node scripts/kproof/proofs/run.mjs fin<n>`. The mode is LOCAL. |
| Fresh DB `ams_modular_fin_fresh` | Drop and create it via `docker exec … psql -c`. Generate `dotnet ef migrations script --idempotent --context <X> --project <proj> --startup-project <proj> -o <scratchpad>\<X>.sql` for the 7 contexts in SchemaOrder: Shared (`src/BuildingBlocks/BuildingBlocks.csproj`), Hr, Inventory, Suppliers, Beneficiaries, Kitchen, Finance. Apply each with `docker exec -i … psql -d ams_modular_fin_fresh -v ON_ERROR_STOP=1 <`. **Keep the DB.** |
| Second API (:5281) | Set these in the process env only: `ASPNETCORE_URLS=http://localhost:5281`, `ASPNETCORE_ENVIRONMENT=Development`, and `ConnectionStrings__DefaultConnection` pointing at the fresh DB. Run `dotnet run --project src/Api --no-launch-profile --no-build`. Use `BackgroundLoops__Enabled=false` for the F1 count and boot checks. **For F9's suite, loops must be ON** (outbox-driven proofs ks2, se2 and fin6). |
| Users on the fresh DB | Run `seed-users.mjs` + `kproof-data.mjs`, then `run.mjs`, all in one PowerShell call. Set `AMS_SEED_ADMIN_PASSWORD` from the user-secret, generate a throwaway `AMS_TEST_PASSWORD` in-process, and set `AMS_ADMIN_USER=admin@local` and `AMS_ADMIN_PASSWORD` to that throwaway (the FIX-6 W9 precedent). Nothing is printed or stored. |
| Secret gate | A node one-liner reads the user-secrets and the User env in memory. It counts matches of the two passwords and the JWT key in `git diff --cached`, and prints only the counts. |
| Push / PR | `git push -u origin finance` after every commit. After F9: `gh pr create --draft --base master --head finance`, with the body ending in `🤖 Generated with [Claude Code](https://claude.com/claude-code)`. Then the ccd_pr tools: `get_status`, `bind_pr` if the PR isn't reported, and read CI. This is the prompt's "subscribe". Never merge; no auto-merge. |

**kproof users locally (a deviation, recorded in F2):**
- `seed-users.mjs` and `kproof-data.mjs` say "Linux cloud container only". On the dev DB they would reset every kproof password.
- So `users.json` still gains `kproof.accountant`, `kproof.financemanager` and `kproof.kitchenaccountant`, which lets cloud seeds create them.
- The local work happens in `proofs/finlib.mjs`: `financeFixture(f)` runs in both modes and is idempotent. It:
  1. creates each missing finance user through `POST /api/employees`;
  2. assigns the role with `POST /api/employees/{id}/roles/{roleId}`;
  3. for the kitchen-only accountant, sets the deny override (`POST /api/employees/{id}/permissions/deny {permission:"Finance.Funds.AllFunds", reason, expiresAt:null}`) and its `FundAccess` to the Kitchen fund **before** its first login (N2);
  4. logs users in through lib.mjs `userToken`.
- It is built from lib.mjs's `adminToken`, `roleUser` and `userToken`.
- Any proof that changes permissions or fund access logs in again.

### Local-mechanics notes L1–L6 (`FINANCE-LOCAL-PLAN-REVIEW.md`; applied while running)

- **L1, shell and encoding.**
  - Every `docker exec … psql`, `pg_dump`, `docker cp` and SQL-file command runs in **Git Bash** (the Bash tool, or `bash -lc`). Never pipe from PowerShell: it has no `<`, and ASCII pipe encoding corrupts Arabic.
  - Inside bash, read User-scope vars with `powershell -NoProfile -c "[Environment]::GetEnvironmentVariable('<NAME>','User')"`, in the same command, never echoed.
  - PowerShell is only for port and process commands.
  - After F1, prove the Arabic round-trip: `SELECT "NameAr" FROM fin."Funds"` returns «صندوق الخير العام».
- **L2, finance users' password.**
  - LOCAL `lib.mjs` `userToken` (lines ~119-140) already handles this. It logs in with `kproofPassword()`, which is the `AMS_SEED_ADMIN_PASSWORD` user-secret read into memory. On failure, the admin grants access (or resets) with an in-memory `tempPassword()`; the user logs in and changes it to the kproof password.
  - `financeFixture` uses exactly that. It finds each user by email or national id first (`findEmployee` shape), creates the user only if missing, and assigns the role only if not already held.
  - F0 quotes the mechanism. F1 records the choice.
  - No password is ever written or printed.
- **L3.** In F1, `grep -rn "161\|Admin.*161\|KitchenManager" scripts/` and update every catalog or role-map expectation found: `fix5.mjs:139`, `cloud-verify.sh`, `cloud-fresh-check.sh`, and anything else. List them in PROGRESS.
- **L4.** If Step 0 finds pending migrations on dev: dump first, apply the pending migrations per context, re-check `has-pending-model-changes`, and record it. Don't stop.
- **L5.**
  - Start the dev API with the Bash tool's `run_in_background` (or `Start-Process -NoNewWindow` with redirected output) into the log.
  - Poll `GET http://localhost:5280/health` until 200, at most 60 s, before proofs.
  - Stop it before every build.
- **L6.** Run `git ls-remote --heads origin finance` before creating the branch. If a remote `finance` exists and isn't from this plan, use `finance-local` for pushes and the PR, and record it.

---

## 2. Facts re-confirmed while planning (F0 re-quotes them in PROGRESS with file:line)

Paths are under `src/`.

| Plan item | Finding |
|---|---|
| **R1/S3** | `BuildingBlocks/Behaviors/DomainEventDispatchDecorator.cs:45` and `:78` call `BeginTransactionAsync`. `:49-62` and `:82-95` commit on success and **`RollbackAsync` on a failure `Result`**; an exception disposes the transaction uncommitted. **S3 case: the decorator rolls back, so there is no fallback transaction anywhere.** The engine's raw updates, earlier saves and ledger rows all undo together on a failed `Result`. |
| **N7** | `Api/GlobalExceptionHandler.cs:39,46,72`: `DbUpdateConcurrencyException`, 23505, 40P01 and 40001 → 409. A deadlock surfaces as 409 `Concurrency.Conflict` (:82), so the R10 proof checks **both 200** *and* zero 40P01 in the log. |
| **N5** | Only `CancelStockReceipt` changes a Confirmed receipt's status: the Confirmed branch at `:57-112`, with `receipt.Cancel` at `:110` and the save at `:111`. `CancelPurchaseOrder` is blocked while receipts exist (`PurchaseOrders.cs:479`). Close-short never touches receipts (`:530`). There is no raw SQL on `StockReceipts`. |
| **N6** | `Kitchen.Contracts/IKitchenSeasonReader.cs:14`: `SeasonRef(Id, Code, NameAr, Guid KitchenId, Status)`. `GetAsync(ids)` exists at `:11`; there is no list or search (F6 adds `SearchAsync`). `IKitchenDirectory` has only `GetAsync` (`:13`); F6 adds `SearchAsync`. |
| Receipt data (F6) | `ConfirmStockReceipt.cs`: Money kind rejected at `:70-72`; `receipt.Confirm` at `:122`; `StockReceived` at `:127`; PO publish at `:131-134`; final save at `:136`, with an earlier save at `:193` inside batch creation. `StockReceipt` has `SupplierId`, `WarehouseId`, `PurchaseOrderId?` (`:47`) and `SeasonId?` (`:53`). `StockReceiptItem.UnitValue` is `decimal?` (18,2). The kitchen comes from `PurchaseOrderReceiving.KitchenIdAsync` (`:49-50`, internal: warehouse `KitchenId` ?? `order.SourceKitchenId`). |
| Suppliers | `ISupplierDirectory.GetAsync(ids)` → `SupplierRef(Id, NameAr, NameEn, string SupplierType, IsActive)`. `SupplierType` is a **string** in Contracts: the vendor check is `== "Vendor"`. There is no `SearchAsync`; pickers use `/api/suppliers/lookup`, gated at `SupplierEndpoints.cs:38` with `RequireAnyPermission(Suppliers.View, Kitchen.Store.View)`. `Suppliers.Infrastructure.csproj:13-14` already references `Kitchen.Contracts`. |
| Other contracts | `IBeneficiaryDirectory.GetAsync` / `SearchAsync(search, take, activeOnly)` exist. So do `IEmployeeDirectory.GetAsync`, `SearchAsync`, `GetProfilesAsync` and `GetIdsInDepartmentsAsync`. |
| FileValidation (R12, F3) | `Hr.Application/Features/Employees/FileValidation.cs:29`, `internal`, is tied to `HrDbContext` settings. **Promote only the pure part**: the magic-byte `MatchesSignature` (`:88-95`) and `ContentTypeFor` (`:80`) go to `BuildingBlocks.Web.Files.FileSignatures`, and Hr delegates to it. Size and extension limits stay settings-driven: Hr's in `hr.settings`, Finance's in `fin.Settings`. The upload endpoint shape to copy is `Inventory.Infrastructure/Endpoints/DistributionEndpoints.cs:105-117` (`BoundedStreamReader`, 413, `.DisableAntiforgery()`), with the handler's `WriteTempAsync` / `Commit` / `DeleteAsync` from `DistributionProof.cs:82-106`. |
| CSV guard (R12, F8) | `Kitchen.Infrastructure/Endpoints/KitchenReportEndpoints.cs:185-200`, private `Cell(object?)`: the guard at `:194` and quoting at `:199`. The file is written as UTF-8 with a BOM (`:33-47`). |
| Kitchen template | `KitchenModule.cs:25-51` covers the DbContext, the permission source, scoped context and readers, `AddModuleCqrs(Assembly.Load("Kitchen.Application"))`, `AddModuleIntegrationEvents(typeof(KitchenModule).Assembly)` and `MapModuleEndpoints`. **There is no `SeedAsync`**, so `FinanceModule.SeedAsync` copies `InventoryModule.cs:65-69` and `InventorySettingsSeeder`. `InternalsVisibleTo` is in **`AssemblyInfo.cs`**, not the csproj: Domain → Infrastructure and Application; Infrastructure → Application. The analyzer `ProjectReference` is in Application `:27` and Infrastructure `:22`. `xmin` is set per configuration: `builder.Property<uint>("xmin").IsRowVersion()`. |
| Engine template | `KitchenStockEngine.cs` uses `ExecuteUpdateAsync` for the conditional decrement and has no `FOR UPDATE`. It has one AMS0002 pragma per method. `FOR UPDATE` precedent: `ConfirmMealDistribution.cs:104`. The `SqlQuery<Guid>` scalar needs `AS "Value"` (the C3 rule). |
| Ledger trigger | `InitialKit.cs:1076-1097` (function, row trigger, no-truncate statement trigger, `REVOKE`); collation at `:20-21`. `DocumentNumbering.cs:15-31` does `nextval` in the current transaction. |
| Scope template | `IKitchenContext` + `KitchenContext.cs:13-29`: a sync `.ToList()`, lazily cached per scope; `Has*` is a pure permission check. `KitchenScopeExtensions.cs:22` has one overload per entity. `KitchenScopeGuard.cs:18,41` returns `KitchenErrors.NotFound`, i.e. 404. |
| AMS0002 | `Ams.Analyzers/ScopeAnalyzer.cs:106-114` `ScopedSetTypeNames`; `:128-137` gate names; messages at `:142-168`. None of FinancialAccount, FinancialTransaction, MoneyLedgerEntry, Sponsorship or Reconciliation exists anywhere, so no collision. |
| Permissions | Catalog **161** = Hr 38 + Inventory 57 + Kitchen 49 + Suppliers 8 + Beneficiaries 9. `PermissionRegistry.cs:22` throws on an `ExpectedCount` mismatch. `PermissionDefinition(Permission, Module, Entity, Action, LabelAr, LabelEn?, IsDangerous, ImpliedBy)`. |
| Seeding | `HrModule.cs:121-128` order: Lookup, Role, RoleClaim, InventoryRole, KitchenRole, Admin, Settings. `FinanceRoleSeeder` goes after `KitchenRoleSeeder`. Markers are rows in `hr.settings` (`KitchenRoleSeeder.cs:30-38,128-183`). `RoleClaimSeeder.SeedRoleAsync` throws on an unknown permission or a missing role (`:79-94`). Admin gets `registry.All` on every boot (`:36`). Module seed order follows `Program.cs:25-32` (Hr first), so Hr's seeder already sees Finance's permission source. |
| Settings pattern | Kitchen has no settings table. Inventory's pattern: `Setting` (string key, `IAuditable`); `InventorySettingsReader` (`GetBool`/`GetDecimal`/`GetInt`/`GetEnumAsync`, invariant culture); `InventorySettingsEndpoints.cs:27,34` → `BorrowedSettingsPermissions.View`/`Update` (`"Settings.View"`/`"Settings.Update"`); `InventorySettingsSeeder`. |
| Deny override | `Hr.Infrastructure/Endpoints/PermissionEndpoints.cs:73-79`: `POST /api/employees/{id}/permissions/deny`, body `(Permission, Reason, ExpiresAt?)`, gated `HR.Employees.AssignPermissions`. |
| Stale counts to fix | `scripts/cloud-fresh-check.sh:6,55` expects 153, but it is 161: fix in F0, then 184 in F1. `scripts/kproof/proofs/fix5.mjs:139` holds the role map and catalog 161; **it must go to Admin 184, plus FinanceManager 23 and Accountant 17, in F1, or the baseline suite fails.** `cloud-verify.sh:17-23` needs the catalog, role and table expectations updated. `cloud-common.sh:26-33` `MIGRATION_CONTEXTS` += Finance. |
| Misc | `.gitignore:373-380` has per-folder dump rules; add `docs/finance-baseline/*.dump`. `BackgroundLoops:Enabled` is code-only (`BuildingBlocks/BackgroundLoops.cs:29`), with an env override. Resx: `BuildingBlocks.Web/Localization/ErrorMessages{,.en}.resx`. `OrganizationCalendar.Today(TimeProvider)` and `LocalDayStartUtc` are in `BuildingBlocks/OrganizationCalendar.cs`. `docs/KITCHEN-DEPLOY.md` sections 0-5 are the template for FINANCE-DEPLOY. |

---

## 3. Owner decisions (O1–O9)

| # | Decision |
|---|---|
| O1 | The environment gate. Locally: §1. |
| O2 | Branch `finance` from `origin/master` @ `3389e01`. One commit per session, pushed after each. Never merge. A draft PR after F9. |
| O3 | Maker-checker: a creator who holds `Finance.Transactions.Approve` may approve their own transaction. The same holds for reconciliation with `Finance.Reconciliation.Approve`. Setting `Finance.RequireDifferentApprover` defaults to **false**; `true` restores the strict rule (409 `Finance.SelfApproval` / `Reconciliation.SelfApproval`). F3 and F7 prove both. |
| O4 | Sponsor settings: table `SponsorSettings` (PK `SupplierId`, a bare Guid; `GraceDays`; `OverpaymentPolicy` = Reject/Credit). Global defaults are 7 and Reject, in `fin.Settings`. Overdue uses the sponsor's grace days. Under Credit, the excess becomes an allocation row with `InstallmentId = null` (reported as `Credit`), applied FIFO on Amend and Resume, and reversal un-allocates it. Under Reject: 409 `Sponsorship.Overpaid`. |
| O5 | Vendor receipts into kitchen stores or kitchen-raised POs create a Kitchen-fund Draft under «مشتريات المطبخ». Main warehouses create a General-fund Draft under the new system category «مشتريات المخزن». Donor receipts create nothing. Events are **`VendorReceiptConfirmed` / `VendorReceiptCancelled`**, with `KitchenId?`. |
| O6 | Suspended installments are excluded from Expected, Remaining, Overdue and allocation. |
| O7 | Reconciliation approve recomputes the system balance. If it moved: 409 `Reconciliation.SnapshotChanged`, and the reconciliation must be re-submitted. |
| O8 | Cancelling a reconciliation deletes its `ReconciliationItems` (a BR-007 exception, like a Draft line). |
| O9 | `fin.Settings` is edited through the borrowed `Settings.View/Update` (Admin). **15 tables.** |

## 4. Review corrections (R1–R12, S1–S4, N1–N7)

- **R1/S1/S3 (no partial post):**
  - `MoneyLedgerEngine.LockAccountsAsync(ids)` takes one `SELECT "Id" … WHERE "Id" = ANY(@ids) ORDER BY "Id" FOR UPDATE`.
  - `PostAsync` groups deltas per account and calls the lock again (re-entrant). It runs the conditional `UPDATE … SET "Balance"="Balance"+d WHERE "Id"=id AND "Balance"+d>=0 AND "IsActive"` for **negative deltas first, then positive**, each in Id order.
  - On 0 rows it re-reads the account (R5) and returns `AccountInactive` or `InsufficientBalance`. Otherwise it stages the ledger rows.
  - There is no own transaction: S3 is confirmed above.
  - The opening balance (save the account, then the Opening row) runs in the one decorator transaction.
  - `Balance` gets `SetAfterSaveBehavior(Ignore)`, with the CHECK as a backstop.
- **R2:** approve, reject, cancel, reverse and reconciliation approve each take a tracked `FromSql … FOR UPDATE` on the document as their **first** read, then re-check status (409 `Finance.InvalidTransition`).
- **R3:** creating a reversal is exempt from the pending-outflow reservation; its approval still goes through the conditional update. Other submits count PendingApproval reversal outflows. Income/expense reversal is in F3; F4 extends it to transfers and adjustments.
- **R4/S1 `TransactionApproval.ApproveAsync` order:**
  1. document `FOR UPDATE`, skipped for a new document the caller already owns (N3: a reconciliation adjustment);
  2. fund scope, both sides, 404;
  3. status 409;
  4. self-approval 409 (O3);
  5. sponsorship installments `FOR UPDATE` for a payment or its reversal (S2);
  6. `LockAccountsAsync`;
  7. active account and fund, 409;
  8. `PeriodLock` 409;
  9. `PostAsync`;
  10. status, history and side effects.
- **R6 (CLAUDE.md rule):** never modify a tracked `FinancialAccount` after the engine ran in the same handler.
- **S2 (CLAUDE.md rule):** the global lock order is **document row → sponsorship installments → accounts**.
- **R7:** credit is applied on Resume and Amend. Changing the policy from Credit to Reject keeps existing credit. **Default applied with no question asked:** leftover credit stays as «رصيد دائن», there is no refund in v1, and Complete is refused while credit > 0 unless the remaining installments are waived explicitly. `scripts/kproof/sql/fin_sponsorship_check.sql` checks per installment `PaidAmount = Σ non-reversed allocations`, and per approved payment `Σ non-reversed allocations incl. credit = Amount`. It must return 0 rows and runs from F5 on.
- **R8:** no backfill of receipts confirmed before F6.
- **R9:** the F6 handlers check whether `SourceReceiptId` exists before inserting. A foreign season, a missing category or an inactive fund still records the draft, with `NeedsReview` and the reason. They never throw for a business reason.
- **R10:** A→B and B→A both return 200, with zero 40P01 in the API log.
- **R11:** every "today" is `OrganizationCalendar.Today(timeProvider)`, recorded in CLAUDE.md.
- **R12:** before/after proofs for both promotions (FileValidation in F3, CSV in F8).
- **S4:** F3's "409 at approve" uses the R3 path.
- **N4:** a reconciliation `AsOfDate > Today` returns 400.

---

## 5. Design (reuse, don't reinvent)

**Projects.** `src/Modules/Finance/Finance.{Domain,Contracts,Application,Infrastructure}`, csprojs copied from Kitchen. `AssemblyInfo.cs` grants `InternalsVisibleTo`. The analyzer reference goes in Application and Infrastructure. Project references:
- `Finance.Application` → Suppliers, Beneficiaries, Kitchen and Hr `.Contracts`.
- `Inventory.Application` → `Finance.Contracts` (events only).
- `Suppliers.Infrastructure` → `Finance.Contracts` (permissions for the lookup gate).

**Wiring:**
- `Ams.Modular.slnx` folder.
- `Api.csproj` references Finance.Infrastructure and Finance.Application.
- `Program.cs` module list += `Assembly.Load("Finance.Infrastructure")`.
- `ModuleDependencyOrder.SchemaOrder` += `"finance"`.
- `FinanceModule : IModule`, with `SeedAsync` → `FinanceSeeder`.
- `FinanceDbContextFactory` hard-codes :5544 like the others.
- The cloud scripts and `fix5.mjs` counts (§2).

**`FinanceDbContext`** is a plain `DbContext` with `HasDefaultSchema("fin")`, `ConfigureOutbox(false)` and `ConfigureAudit(false)`. `xmin` is set per configuration, except on the ledger and the history. One migration, `InitialFin`, contains:
- the collation `IF NOT EXISTS`;
- 8 sequences (`fac/inc/exp/trf/adj/rev/spn/rec_number_seq`);
- the CHECKs and partial unique indexes from plan §1;
- `numeric(18,2)` for money;
- the insert-only trigger, the no-truncate trigger and the `REVOKE` on `MoneyLedger` and `TransactionStatusHistory`, shaped like `InitialKit.cs:1076-1097`.

`MoneyLedger.TransactionId` is nullable, for the Opening row, with a CHECK. There are **15 tables**:
- the plan's 13: Funds, FundAccess, FinancialAccounts, TransactionCategories, FinancialTransactions, TransactionStatusHistory, MoneyLedger, Sponsorships, SponsorshipInstallments, SponsorshipAllocations, Reconciliations, CashCountLines, ReconciliationItems;
- plus Settings and SponsorSettings.

**Scope.**
- `IFundContext { AccessibleFundIds, HasAllFunds }`: sync, cached per request, `HasAllFunds` = `Finance.Funds.AllFunds`.
- `ApplyFundScope` has overloads for FinancialAccount, FinancialTransaction (either side of a transfer), MoneyLedgerEntry, Sponsorship and Reconciliation.
- `FundScopeGuard.EnsureFundInScopeAsync` returns 404.
- AMS0002: add the 5 names at `:106` and the 2 gates at `:128`, and update the messages.
- Children are read only through a scoped parent.

**One place per rule:**
- `TransactionRules`: submit checks, the D-FIN-22 method-to-account match, category direction and `AppliesTo`, and the kitchen dimension.
- `TransactionApproval`: see §4.
- `PeriodLock`.
- `SponsorshipScheduleBuilder`: pure, in Domain.
- `SponsorshipTotals`, including `Credit`.
- `DocumentNumbering`: a copy for `fin.`.
- `FinanceSettingsReader`: a copy of `InventorySettingsReader`.

Every status change writes `TransactionStatusHistory`; a null employee means the system did it.

**Roles.**
- `Hr.Contracts/FinanceRoleNames.cs` and `Hr.Infrastructure/Seeding/FinanceRoleSeeder.cs`, copying `KitchenRoleSeeder.SeedRolesOnceAsync`, with marker `Seed.FinanceRolesV1`, called after `KitchenRoleSeeder` in `HrModule.SeedAsync`.
- FinanceManager = `registry.All.Where(Module=="Finance")`, 23 permissions.
- Accountant = 17 bare strings: 8 Views, AllFunds, Transactions.Create/Submit/Cancel/Reverse, Sponsorships.Manage/RecordPayment, Reconciliation.Prepare and Reports.Export.
- Admin reaches 184 through `RoleClaimSeeder`.

**Permissions (23)** are declared by `FinancePermissionSource` (`ExpectedCount` 23):
- Funds: View, Manage, AssignAccess, AllFunds (IsDangerous)
- Accounts: View, Manage
- Categories: View, Manage
- Transactions: View, Create, Submit, Approve, Cancel, Reverse
- Sponsorships: View, Manage, RecordPayment
- Reconciliation: View, Prepare, Approve
- Reports: View, Export
- Dashboard: View

Every non-View permission is `ImpliedBy` its group's View.

**Events (F6).**
- `Finance.Contracts/Events/FinanceIntegrationEvents.cs` declares `VendorReceiptConfirmed(EventId, OccurredAtUtc, ReceiptId, ReceiptNumber, ReceiptDate, SupplierId, WarehouseId, KitchenId?, PurchaseOrderId?, SeasonId?, ValuedTotal, ValuedLineCount, UnvaluedLineCount)` and `VendorReceiptCancelled(EventId, OccurredAtUtc, ReceiptId, ReceiptNumber, Reason?)`.
- They are published from `ConfirmStockReceipt` (before the save at `:136`) and from the Confirmed branch of `CancelStockReceipt` (before `:111`), vendor suppliers only.
- Handlers go in `Finance.Infrastructure/IntegrationEvents/`, shaped like `MaterialsIssuedToKitchenHandler`: they stage and never save. Never rename these events once shipped.

**AMS0002 lists (per module, ceiling 8 handler pragmas).** Finance keeps its own closed non-handler list in CLAUDE.md, for example `MoneyLedgerEngine` and the system inbox handlers, with the reason per method.

---

## 6. Sessions

**Gates after every session:**
- `dotnet build Ams.Modular.slnx -warnaserror`;
- `dotnet format Ams.Modular.slnx --verify-no-changes`, also after each `migrations add`;
- `has-pending-model-changes` for all 7 contexts (6 before F1);
- `fin_balance_check.sql` returns 0 rows from F2, and `fin_sponsorship_check.sql` returns 0 rows from F5;
- the secret gate returns 0;
- no test projects exist;
- every new fixed-text `Error.Code` is in both resx files;
- FluentValidation messages are in Arabic;
- PROGRESS is written before the commit.

**Proofs** try what each rule forbids, as `kproof.accountant`, `kproof.financemanager`, `kproof.kitchenaccountant` and `kproof.cook`. Quote the command, the response and the psql output. Write "confirmed" only for what ran.

| Session | Content | Exit |
|---|---|---|
| **Step 0 + F0** (no module code) | §1. Copy `FINANCE-MODULE-PLAN.md`, `FINANCE-MODULE-PROMPT.md` and the three exec reviews into `docs/`, and save this file as `docs/FINANCE-EXEC-PLAN.md`. Add `docs/finance-baseline/*.dump` to `.gitignore`. Fix `cloud-fresh-check.sh` to 161. Write the CLAUDE.md `## Finance module (fin schema)` header and `### F0 disagreements`. Write PROGRESS `## FINANCE F0`, re-quoting every §2 fact with file:line, the S3 case, and N5/N6/N7. | Baseline suite 86/86 quoted; dump taken; commit `F0` and push. |
| **F1** | Entities (internal), configurations, `InitialFin`, idempotent `FinanceSeeder`, the 23 permissions, `FinanceRoleSeeder`, the finance users in `users.json`, `finlib.mjs`, `fin1.mjs`. `FinanceSeeder` seeds: the funds General «صندوق الخير العام» and Kitchen «صندوق المطبخ» (system); the categories «كفالات», «مشتريات المطبخ», «مشتريات المخزن» and «فروق تسوية» ×2; the settings `RequireDifferentApprover=false`, `SponsorshipGraceDays=7`, `SponsorshipOverpaymentPolicy=Reject`, denominations and upload limits. Update `fix5.mjs:139`, `cloud-verify.sh` and `cloud-common.sh`. | Dev and fresh migrate clean; `\dt fin.*` = 15. Ledger `UPDATE`, `DELETE` and `TRUNCATE` each raise. `Balance=-1` fails the CHECK. C8: 0 cross-schema FKs. Catalog 184. Admin 184, FinanceManager 23, Accountant 17; other roles unchanged at 39/78/45/25/27/7/3, on fresh **and** on dev after a restart. A second boot changes no rows. |
| **F2** | Funds (CRUD, status, access); accounts (CRUD, status, opening balance via the engine in one transaction, a delta Opening row allowed only while no other ledger row exists); categories; lookups (accounts, categories); scope + AMS0002; `fin_balance_check.sql` (Balance ≠ Σ ledger, and ledger fund ≠ account fund); `fin2.mjs`; the kitchen-only accountant. Add R6 and S2 to CLAUDE.md. | The kitchen-only accountant gets 404 on a General account by id and sees 0 General rows. Positive control: deleting one `ApplyFundScope` fails the build with AMS0002 at that line. A system fund deactivate → 409. Opening balance → one ledger row, Balance equal. Fund change with movements → 409. Deactivate with Balance ≠ 0 → 409 `AccountNotEmpty`. |
| **F3** | Income and expense: Draft create/edit (the creator; any `Transactions.Create` holder for a system draft), submit, approve, reject (reason), cancel, all with the R2 lock. Income/expense reversal (R3). Attachment via `IFileStorage` (`Finance/Transaction`), Draft only. Promote `FileSignatures`, with the R12 Hr before/after proof (valid, wrong magic bytes, oversize). Status history, `/approvals`, `/history` (history + `shared.audit_logs`). | Expense > balance → 409 at submit, and at approve via R3 (S4), nothing posted. **R3 race:** income 700 + 300 approved; E1 500 and E2 500 submitted by the accountant; the 300 reversal approved; E1 and E2 approved concurrently by the financemanager → one 200, one 409 `InsufficientBalance`; balance check 0 rows. **R2 race:** two approvals of the same transaction → one 200, one 409 `InvalidTransition`, one set of ledger rows. Self-approval: 200 with the default, 409 with the setting on. Editing Approved → 409. Future date → 400. Category mismatch → 409. Cook → 403. Kitchen-only accountant → 404 on a General expense. |
| **F4** | Transfers (Cash↔Bank, Bank→Bank, Cash→Cash, inter-fund flag, `ToFundId`). Reversal of transfers and adjustments (mirror entries dated Today). | Transfers are excluded from income/expense (psql). Same account → 400. **R1:** A→B with A short and B.Id < A.Id → 409, B's Balance unchanged, check 0 rows. **R10:** concurrent A→B and B→A → both 200, zero 40P01. Reversal restores balances. Reversing twice → 409; reversing a reversal → 409; reversing spent income → 409. A transfer approval needs both funds in scope. |
| **F5** | Sponsorships: create, edit, activate (schedule builder), amend, resume (both apply credit), suspend, cancel, complete (R7 default). Per-sponsor `GET/PUT /sponsors/{supplierId}/settings` (`Sponsorships.Manage`). Payments → PendingApproval income. FIFO allocation at approval under installment `FOR UPDATE` (first read), with credit remainder. Reversal un-allocates. Totals, beneficiary and sponsor history. `fin_sponsorship_check.sql`. | PROGRESS table of hand-calculated schedules: monthly from 31 Jan, yearly from 29 Feb, quarterly across a year, custom 10 days, weekly. Vendor sponsor → 409. Inactive beneficiary → 409. A partial payment leaves the first installment PartiallyPaid. Overpay under Reject → 409 at record and at approve; under Credit the credit is recorded, then applied by Amend. A rejected payment leaves installments unpaid. Reversal restores PaidAmount. Cancel with a pending payment → 409. Overdue appears only after each sponsor's own grace days (two sponsors). **R7:** two payments of remaining ÷ 2 approved concurrently → both 200. **S2:** approving Y while reversing X → both 200, zero 40P01. Both checks 0 rows. |
| **F6** | Publish the two events, vendor only (via `ISupplierDirectory`), in the same save. Handlers per R9. Season-belongs-to-kitchen check on user documents. `IKitchenDirectory.SearchAsync` and `IKitchenSeasonReader.SearchAsync`. Lookups for beneficiaries, kitchens and seasons. Widen the `/api/suppliers/lookup` gate (+ `Finance.Transactions.Create`, `Finance.Sponsorships.View`). Update the `ContributionKind` doc comment. | The full chain quoted for a kitchen store (Kitchen fund) and a main warehouse (General fund): confirm → `shared.outbox_messages` row → `processed_utc` set → `shared.inbox_messages` row → Draft with `SourceReceiptId`. Resetting `processed_utc` (and also deleting the inbox row) gives no second draft. A donor receipt gives no outbox row. Unvalued → Draft at 0 «بلا سعر», submit 409 until an amount is set. Receipt cancel → draft Cancelled, with history «أُلغي إيصال الاستلام»; after approval, `NeedsReview`. The Inventory confirm response and stock rows are identical on the F5 build and the F6 build (normalized diff). `KitchenId` on a General expense → 400. |
| **F7** | Reconciliation: cash count; bank candidates, cleared items, statement balance; submit snapshot; approve (lock reconciliation → lock account → recompute, O7 → adjustment through `TransactionApproval` per N3); cancel frees items (O8); period lock; N4. | Difference 0 → no adjustment. Non-zero without a reason → 400. Approve → Balance = counted. Self-approval 200 by default, 409 with the setting on. Stale snapshot → 409. Clearing the same row twice → 409; after a cancel it can be cleared again. A transaction dated ≤ D → 409; its reversal (dated today) is allowed. A second open reconciliation → 409. **S1 race:** a transaction ≤ D and the reconciliation at D approved concurrently are never both 200, and the ledger and period stay consistent. |
| **F8** | The §5 reports (fund statement, account statement, balances, cash/bank movement, income-expense, kitchen, sponsorships, overdue aging, register) and the dashboard, set-based. `?format=csv` gated by `Reports.Export`. Promote the CSV guard, with the R12 Kitchen CSV proof (byte-identical). | Every §5 identity proved against psql. Kitchen report = Kitchen fund statement. The CSV guard works. Command counts per report from the EF log. Fund scope applies on every report. |
| **F9** | Fresh bring-up (loops ON), then the full suite (86 + fin) on dev and fresh, with counts re-proved. `docs/FINANCE-DEPLOY.md` (the KITCHEN-DEPLOY layout), `D:\Freelance\Association\docs\FINANCE-TABLES.md` and `FINANCE-ERD.md`. Consolidate the CLAUDE.md corrections; README module list. PROGRESS web-chain notes (screens and API shapes). Draft PR + ccd_pr binding. Final summary: per-session hashes, counts, every "Decisions taken". | Every runner green on both DBs (table quoted); `\dt fin.*` 15; catalog 184; role counts; both SQL checks 0 rows. |

---

## 7. Verification

- **Per session:** the gates, then `node scripts/kproof/proofs/run.mjs fin<n>` (LOCAL env as in §1) against the dev API, restarted on the new build.
- **Money:** `fin_balance_check.sql` (and `fin_sponsorship_check.sql` from F5) return 0 rows after every money proof. The F8 report identities are checked against psql.
- **Counts:** `\dt fin.*` = 15, catalog = 184, role claims (Admin 184 / FinanceManager 23 / Accountant 17 / 39/78/45/25/27/7/3), on dev and on `ams_modular_fin_fresh`.
- **F9:** all runners green on both databases, table quoted in PROGRESS and in the final summary.
