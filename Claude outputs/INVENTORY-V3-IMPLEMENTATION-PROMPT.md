# Claude Code prompt: Inventory V3 implementation

Paste this into Claude Code from the repo root `D:\Freelance\Association\repos\accosiation_api`.

Before starting, copy these files into `docs/`:
- `INVENTORY-V3-IMPLEMENTATION-PLAN.md`
- `INVENTORY-V3-ERD.md`
- `INVENTORY-V3-WORKFLOWS.md`
- `INVENTORY-V3-PLAN.md`
- `INVENTORY-V3-PROTOTYPE.html`

---

You are implementing **Inventory V3** in `Ams.Modular`, exactly as `docs/INVENTORY-V3-IMPLEMENTATION-PLAN.md` describes.

Read these in full before writing anything:
- that plan;
- `docs/INVENTORY-V3-ERD.md`;
- `docs/INVENTORY-V3-WORKFLOWS.md`;
- `CLAUDE.md`;
- the current `src/Modules/Inventory`.

If documents disagree, the precedence is plan > ERD > workflows. The architecture rules in `CLAUDE.md` always win.

## Owner instructions

1. **Ignore the kitchen work.** The owner builds the kitchen integration in a separate plan after this one. Build no kitchen behaviour, and keep the solution compiling using plan §2:
   - Kitchen-facing contract signatures stay as they are.
   - Implementations read the new tables or return empty. They never throw.
   - Mark every such site `// INV3-KITCHEN-DEFERRED`.
   - Unregister the three kitchen inbox handlers.
   - Remove the kitchen endpoints.
   - `IssueTo = Kitchen` returns `Issue.KitchenNotAvailable`.
2. **Remove all old Inventory data** using plan §3:
   - every `inv` table;
   - Inventory outbox and inbox rows;
   - `audit_logs` rows with `Module = 'Inventory'`;
   - attachment files;
   - Supplier and Beneficiary link rows, each cleared by its own module's migration.

   Take a `pg_dump -Fc` first, and write the restore command into PROGRESS.md.
3. **Lending items are separate items in the same `Items` table**, marked `IsLendable = true` (plan §2b, D15–D19):
   - they are stocked as individual `LendableUnits`;
   - **every lending feature that exists today is kept** (the §2b table): units, lendings, returns, retirement, found, opening loans, PDFs, dashboard, reports, and `ILendingDirectory` for Families;
   - they get a new **lending item page** (`/items/{id}/lending/overview` + units / lendings / events) showing all of the item's history;
   - after every lending proof, the balance must equal the count of in-warehouse units (D18).

## Ground rules

- Work on branch `inv-v3`. Make one commit per phase with the message given in the plan. Don't push or merge.
- Use **forward migrations only.** Never delete or squash old migrations (D7). Run `dotnet format` after every `migrations add`.
- Module boundaries:
  - other schemas are bare `Guid`s, with no FK;
  - existence is checked through `*.Contracts`;
  - a module's migration touches only its own schema.
- Follow the existing patterns:
  - `SharedKernel.Entity`;
  - one `IEntityTypeConfiguration` per entity;
  - `xmin` on mutable tables;
  - `RequirePermission` on every endpoint;
  - `ApplyWarehouseScope` and the write-scope rule, where out-of-scope returns **404**.
- Every error code gets a resx entry in Arabic and English.
- Permission strings are **never renamed**. Obsolete ones get `[Obsolete]`, are hidden and are removed from seeds.
- The pure classes in plan §5 have unit tests, with no DbContext and no clock.
- **Every proof is executed**, using psql, `docs/inv3/*.http` or test output. Quote the command and its output in `PROGRESS.md`. Don't write a proof you didn't run.
- Each phase ends green:
  - `dotnet build`;
  - the tests;
  - `dotnet format --verify-no-changes`;
  - the analyzers AMS0001 and AMS0002.

## Phase gates

1. **P0 (research only).** Produce in PROGRESS.md:
   - all consumers with file:line;
   - the cross-schema id columns and their row counts;
   - the exact permission mapping (plan §6);
   - the test-project setup;
   - the Kitchen touchpoints.

   Then **stop and report** to me:
   - anything that hits a plan §2 or §3 stop condition;
   - any contract shape you believe must change;
   - any conflict between the plan and the code.

   **Wait for my "go".**
2. **P1 to P7:** run in order. P4 is the lending phase. Its 12-step wheelchair proof must reconcile after every step. After each phase, reply with:
   - the commit hash;
   - a 5-line summary;
   - the proof list for that phase;
   - anything deferred.

   Continue to the next phase unless a stop condition is hit.
3. If P3 is too large for one session, split it into P3a and P3b as the plan allows. Each half must be green.

## Stop and ask me when

- any module **writes** to `inv`, or calls an Inventory **command**;
- clearing data in Suppliers or Beneficiaries would delete anything other than a pure link table;
- a contract consumed by another module must change shape, `ILendingDirectory` included;
- a lending feature in the §2b table can't be kept as it is;
- a worked number from the P3 acceptance scenario doesn't match the plan **to 2 decimals**. Don't "fix" the expected value.

## Done means

- The P3 acceptance scenario passes on a fresh `ams_modular_fresh` database, with all contexts applied in `SchemaOrder`.
- `\dt inv.*` shows exactly the 29 ERD tables.
- `migrations add Probe` is empty for every context.
- A grep for `Batch|Expiry|ContributionKind|StockEntry|StockCount|Fefo|BatchAllocator` in `src/` is empty, apart from obsolete permission constants and old migrations.
- The P4 lending proof passes, and `/api/inventory/lending/reconcile` returns empty on the fresh database.
- `CLAUDE.md` and `PROGRESS.md` are updated, including the "Kitchen follow-up" list.
