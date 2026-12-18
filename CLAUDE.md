# association_api: working rules

This file lists only the rules that are still in force. The full history (every session's corrections, B1 … KRP, about
600 KB) is in [docs/CLAUDE-HISTORY.md](docs/CLAUDE-HISTORY.md).
- Read a section there only when you touch that area and need the reasoning.
- Where the history disagrees with this file, **this file wins**.
- Ongoing feature plans live in the `lotfi029/association_docs` repo. For example, the party accounts plan is in
  `party-accounts/`; start with its `10-progress.md`.

Modular monolith on .NET 10 and PostgreSQL, API only. The front end is the sibling repo `association_web`. The UI is
Arabic only. Owner preference: a plan is approved before it is built, and API and web are released together.

## Modules and schemas

| Module | Schema | Notes |
|---|---|---|
| `Hr` | `hr` | Owns HR and Identity together (`Employee : IdentityUser<Guid>`) |
| `Inventory` | `inv` | V3 model: items, one stock engine, five documents, lending and retirement |
| `Suppliers` | `sup` | Suppliers and sponsors; supplier types are a table with rules per feature |
| `Beneficiaries` | `ben` + `spn` | Families and persons; the sponsorship engine is SPN, in schema `spn` |
| `Kitchen` | `kit` | Production lines with no kitchens or seasons (PNK), plus kitchen warehouses |
| `Finance` | `fin` | Funds, accounts, ledger, documents, loans, assets, payroll, party accounts |

Every module has four projects: `.Domain`, `.Contracts`, `.Application` and `.Infrastructure`. Only `.Contracts` types
are public.

## Architecture rules

- **No repository pattern.** Handlers use the module's `DbContext` directly. Each module has one DbContext and one
  schema, and all modules share one database.
- **Cross-module reads** go through another module's `.Contracts` interfaces only. A `.Contracts` project never
  references another module's `.Contracts`.
- **Cross-module writes** go through integration events on the outbox. There are two written exceptions:
  1. ADR-KV2-1, `Inventory.Contracts.Kitchen.IKitchenStockPosting`, which shares the kitchen's transaction.
  2. ADR-PTY-1, the sync `ISponsorshipPosting` from SPN to Finance (party accounts decision 14).

  Never add a third without a written ADR.
- **Integration events are never renamed, moved or shrunk.** The outbox stores the assembly-qualified type name. You
  may add a nullable property. To retire an event, mark it `[Obsolete]`; never delete it.
- **Payloads** carry ids and primitives only.
- **Event handlers.** An integration-event handler lives in `*.Infrastructure`, because that is the assembly the scan
  reads. It never throws for a business reason: the outbox retries forever. Record or flag the problem instead.
- **Commands and queries:**
  - Command and query records live in `.Contracts`.
  - Features are laid out as `Features/<Noun>/<Verb>.cs`, with the validator and handler in one file.
  - Handlers return `Result` / `Result<T>`.
- **No `*.Domain` throws** (DR). Factories return `Result<T>` and mutators return `Result`.
  - `scripts/check-domain-throws.sh` enforces this.
  - A caller with no request to answer uses `ValueOrThrow()` / `ThrowIfFailed()`.
  - Never pass a `Result<T>` to the untyped `DbContext.Add`. Use `DbSet<T>.Add` or `.AddTo(...)`.
  - A discarded `Result` compiles silently. Check the callers.
- **Authorization order:** route permission (403) → scope (404) → aggregate state (409).
  - Every route declares `.RequirePermission`, `.RequireAnyPermission`, `.RequireAuthorization()` or
    `.AllowAnonymous()`. Analyzer AMS0001 enforces this.
- **AMS0002 (scope analyzer).** A method that reads a watched `DbSet<T>` must call a scope gate in that same method.
  - Gates: Hr `ApplyScope` / `EnsureInScopeAsync`; Inventory `ApplyWarehouseScope` / `EnsureWarehouse*Async`; Finance
    `ApplyFundScope` / `FundScopeGuard.EnsureFundInScopeAsync`. Kitchen has no gates: KST and PNK removed kitchen
    scope.
  - A deliberate exception is a per-method `#pragma warning disable AMS0002`, with its reason in a comment. Never put
    the pragma on a whole class.
  - Handler-class pragmas: at most 8 per module.
  - After you edit `ScopeAnalyzer.cs`, run a positive control: remove a gate, see the build fail, then restore it.
- **Server time** comes from the injected `TimeProvider`. "Today" is `OrganizationCalendar.Today(timeProvider)`
  (Cairo). Never use `DateTime.Now` or the UTC date.
- **Async rules:** no `async void`, no `.Result`, no `.Wait()`. Pass the `CancellationToken` everywhere.
- **EF query translation trap.** Never `OrderBy` or `Where` after a `.Select(x => new Record(...))` or a `GroupBy` into
  a bespoke record. Filter and order on the raw rows, or materialize first. A clean build proves nothing here: call the
  endpoint.
- **Lock reads.** Lock the row (`FOR UPDATE`) before the first tracked read of it. A read before the lock returns a
  stale instance from the identity map.
- **A failure `Result` rolls back the whole command** (`DomainEventDispatchDecorator`). A write that must survive a
  failure needs its own command, or an isolated `IServiceScope`.

## Business rules

