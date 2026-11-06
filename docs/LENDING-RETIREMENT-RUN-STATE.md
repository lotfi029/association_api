# Lending & Retirement «الإعارة والتكهين» — run state

Plan: `docs/LENDING-RETIREMENT-PLAN.md` · ERD: `docs/LENDING-RETIREMENT-ERD.md` · protocol: plan §15.

## STATUS

L0-L5 done. Current phase: L6.

## BRANCHES

| Repo | Branch | Base |
|---|---|---|
| association_api | `claude/lending-retirement-inventory-crd699` | `master` @ `54be5d5` (PR #39 SPM merged; contains FAM, FC, SPM) |
| association_web | `claude/lending-retirement-inventory-crd699` | `master` @ `0aeec44` |

**DEVIATION B-1:** the prompt asks for `claude/lending-retirement`; the session harness mandates
`claude/lending-retirement-inventory-crd699` in both repos, so that branch is used. There is no BEN integration branch
(`docs/BEN-INTEGRATION-PLAN.md` does not exist in either repo), so the base is `master`.

## L0 — findings (file:line)

| Piece | Finding |
|---|---|
| `BeneficiaryTarget` / `BeneficiaryTargetGuard` | **absent** (grep over `src/`: no hit). BEN I1 is not on any branch. |
| `INeedDirectory` | **absent**. The nearest read is `ISponsorshipNeedDirectory.CheckAsync` (`Beneficiaries.Contracts/Beneficiaries/SponsorshipNeedContracts.cs:42`), sponsorable lines only. |
| `IBenefitSource`, `BenefitRecorded` + handler | **absent**. |
| `ams-beneficiary-picker` (web) | **absent** (grep over `association_web/src`). |
| Family link guards | `FamilyLinkGuard.CheckAsync` (`FamilyLinks.cs:44`), `BeneficiaryLinkGuard.CheckAsync` (`FamilyLinks.cs:110`), shared advisory keys 0x424C / 0x464D. |
| Probes | `IFamilyUsageProbe` (`FamilyLinks.cs:68`), `IBeneficiaryUsageProbe` (`FamilyLinks.cs:99`, with `LiveAsync`), `IFamilyRestructureBlockerProbe` (`FamilyRestructureContracts.cs:94`). |
| FamilyEvent | `Beneficiaries.Domain/FamilyEvent.cs:12` — insert-only, `Kind` (`FamilyEnums.cs:50`, 1..7), `ReasonKind`, `ReasonText`, `Payload` jsonb, `ActorId`, `AtUtc`. Restructure-only until now. |
| Inbox idempotency | `BuildingBlocks/Outbox/InboxDedupeDecorator.cs:42` — every module integration handler is deduped on the event id. |
| Integration handler example | `SponsorshipNeedSponsoredHandler` (`Beneficiaries.Application/Features/SponsorshipNeeds.cs:55`), scanned by the second `AddModuleIntegrationEvents` call (`BeneficiariesModule.cs:41`). |
| PDF library | QuestPDF in `BuildingBlocks.Documents` (`BuildingBlocks.Documents.csproj:11`), `DocumentModel` + `PdfDocumentRenderer` (FC A4/A5). |
| Attachment storage | `IFileStorage.WriteTempAsync` + `Commit` and a metadata row (`DistributionProof.cs:36-110`, `DistributionProofFile.cs`). |
| Permission seeder rule | one-time marker steps in `Hr.Infrastructure/Seeding/InventoryRoleSeeder.cs:51-61`; V1 lists are frozen; InventoryManager V1 is "every Inventory permission". |
| Sequences | `Inventory.Infrastructure/DocumentNumbering.cs:24` (`nextval('inv.<seq>')`, gaps allowed). |
| Stock transaction types | `Inventory.Domain/Enums/StockTransactionType.cs` 1..8, `smallint`, no CHECK. |
| Families list facets | `Beneficiaries.Infrastructure/Endpoints/FamilyQueryBinder.cs:16` + `Beneficiaries.Application/Features/FamilyFilters.cs:22` (one binder, one filter — RD2 M3). |
| Scope | `WarehouseScopeExtensions`, `WarehouseScopeGuard.EnsureWarehouseWritableAsync` (`WarehouseScopeGuard.cs:45`); analyzer sets `Ams.Analyzers/ScopeAnalyzer.cs:106`. |
| Settings | `inv.Settings` via `InventorySettingsSeeder.cs:13`, read by `InventorySettingsReader` (`GetIntAsync`, `GetBoolAsync`). Validation per key: `UpdateInventorySetting.cs:51`. |

## DECISIONS

- **D-L1 (fallback §7.1 target):** an Inventory-local `LendingTargetGuard` = `FamilyLinkGuard` + `BeneficiaryLinkGuard` +
  a need-line check through a new minimal `INeedLineDirectory` added to `Beneficiaries.Contracts` (Ok / NotFound /
  NotInFamily / Closed / Forbidden, Health rule as SPM). Suspended households are allowed (`FamilyRef.IsSuspended` is a
  warning only in this codebase — FC A1); inactive → refused.
- **D-L2 (fallback picker):** the web builds a minimal lending target picker (household › member › need line) inside the
  wizard step 1, from existing reads (`/api/families`, `/api/families/{id}/beneficiaries`, `/api/families/{id}/needs`).
- **D-L3 (fallback `BenefitRecorded`):** Beneficiaries handles `LendingHandedOver` itself for the need line: OneTime line
  → Fulfilled «تم», otherwise → InProgress «قيد التنفيذ»; Open / Waiting only, idempotent.
- **D-L4 (`IBenefitSource`):** absent → skipped; the «العهد المعارة» tab covers lending.
- **D-L5 (timeline):** `FamilyEvent` gains kinds `LendingHandedOver=8 … LentUnitRetired=12`, `ReasonKind=Other`,
  `ReasonText` = the Arabic timeline sentence (never purpose text / need category), payload = ids and numbers.
- **D-L6 (naming):** `inv` tables are PascalCase (N1 rule), so the ERD's snake_case names map 1:1 to PascalCase
  (`lendable_units` → `inv."LendableUnits"`, sequences keep snake_case like the existing ones).
- **D-L7 (attachments):** no generic attachment table exists in `inv`; a 10th table `inv."LendingAttachments"`
  (owner type, owner id, kind Pledge / Photo / Minutes) follows the `DistributionProofFile` shape.
- **D-L8 (analyzer):** `LendableUnit`, `Lending`, `LendingReturn`, `RetirementRequest` join AMS0002's watched set.
- **D-L9 (open-unit index):** `UX_LendingItems_OpenUnit (UnitId) WHERE "ClosedAtUtc" IS NULL AND "HandedOverAtUtc" IS NOT NULL`
  — drafts may share a unit; the handover CAS decides; the index is the backstop. A cancelled draft closes its lines with
  outcome `Cancelled`.
- **D-L10 (flag on):** stock > units → 409 `Product.LendableUnitsMismatch` with the gap, unless `registerExisting=true`
  registers the gap as units (Good) in the same transaction. Register-from-stock works with the flag off or on.
- **D-L13:** lendable products are also blocked in kitchen issues (D11/D12).
- **D-L15 (printing):** server PDFs through `BuildingBlocks.Documents` (pledge, return receipt, «كشف عهد المستفيد»).

### Owner review R1–R12 (`docs/LENDING-RETIREMENT-EXEC-PLAN-REVIEW.md`, transcription)

- **D-L1 revised (R3):** suspended household = warning-only, exactly like distributions (`FamilyLinkGuard` refuses only
  Inactive; `CreateDistribution.cs:62-66`). Responses carry `warnings[]`; the wizard shows a banner. Inactive → 409.
  DEVIATION LR-DEV-3; L3 gate text changed.
- **D-L11 revised (R5):** `LendableUnitWriter.ChangeAsync` reads the unit `FOR UPDATE`, CAS-updates on the old status in the
  same transaction, and writes one event with StatusBefore/After, ConditionBefore/After, `WarehouseIdBefore`, `WarehouseId`.
- **D-L12 revised (R2):** handover takes `lentOn` (default Cairo today, ≤ today, ≥ every unit's `AcquiredOn`).
  `Lendings.IsHistorical` (Lending.Manage + Retirement.Approve): past dates, optional pledge, past expected date allowed.
- **D-L14 revised (R4):** receipt cancel → units `Voided` (terminal, `Voided` event, `IsActive=false`), excluded everywhere.
- **D-L16 (R1):** open lendings are not in `IBeneficiaryUsageProbe.LiveAsync`. Move → blocked by Inventory's
  `IFamilyRestructureBlockerProbe` (`openLending`). Death → never blocked: warning + FamilyEvent `MemberDiedWithLending`.
- **D-L17 (R6):** merge moves open lendings to the survivor (`MergedFromFamilyId`, FamilyEvent `LendingMovedByMerge`),
  closed ones stay, household reads include merged-in families, a Draft lending blocks the merge (`draftLending`).
- **D-L18 (R7):** one Cairo today (`OrganizationCalendar.Today`) passed into every due predicate; no `CURRENT_DATE`/`now()`.
- **D-L19 (R8):** `CK_LendableUnits_Warehouse`: OnLoan ⇒ NULL; Available / UnderMaintenance ⇒ NOT NULL; others free.
- **D-L20 (R9–R11):** order L1 → L2 → L3 → L4 → L5 → L6 → B1 → W1 → W2 → W4 → L7 → W3 → Z; cut line RP4/RP6/RP8, CSVs,
  dashboard charts; family lendings CSV gated by `Inventory.Beneficiaries.Export`.

## PHASES DONE

- **L0** — findings above.
- **L1** (`LR-L1`) — migration `20261106020232_InvLendingRetirement` applied through the idempotent script (cloud-setup).
  Proofs (psql / API, quoted):
  - `select count(*) from information_schema.tables where table_schema='inv'` → `38` (28 + 10: LendableUnitEvents,
    LendableUnits, LendingAttachments, LendingItems, LendingPeriodChanges, LendingReturnItems, LendingReturns, Lendings,
    RetirementRequestItems, RetirementRequests).
  - `UX_LendingItems_OpenUnit` → `CREATE UNIQUE INDEX "UX_LendingItems_OpenUnit" ON inv."LendingItems" USING btree ("UnitId")
    WHERE (("ClosedAtUtc" IS NULL) AND ("HandedOverAtUtc" IS NOT NULL))`.
  - CHECKs: `CK_LendableUnits_Warehouse/Status/Condition/TimesLent`, `CK_Lendings_Period/Status/ActualEnd`,
    `CK_RetirementRequestItems_Kind`, `CK_RetirementRequests_Decider/Reason/Status`.
  - Sequences `ast_seq lnd_seq lrt_seq rtr_seq`; settings `Lending.DefaultPeriodDays|90`, `DueSoonDays|7`,
    `OpenFollowUpDays|180`, `PledgeRequired|true`.
  - `TRUNCATE inv."LendingPeriodChanges"` → `ERROR: LendingPeriodChanges is insert-only (LR, ERD §3)`. (UPDATE/DELETE on a
    real event row is proven in L2, once a unit exists.)
  - `GET /api/permissions/catalog` → `catalog 208 Inventory.Lending.Manage Inventory.Lending.View
    Inventory.Retirement.Approve Inventory.Retirement.Request`; role claims `Admin|208`, `InventoryManager|81`, `Storekeeper|42`.
  - `check-ledgers.sh` → `OK: 10 insert-only ledgers`; `check-resx.mjs Inventory` → `204 codes, 0 missing`;
    `format-check.sh` → exit 0; `dotnet build -warnaserror` → 0 errors.

- **L2-L5** (`LR-L2..L5`, one commit - the four phases share the endpoint file and the writer; DEVIATION LR-DEV-C).
  `node tools/proofs/lending/run.mjs l2 l3 l4l5` → **`LR: 23/23 passed`**. Quoted (status + code):
  - 2.1 receipt of 3 wheelchairs from «مؤسسة الخير» → `psql units before 0 → after 3; stock 3`, each `AST_xxxxxx`, donor
    = the receipt's supplier, Available/New, 3 Received events.
  - 2.2 `POST /distributions/{id}/items` → `400 Product.IsLendable «هذا الصنف قابل للإعارة؛ يُعار فقط ولا يُستخدم في هذا
    المستند.»` (and the same for a transfer line).
  - 2.3 register 5 when 3 unregistered → `409 LendableUnit.ExceedsUnregisteredStock`; flag on without registering →
    `409 Product.LendableUnitsMismatch` with `gap[{stock:3, units:0}]`; `registerExisting` → 3 units, D7 holds.
  - 2.5 flag off with units → `409 Product.HasLendableUnits`.
  - 2.6 maintenance note empty → 400; in twice → `409 LendableUnit.InvalidTransition`; history
    `Registered,MaintenanceIn,MaintenanceOut,ConditionChanged`, `Good→Fair`.
  - 2.7 on a real event row: `UPDATE → ERROR: LendableUnitEvents is insert-only (LR, ERD §3)`, `DELETE → (same)`.
  - 2.8 receipt cancel → its 2 beds Voided (status 6), not listed, stock 0 (R4).
  - 3.1 Open with a date / Fixed without → `400 Lending.InvalidPeriod`.
  - 3.2 handover without pledge → `400 Lending.PledgeRequired`; with it → 204, unit OnLoan + holder, stock −1, one
    `LendingOut −1` row, `LendingHandedOver` on the outbox.
  - 3.3 two concurrent handovers of one unit → `204 / 409 LendableUnit.StatusChanged`, exactly one open line.
  - 3.4 an Open loan is never in `due=overdue`; SetEndDate on a Fixed loan → `409 Lending.InvalidPeriodChange`; Extend →
    one history row (old → new); SetEndDate on the Open loan → due-soon.
  - 3.5 suspended household → 201 + `warnings «المستفيد موقوف - راجع الحالة قبل التسليم.»` (R3); inactive →
    `409 Lending.FamilyInactive`; a member of another household → `400 Lending.MemberNotInFamily`.
  - 3.6 historical by the Storekeeper → `403 Lending.HistoricalNotPermitted`; manager: future lentOn →
    `400 Lending.InvalidLentOn`, today → 204 without a pledge.
  - 4.1 lend 2, return 1 → PartiallyReturned, actual_end_date null, stock +1; the same line again →
    `409 LendingReturn.LineNotOpen`; twice in one return → `409 LendingReturn.DuplicateLine`; tomorrow →
    `400 LendingReturn.InvalidDate`; the 2nd returned to w2 → Returned, actual_end_date = today, receipt PDF `200/%PDF`.
  - 4.2 the 2nd as Lost → Returned + `RTR_xxxxxx` Pending/Lost + unit PendingRetirement with no warehouse, stock unchanged.
  - 5.1 the Storekeeper (no Approve) → 403; the manager approving their own request → `409 Retirement.SelfApproval`; the
    manager approves the lost RTR → unit Retired + `LentUnitRetired` on the outbox.
  - 5.2 reject without a note → 400; with a note → the unit back to Available, stock untouched.
  - 5.3 quantity line 8 of 10 blankets, 5 distributed meanwhile → approve `409 Retirement.InsufficientStock`; a request of 5
    approves → stock 0, one `Retirement` ledger row.
  - 5.4 approve a unit → stock −1, Retired; adding it to a lending → `409 Lending.UnitNotAvailable`.
  - 2.9 / 3.7 / 5.5 D7 invariant → 0 rows; history replay → 0 rows.
  - AMS0002 positive control: removing `ApplyWarehouseScope` from `GetLendingsHandler` →
    `error AMS0002: Method 'HandleAsync' reads DbSet<Lending>` (+ `DbSet<LendableUnit>`); restored → 0 errors.

## DEVIATIONS

- B-1 (branch name), D-L7 (10th table).
- LR-DEV-3 (R3): suspended household is warning-only, not a refusal (matches distributions).
- LR-DEV-C: L2-L5 committed together (`LR-L2..L5`).
- LR-DEV-L1: the L1 commit missed the AMS0002 watched-set edit (its anchor was misspelt and the edit no-op'd silently); it
  landed in LR-L2..L5, proved by the positive control. Rule recorded in CLAUDE.md.
- LR-DEV-D12: returns are blocked for lendable products in BOTH directions (a lendable product can never have been
  distributed, so FromBeneficiary can't occur); kitchen issues blocked too (D-L13).
- LR-DEV-R: the owner's review file was not in the container; `docs/LENDING-RETIREMENT-EXEC-PLAN-REVIEW.md` is a
  transcription of the twelve changes from the session message.

- LR-DEV-ENV: the environment's `AMS_TEST_PASSWORD` fails the password policy (no digit), so `admin@local`'s forced change
  is refused. In this throwaway cloud database the proofs derive a compliant password from it in memory
  (`$AMS_TEST_PASSWORD` + a fixed suffix) - never written, printed or committed. Fix the environment value (add a digit).

## BLOCKERS

(none yet)

## OPEN QUESTIONS

(none yet)
