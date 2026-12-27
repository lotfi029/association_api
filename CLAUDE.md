# association_api: working rules

This file lists only the rules that are still in force. The full history (every session's corrections, B1 … KRP, about
600 KB) is in the `lotfi029/association_docs` repo, `engineering-history/api.md`.
- Read a section there only when you touch that area and need the reasoning.
- Where the history disagrees with this file, **this file wins**.
- **All documentation lives in `lotfi029/association_docs`**: `architecture/`, `database/`, `modules/<module>/`
  (README, api, database, web), `operations/` (development, proofs, the Hostinger runbook). Party accounts are in
  `modules/finance/party-accounts/`. Never add a Markdown document to this repo; write it there.

Modular monolith on .NET and PostgreSQL, API only. The front end is the sibling repo `association_web`. The UI is
Arabic only. Owner preference: a plan is approved before it is built, and API and web are released together.

Base every pull request on `master`. When the work depends on an open pull request, wait until that one is merged.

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
  - Exception: Beneficiaries' need handlers (`NeedDocumentCompleted` / `NeedDocumentReversed`) live in
    `Beneficiaries.Application`, because they use `FamilyTotalsService`; that module also scans Application.
  - The one allowed throw in an event handler: `NeedMovedRetryException` in `NeedEventBatch.LoadAsync`, when a need moved
    to another family between the read and the family keys. It is a concurrency retry (rollback, no inbox row, the outbox
    backoff), never a business refusal; every business refusal still logs and skips.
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
  - NWF (D13, Q5): a family's **need** may be deleted (`Inventory.Beneficiaries.Needs.Delete`, Admin only) when nothing
    in another module points at it (`INeedUsageProbe`, `Need.InUse`). This exception covers needs only; delete rules
    elsewhere are unchanged.
- **No approval engine anywhere (NOAPP).** Every record starts as Draft, and whoever holds the permission finishes it in
  one action. Removed approve/reject routes answer 410 `Approval.RouteGone`.
- **Removing a permission.** Add a one-time `Seed.*` marker step that deletes the name from role claims, user claims and
  overrides. The FIX-5 rule: role lists that are already frozen are never edited for existing databases.
- **Permission counts.** When the catalog changes, set the new count in `deploy/migrate/expect.env`,
  `scripts/cloud-verify.sh` and `scripts/kproof/proofs/lib.mjs`. CI fails when the three differ.
- **Default roles (RR).** `RoleCatalog.cs` is the one table of the 15 default roles. To change one, edit it there and add a
  one-time `Seed.*` step for existing databases. Each module gates its own lists and settings with
  `<Module>.Settings.Manage`; `Settings.*` is the letterhead and the password policy only.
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
- **Global lock order:** document → loan / entry → party pocket keys → accounts → funds, accounts and funds each locked by Id. A pocket
  move takes the pocket keys (sorted, both funds), then the accounts. `check-readiness-lock.mjs` enforces the order.