- **BR-007: never delete business data.** Deactivate, soft-delete or correct instead. Each recorded exception is named
  in the history file; the Kitchen delete engine (ADR-KV2-2) is one.
- **No approval engine anywhere (NOAPP).** Every record starts as Draft, and whoever holds the permission finishes it in
  one action. Removed approve/reject routes answer 410 `Approval.RouteGone`.
- **Removing a permission.** Add a one-time `Seed.*` marker step that deletes the name from role claims, user claims and
  overrides. The FIX-5 rule: role lists that are already frozen are never edited for existing databases.
- **Permission counts** live in four places that must agree: `scripts/kproof/proofs/lib.mjs`, `scripts/cloud-verify.sh`,
  `scripts/cloud-fresh-check.sh` and `deploy/migrate/expect.env`. The current catalog is **171**.
- **Arabic first.**
  - `Error.Code` is a resx key. Every fixed-text code goes in both `ErrorMessages.resx` (ar) and `.en.resx`; check
    with `node scripts/kproof/check-resx.mjs`.
  - A parameterized error is a `{0}` template plus `Args`.
  - Validator messages are written in Arabic.
- **Arabic labels have twins in the web.** Change both repos together: `FinanceEnumLabels.cs` and
  `KitchenCsvLabels.cs` here, `util/enum-labels.ts` and `STATUS_MAP` in the web.
- **CSV.** Every cell goes through `CsvFormat.Cell`, which handles the formula guard, `dd/MM/yyyy` dates, Cairo
  instants, «نعم» / «لا». Every export checks its `Reports.Export` permission before the query runs.
- **Money is hidden on read** for callers without the module's view-money permission, for example
  `Kitchen.Costing.View`. Never store a redacted copy.
- **Health data** (`Members.Health`): sensitive needs and lines are hidden on every read. Lists drop them, a read by id
  returns 404, and history and exports leave them out.
- **Paging.** A list with no `page` returns the whole list. A page is 0-based; the default size is 20 and the maximum
  500. Lists answer `X-Total-Count`, and their ordering ends on a unique key.

## Finance (the money rules)

- `MoneyLedgerEngine.PostAsync` is the only writer of `Balance` and of `MoneyLedger`.
- `PartyLedgerWriter` is the only writer of `PartyLedger`.
- **Invariant, per fund:** Σ MoneyLedger = Σ signed non-family PartyLedger. `fin_party_check.sql` must return 0 rows.
- **Global lock order:** document → loan / entry → party pocket keys → accounts, with accounts locked by Id. A pocket
  move takes the pocket keys (sorted, both funds), then the accounts. `check-readiness-lock.mjs` enforces the order.
- One approval path: `TransactionApproval.ApproveAsync`. A Finance document becomes ledger rows in one place:
  `TransactionPostings`.
- Never change a tracked `FinancialAccount` after the engine has run in the same handler.
- A reversal is the only way to undo approved money. It is dated today.
- Loans: `LoanLedger` is the only writer of loan state. `fin_loan_check.sql` must return 0 rows.
- Party accounts: the plan and the current progress are in `association_docs/party-accounts/`.

## Inventory and Kitchen (short)

- **Inventory V3** (INV3):
  - `StockPoster` is the only writer of `StockBalances` / `StockLedgerEntries`.
  - Valuation is moving average. There are no batches and no expiry dates.
  - An item has one stock unit; another unit is allowed only through a conversion.
  - Documents use `DocumentLoad.ForWriteAsync`: a row lock, then `If-Match` / `Doc.Stale`.
- **Insert-only tables** (ledgers, history) carry a row trigger and a truncate trigger, a `REVOKE`, and an entry in
  `deploy/migrate/99-grants.sql`. `check-ledgers.sh` checks this.
- **Kitchen:**
  - A production line stands alone with its own fund and warehouse.
  - Warehouses are picked from «مخازن المطبخ».
  - Every handler that changes a line's materials takes `KitchenReadinessLock` first (`check-readiness-lock.mjs`).
  - Every kitchen delete goes through `KitchenDeletePlanner` + `KitchenDeleteEngine`.

## Test data and proofs

- Send Arabic JSON from a UTF-8 file or from Node. Never type it inline in a shell argument.
- Data created for a proof uses the `KPROOF-` prefix. Never delete proof data either (BR-007).
- Proof runner: `node scripts/kproof/proofs/run.mjs <runner...>`. It needs `AMS_KPROOF_DB` and `AMS_KPROOF_CONFIRM` to
  match.
  - **While building, run only the runner for the feature.** Run the full suite once, at the end.
  - A runner is retired by listing it in `RETIRED` or `RETIRED_PROOFS` in `run.mjs` / `lib.mjs`, with a reason.
- `dotnet ef` design-time factories hard-code the dev connection string. To test a migration on a scratch database,
  use `migrations script --idempotent` plus `psql`.

## Commands

- Build: `dotnet build Ams.Modular.slnx -warnaserror`
- Format: `bash scripts/format-check.sh` (it runs dotnet format on a CRLF copy, then the domain-throws and nameEn gates)
- Resx: `node scripts/kproof/check-resx.mjs`
- Database: `docker compose up -d` (dev Postgres on 127.0.0.1:5544)
- Production deploy and migrations: `docs/DEPLOY-HOSTINGER.md`, `deploy/migrate/`