- **Accounts and funds are independent (#216).** A document names its fund; any active account carries it, and
  `FinancialAccount.FundId` is only whose the starting balance was. A fund's money is the sum of its `MoneyLedger` rows
  (`FundBalances`), never of accounts. Never compare a document's fund with its account's.
  - A caller with any fund sees every account with its full balance; other funds' money on it is «صناديق أخرى», their
    documents unnamed (`WholeAccount`). A count or bank check needs all funds (`Reconciliation.NeedsAllFunds`).
  - `IsMain` marks one cash box for the association.
- **The fund check.** `FundCover.DecideAsync` runs after the account locks, and locks the funds it touches last; `PostAsync`
  sums them again. Short → 409 `Finance.FundShort`, whose extensions carry the figures and what this caller may do.
  - The same request with a `FundConsent` takes the rest from the general fund (`LinkedTransfers`, one posting) or goes
    below zero (`Fund.AllowNegative`, or any reversal). The server works the amount out again; more missing than the
    consent says → it asks again.
  - The offer covers this payment only: missing = amount − max(balance, 0). A count / bank difference is never asked about.
  - No other file locks a `fin."Funds"` row for a posting.
- **«تحويل بين الصناديق»** (`TransactionType.FundTransfer`, #217): two rows on one account that cancel out (`FundOut` /
  `FundIn`). Never income or expense, never a line of a statement or a bank check. One made by a payment
  (`PartOfTransactionId`) is reversed with it, never alone. `fin_balance_check.sql` checks both rows.
- One active fund at most serves a module (`Fund.ServesModule`; `UX_Funds_ServesModule`).
- One approval path: `TransactionApproval.ApproveAsync`. A Finance document becomes ledger rows in one place:
  `TransactionPostings`.
- Never change a tracked `FinancialAccount` after the engine has run in the same handler.
- A reversal is the only way to undo approved money. It is dated today.
- Loans: `LoanLedger` is the only writer of loan state. `fin_loan_check.sql` must return 0 rows. A registration and a product
  edit take `LoanProductLock` before they read the product (the first loan locks its terms).
- Party accounts: see `## PTY` below; the spec and decisions are in `association_docs/modules/finance/party-accounts/`.
- **Needs (NWF).** A from-needs press takes the family keys, then `NeedLocks.Keys`, then the module's own locks
  (`check-readiness-lock.mjs` checks it). It re-reads every needId under those locks; a hidden or out-of-scope need is
  404 / `Need.NotFound`, never named. Finance posts through the one submit path `TransactionSubmit` (Submit and the press
  share it); `TransactionApproval.ApproveAsync` stages `NeedDocumentCompleted` / `NeedDocumentReversed`.
  `fin.TransactionNeeds` is insert-only.

## PTY (party accounts)

Whose money it is: a sponsor's pockets (fund + sponsorship, or «رصيد حر»), the association's money per fund, and a
family's statement (received, loans; outside the invariant).

- **Writers.** `PartyLedgerWriter` only (`PlanAsync` before the account lock, `Stage` after `PostAsync`, `StageMove`,
  `StageOpeningAsync`). Accounts open lazily (`PartyAccounts.EnsureAsync`, `ON CONFLICT`). `PartyLedger` is insert-only.
- **Lock order.** Document → loan / entry → party keys (`PartyLocks.AccountKey` / `PocketKey`, sorted; a move takes both
  funds' pocket keys) → accounts. `check-readiness-lock.mjs` checks the finance block, `TransactionApproval`'s order and
  that `PartyLedgerWriter` never locks or posts accounts.
- **ADR-PTY-1.** `Finance.Contracts.Parties.ISponsorshipPosting` is the second written exception to "cross-module writes are
  events", after ADR-KV2-1: SPN posts its own payment / order document at once, on its own transaction, when the caller
  holds `Finance.Transactions.Submit` and picks an account. Without an account the outbox makes a Draft. Amended by #157: an
  order's execute may carry a `FundConsent`; a short fund answers `ShortFundAnswer`, the twin of Finance's 409.
- **New money vs undo (rule 10).** In `PlanAsync`, for new money only (not a reversal, not a move's own transfer, not a
  loan collection):
  - a family resolves to its merge survivor first;
  - then a closed account → 409 `Party.AccountClosed`, an inactive sponsor / family → 409 `Party.Inactive`; the
    document stays Draft.

  A reversal is never refused for the party's state and reopens a closed account. An inactive sponsor may still move and
  close. Post at once with an inactive party falls back to a Draft (the confirm succeeds); an order execute for him is
  409. The engine never throws from an outbox handler.
- **Refusal shapes.** A family with party rows can't be deleted (`Beneficiary.InUse`, «حساب أطراف PTY_…»). A sponsor with
  movement can't become a non-sponsor type (`Supplier.HasSponsorships`). A feature can't leave a supplier type whose
  suppliers still use it (`SupplierType.RuleInUse`: the first 20 numbers in `{0}`, all in the `numbers` extension).
  `Party.PocketInsufficient` carries `extensions.available`.
- **Reads (`PartyMoneyView`).** One money decision per request: with `Finance.Transactions.View` the reads are fund-scoped
  with amounts; with only `Beneficiaries.Sponsorships.View` they are org-wide with every amount null, never 0. The
  conditional `ApplyFundScope(…, bool scoped)` overloads carry that decision and are only ever passed `view.Money`, never a
  literal. The list's association row appears only with no type or `Association`; order `nameAr` (ordinal) → type →
  party id. The facets' `totals` sum the list's own filtered set.
- **SPN reads.** `SpnPaymentItem` / `SpnOrderSummary` carry `FinanceState` (Posted / Waiting / Rejected / Cancelled /
  Reversed; null before confirm / execute) from one `IPartyBalanceReader.GetDocumentStatesAsync` call per page.
- **Kept on purpose.** The spending cap doesn't apply to moves. "Available" counts Finance pending documents only. Close
  may race a concurrent donation. The execute-check answers totals, not a per-pocket draw. Finance has no Draft delete.
- **Proofs.** `pty` (43): `fin_party_check.sql` and `fin_balance_check.sql` after every money step; zero 40P01 under
  concurrency. The sponsorship-only reader is `kproof.ptyreader@local` (no role, one grant), never a shared role user.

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
  - Every handler that changes a line's materials takes `KitchenReadinessLock` first (`check-readiness-lock.mjs`). Only the key
    of a repeated request (`KitchenRequestOnce`) is locked before it.
  - Every kitchen delete goes through `KitchenDeletePlanner` + `KitchenDeleteEngine`.

## Test data and proofs

- Send Arabic JSON from a UTF-8 file or from Node. Never type it inline in a shell argument.
- Data created for a proof uses the `KPROOF-` prefix. Never delete proof data either (BR-007).
- Proof runner: `node scripts/kproof/proofs/run.mjs <runner...>`. It needs `AMS_KPROOF_DB` and `AMS_KPROOF_CONFIRM` to
  match.
  - **While building, run only the runner for the feature.** Run the full suite once, at the end.
  - A runner is retired by listing it in `RETIRED` or `RETIRED_PROOFS` in `run.mjs` / `lib.mjs`, with a reason.
- Test stack, for proofs away from the dev database: `scripts/kproof/stack/stack.sh`; see `association_docs/operations/development.md`.
  - Every pull request runs the core money proofs on it (`release.yml`, job `proofs`). Add a new money runner to one of its groups.
- `dotnet ef` design-time factories hard-code the dev connection string. To test a migration on a scratch database,
  use `migrations script --idempotent` plus `psql`.

## Commands

- **Before you push:** `node scripts/check.mjs` (Git Bash on Windows) runs every check of the `release` job. Single ones:
- Build: `dotnet build Ams.Modular.slnx -warnaserror`
- Format: `bash scripts/format-check.sh` (dotnet format on a CRLF copy); `scripts/check-domain-throws.sh`, `scripts/check-nameen.sh`
- Unit tests: `dotnet test Ams.Modular.slnx`
- Resx: `node scripts/kproof/check-resx.mjs`
- Lock order: `node scripts/kproof/check-readiness-lock.mjs`
- Database: `docker compose up -d` (dev Postgres on 127.0.0.1:5544)
- Production deploy and migrations: `association_docs/operations/deploy-hostinger.md`, `deploy/migrate/`
