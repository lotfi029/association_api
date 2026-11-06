# Lending & Retirement «الإعارة والتكهين» — run state

Plan: `docs/LENDING-RETIREMENT-PLAN.md` · ERD: `docs/LENDING-RETIREMENT-ERD.md` · protocol: plan §15.

## STATUS

**All phases done (L0 → Z), then LR-FIX-1 (the two implementation reviews).** API: L0-L7, B1, L7b, LR-FIX-1a..1d. Web: W1,
W2, W4, W3 (+W3b), Z, LR-FIX-1c..1d. Run report: `docs/LENDING-RETIREMENT-RUN-REPORT.md`. Both draft PRs updated; nothing merged.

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

- **L6 + B1 + L7** (`LR-L6..L7`). `node tools/proofs/lending/run.mjs` (full chain) → **`LR: 33/33 passed`**. Quoted:
  - 6.1 a lending against a household-level OneTime need line → the line Fulfilled (4) (D-L3), one family event:
    `«استلم KPROOF-LR كرسي متحرك … AST_000064 (LND_000049) — حتى 06/12/2026»`.
  - 6.2 `processed_utc` reset on the `LendingHandedOver` outbox row → re-delivered → family events for it still 1 (inbox).
  - 6.3 move the member using a wheelchair → `409 Family.HasOpenLendings «لهذا الفرد عهدة معارة نشطة؛ استلمها قبل نقله.»` (R1).
  - 6.4 merge with a Draft lending → `409 Family.MergePendingDocuments «… (إعارات مسودة: 1) …»`; Draft cancelled → merge 204,
    the open lending's `FamilyId` = survivor, `MergedFromFamilyId` = the merged household, one `LendingMovedByMerge` row on each (R6).
  - 6.5 member Deceased while using a unit → `200 { warnings: [«لدى … عهدة معارة نشطة: 1 جهاز - تُستلم من الأسرة.»] }` + one
    `MemberDiedWithLending` row - never blocked (R1).
  - 6.6 suspend a household with open units → 204; the warning is the `/lendings/summary` read the dialog makes.
  - B1.1 `/lendings/summary` open/ever-lent = SQL; `?memberId=` and the person route return only that person's rows.
  - B1.2 a user holding only `Inventory.Beneficiaries.View`: rows readable, `canManage=false`, no unit value field;
    `/api/inventory/lendable-units` → 403; `export.csv` → 403 (R11: Export); the statement PDF → `200/%PDF`.
  - B1.3 `/api/families/facets` `lending.has` / `lending.open-ended` = SQL; `?lending=has` lists famA with `openLendingUnits>0`;
    `?lending=bogus` → 400.
  - L7.1 dashboard `onLoan`/`available` = SQL; donor «أجهزة معارة» units = SQL; product lending history rows = SQL.
  - Bug found and fixed while proving: `CK_FamilyEvents_Kind` allowed 1..7 → migration `BenLendingTimeline` (1..13); the household
    directory's positional-record projection could not be filtered/ordered by EF (CLAUDE.md H17/N9 trap) → object-initializer row.

## DEVIATIONS

- B-1 (branch name), D-L7 (10th table).
- LR-DEV-3 (R3): suspended household is warning-only, not a refusal (matches distributions).
- LR-DEV-C: L2-L5 committed together (`LR-L2..L5`).
- LR-DEV-L1: the L1 commit missed the AMS0002 watched-set edit (its anchor was misspelt and the edit no-op'd silently); it
  landed in LR-L2..L5, proved by the positive control. Rule recorded in CLAUDE.md.
- LR-DEV-D12: returns are blocked for lendable products in BOTH directions (a lendable product can never have been
  distributed, so FromBeneficiary can't occur); kitchen issues blocked too (D-L13).
- LR-DEV-B1a: the person route is `/api/families/{familyId}/beneficiaries/{memberId}/lendings` (FC F3: people live under
  their family; `/api/beneficiaries/*` is a family-only alias for one release).
- LR-DEV-B1b: need-line links are a separate read (`/api/families/{id}/lendings/need-links`) rather than a new field on
  `NeedLineDto`; the «عهدة» badge reads `/lendings/member-counts`. The family status command is unchanged; its dialog reads
  `/lendings/summary` for the warning. The member status command now answers `200 { warnings }` when the person holds units
  (204 otherwise) - R1.
- LR-DEV-L7: L7 delivers RP1 (dashboard + lists), RP2 (`/lendings` with filters), RP3 (unit history), RP5 (`/retirement-requests`
  with value, reason, disposal), RP7 (product lending history), RP8 (household history via B1) and the donor section. RP4
  (utilisation) and RP6 as a separate report, and CSV exports of the inventory lists, are the R9 cut line - BLOCKER «not reached».
- LR-DEV-R: the owner's review file was not in the container; `docs/LENDING-RETIREMENT-EXEC-PLAN-REVIEW.md` is a
  transcription of the twelve changes from the session message.

- LR-DEV-ENV: the environment's `AMS_TEST_PASSWORD` fails the password policy (no digit), so `admin@local`'s forced change
  is refused. In this throwaway cloud database the proofs derive a compliant password from it in memory
  (`$AMS_TEST_PASSWORD` + a fixed suffix) - never written, printed or committed. Fix the environment value (add a digit).

## W1 / W2 / W4 / W3 / L7b / Z — proofs (quoted)

- **W1/W2** `e2e/cloud/lrw.mjs` 21/21: units list by number; wizard → «حفظ وتسليم» (psql: unit 2 OnLoan, lending 2 Active,
  stock −1); return (lending 4, unit 1, stock back); retirement requested by Admin («طلبته أنت — يعتمده شخص آخر», no approve
  button) and approved by InventoryManager (unit 5, stock −1); product «جعله قابلًا للإعارة» (IsLendable t); 0 horizontal
  scroll at 390/768/1100/1440 on the four tabs; no 403 / 5xx / GUID / Latin.
- **W4** `e2e/cloud/lrw4.mjs` 17/17: chip «لديه 1 جهاز معار»; «لديه الآن» card; «طباعة كشف العهد» PDF; «عهدة 1» on the son;
  death dialog warning, `200 {"warnings":["لدى … عهدة معارة نشطة: 1 جهاز - تُستلم من الأسرة."]}` shown; need line shows its
  `LND_`; «إعارة» on the line opens the wizard preset; history filter «الإعارة» = only lending kinds; facet «لديه عهدة» keeps
  A, drops C; status dialog warns before «موقوف»; empty state for C; 0 horizontal scroll (a grid `minmax(0,1fr)` fix at 390).
- **W3/W3b** `e2e/cloud/lrw3.mjs` 12/12: donor tab units 3 · on loan 1 · retired 1 = psql; «سجل الإعارات» + CSV; RP7 rows =
  psql; «التكهين»; RP4 / RP6 render named; stock movement reads «إعارة» / «تكهين».
- **L7b** `tools/proofs/lending/l7.mjs` 2/2: RP4 bed `{"units":4,"available":2,"onLoan":1,"retired":1,"onLoanPercent":25,
  "timesLent":2,"loansInRange":2,"averageLoanDays":0}` = psql; RP6 per donor = psql, the donor filter narrows.
- **Z** API runner `tools/proofs/lending/run.mjs` **35/35** (l2 9, l3 7, l4l5 7, l6b1 10, l7 2); D7 invariant 0 rows and
  history replay 0 rows over the whole database (131 units, 292 events); `check-resx` 0 missing in all six modules
  (Inventory 204 codes, Beneficiaries 118); `check-ledgers` OK (10 insert-only + 1 UPDATE-only); `format-check` exit 0;
  `dotnet build -warnaserror` clean. Web: `ng lint` clean, `ng test` 566/566, `ng build` clean, date / hex / NameEn / secret
  gates 0. Acceptance walk `e2e/cloud/lrz.mjs` **32/32** (Storekeeper, InventoryManager, Admin, `kproof.benviewer`).
  p95 on 2,107 families (40 calls each after warm-up): facets + 3 filters 20 ms, facets 30 ms, list overdue + 2 filters
  15 ms, household summary 10 ms, household items 13 ms, lending dashboard 21 ms (budget 300 ms).
- Regression: `scripts/kproof/proofs/run.mjs rv3 ds fam fc2` - all pass except `ds C1` when it runs after `rv3` in the
  same process (B available 71.5 vs 28: rv3's stock from supplier B in the shared fixture warehouse); `ds` alone 12/12
  (LR-DEV-Z1, pre-existing ordering coupling, not LR).

## Z deviations

- LR-DEV-Z1: see the regression note above (shared kproof fixture between `rv3` and `ds`).
- LR-DEV-Z2: `kproof.benviewer` is an employee login with **no role** and one override, `Inventory.Beneficiaries.View`
  (`tools/proofs/lending/benviewer.mjs`, idempotent). It is not in `scripts/kproof/users.json` (that file is roles only).
- ~~LR-DEV-Z3: acceptance item 3 moves one KPROOF lending's `LentOn` / `ExpectedReturnDate` back by SQL (simulated time)~~
  **Retired by LR-FIX-1:** registered units take `acquiredOn`, and «قرض قائم» creates a past loan through the API; the
  acceptance walk now makes its overdue lending that way - no SQL date move.
- LR-DEV-Z4: the 2,000-family p95 seed is `scripts/fc/seed-many-families.mjs` (KPROOF-RD2, through the API).
- LR-DEV-W1: the wizard saves a Draft then hands over in the same «حفظ»; if the handover is refused the draft stays and opens
  on its page (plan §11 allows «حفظ مسودة» for printing the pledge first - both paths offered).
- LR-DEV-W2: lending reports in the Inventory reports hub carry their own read permission (`ReportDef.permission` =
  `Inventory.Lending.View`); their CSV is the hub's client export (`Inventory.Reports.Export`), paging the API's 200 cap.

## LR-FIX-1 — the two implementation reviews

Two read-only reviews ran after Z: one blind (code only), one with the plan, ERD, R1–R12 and this file. Their findings were
spot-checked against the code and merged into one plan (`/root/.claude/plans/bubbly-squishing-riddle.md`, approved). Owner
decisions for it: **opening loans** — a manager-only «قرض قائم» path creates units directly on loan, dated in the past, no
stock movement; **lost devices** — a lost line can only be approved; a device found later comes back through «عُثر عليه».

| # | Finding | Fix | Proof |
|---|---|---|---|
| 1 | D7 hole: drafts with a product, then the flag turned on; receipt confirm `(int)` truncation; receipt cancel under counted units | toggle locks the product row and refuses with open documents (409 `Product.LendableOpenDocuments`); every confirm re-checks the flag (FOR SHARE); receipt confirm re-runs `LendableReceiptLines.Check`; receipt cancel keeps stock ≥ counted units | fix1 F1 F2 F3 |
| 2 | Cancelling / rejecting a lost line added a phantom +1 stock | a lost line is final (409 `Retirement.LostLineFinal`); a return's request is never cancelled (409 `Retirement.FromReturn`); `POST /lendable-units/{id}/found` (Retirement.Approve): Available / UnderMaintenance, stock +1, event `Found`, household row kind 14 | fix1 F4 |
| 3 | Two quantity lines of one batch each passed the stock check | lines summed per (product, batch) | fix1 F5 |
| 4 | Registered units had `AcquiredOn = today` → no historical lending possible; a past date was accepted for a non-historical one | `acquiredOn` on register; past `lentOn` only for a historical lending | fix1 F6 |
| 5 | No way to record devices already with households | «قرض قائم» `POST /lendings/opening` (Lending.Manage + Retirement.Approve), `Lendings.IsOpening` | fix1 F7 |
| 6 | Head change with a deceased / departed head: no warning | one helper `LendingWarnings.ForMemberAsync` (status change + head change); head change → 200 `{warnings}` | fix1 F8 |
| 7 | A medical need category could reach the purpose (wizard prefill) and every reader | the wizard never prefills; `LendingPurpose` hides it without Members.Health (list, detail, pledge PDF, household items / CSV / statement) | fix1 F9 |
| 8 | A Beneficiaries-only reader could list pledges but not open them | `GET /api/families/{id}/lendings/attachments/{attachmentId}` (Beneficiaries.View) | fix1 F10 |
| 9 | Dashboard called the receiver's phone only | `FamilyRef.Phone`; rows carry `familyPhone` and `contactPhone` (household first) | fix1 F11 |
| 10 | Retired / lost units out of their keeper's scope | `ApplyWarehouseScope(LendableUnit)`: open lending's warehouse, else the latest retirement request's | full run |
| 11 | `LendingDirectory` class-wide AMS0002 pragma | per-method pragmas (11) | build |
| 12 | Overdue counts outside `LendingDue`; bare permission strings; RP5 dated by request; `Family.HasOpenLendings` without names; negative page = 500 | `LendingDue.WhereOverdue`; Suppliers / Finance constants; RP5 by `DecidedAtUtc`; Args = the people; page ≥ 0 → 400 | fix1 F12 |
| 13–18 | Web: household search sent `search` (ignored); register batch list unfiltered; retirement form had no quantity lines; no opening-loan screen; household «السجل» closed only, no filters; period dialog offered invalid types | `searchText` + debounce + stale guards; stock `productId` filter + «تاريخ الاستلام»; quantity lines + disposal + photos / minutes, cancel only for the requester; «قرض قائم» M1; «السجل» all items + filters + member / condition columns, card «طباعة الإقرار», member badge link, «مفتوحة N» chip, merge note, red overdue cell; valid change types only | lrw / lrfix / lrz |

**Fail first (quoted):** `fix1` against the unfixed API (587bda1 in a worktree on :5281, same database) → `LR: 0/12 passed`
(F1 `-> 200` expected 409, F3 receipt cancel `-> 204`, F5 `-> 201`, F6 AcquiredOn `2026-11-06` expected `2026-10-17`, F7
`-> 405`, F8 `-> 204`, F9 purpose shown, F10 `404`, F12 `-> 500`). Against the fix → `LR: 12/12 passed`; the whole LR set
`LR: 47/47 passed`.

**DECISION LR-FIX-D1:** F2 proves the confirm re-check by setting `IsLendable` with SQL on a KPROOF product (and back): the
toggle now refuses while the Draft exists, so the race the product lock closes can't be produced through the API.

**DECISION LR-FIX-D2:** «عُثر عليه» is only for a Retired unit whose latest status change is the approved lost retirement
(a lost line is approved first). A unit found while its request is still Pending is approved, then found.

**DECISION LR-FIX-D3:** an opening loan uses the product's implicit batch for the donor (`BatchResolver`), whatever the
product's batch tracking - no stock row ever exists for it until a return.

**Web (LR-FIX-1c/1d, quoted):** `lrfix` 18/18 (new), `lrw` 23/23 (+ 2.0 search by text), `lrw3` 12/12, `lrw4` 18/18, `lrz`
32/32 (item 3 through an opening loan, item 7 through the form's quantity line, A2.0 «the purpose is NOT prefilled», A8 four
donated units). `ng lint` clean, `ng test` 566 passed, `ng build` clean, date / hex / NameEn / secret gates 0.

**API gates (LR-FIX-1, fresh database):** `dotnet build -warnaserror` clean; `format-check` exit 0; `check-resx` 6 modules 0
missing; `check-ledgers` OK; AMS0002 positive control (`LostUnits` pragma removed → 3 × AMS0002, restored → clean). Regression
`run.mjs rv3 ds fam fc2`: rv3 9/9, fam 36/36, fc2 8/8, ds 10/11 - the known LR-DEV-Z1 (`ds C1` after `rv3` in one process);
`ds` alone 11/11.

**DECISION LR-FIX-D4 (found by lrz):** a select whose empty choice means something («المستفيد كله», «بلا بند», «كل الأفراد»,
«بلا تحديد») is `[optional]="true"`. Without it the empty option is disabled, and once the options load the browser falls back
to the first one - the household «السجل» filtered itself to the head, and the wizard could have targeted a person silently.

**DEVIATION LR-DEV-F1:** the fail-first run left the unfixed API's D7 break (F3 cancel) in `ams_modular`; the final gates
ran on a fresh database `ams_modular_lrfix` (migrations, seed users, KPROOF data, `benviewer.mjs`, then every proof).

## LR-FIX-2 — the second review

A second pair of reviews (code-only and business-aware) ran on LR-FIX-1. Every finding was checked against the code first;
the plan is `/root/.claude/plans/bubbly-squishing-riddle.md` (rewritten for LR-FIX-2). Commits: API `1ee3ac8` (2a), web
`cb90185` (2b), proofs and docs (2c).

| # | Finding | Fix | Proof |
|---|---|---|---|
| 1 | D7: cancelling a confirmed distribution or ToSupplier return, or receiving a kitchen return, puts stock back for a product that turned lendable since - stock with no units | the three paths call `LendableStockGap.AnyLendableAsync` (product rows FOR SHARE) → 400 `Product.IsLendable`; a Pending kitchen return receipt is an open document for the toggle | fix2 G1 G2 |
| 2 | Receipt cancel compared line by line with no lock | product rows FOR SHARE, each stock row FOR UPDATE, one check per (product, warehouse, batch) over the summed lines | fix2 G3 (regression) |
| 3 | «عُثر عليه» read the unit unscoped; a product turned non-lendable could get a unit back into stock | the unit through `ApplyWarehouseScope(db, ctx)` (404); product FOR SHARE and lendable, else 409 `LendableUnit.ProductNotLendable` | fix2 G4 G5 |
| 4 | The signed pledge of a lending on a medical need line carries its purpose, readable without Health | left out of the household list and lending detail, 404 on the household and inventory file routes, without Members.Health | fix2 G6 |
| 5 | A purpose typed as the redaction text would read as hidden to everyone | validators refuse it (create, update, opening loan) | fix2 G7 |
| 6 | `LendableStockGap` had one block pragma over three methods | per-method pragmas | AMS0002 positive control |
| 7 | `Retirement.LostLineFinal` (ar) did not say it can't be rejected or cancelled | «… لا يُرفض ولا يُلغى، يُعتمد فقط …» | resx |
| 8–12 | Web: «الكل» filters could not be picked again (disabled empty option); opening loan without donor, stale person after «تغيير», racing member list, warnings dropped; «عُثر عليه» shown after a unit was found once; retirement lines labelled before products were known and numbered across products; a misplaced doc comment | `[optional]`; donor picker, «تغيير» clears person, list and search, a sequence guard, warnings toasted, `role="alert"`; the API's last-event rule; resolve first, label by product + donor; comment moved | lrfix 5.1–5.4 |

**Fail first (quoted):** `fix2` against the LR-FIX-1 API (48265e5 in a worktree on :5281, `ams_modular_lrfix2`) → G1 `PUT
/distributions/…/cancel -> 204` (expected 400 Product.IsLendable), G2 `PUT /returns/…/cancel -> 204`, G4 `POST
/lendable-units/…/found -> 204` (expected 404), G5 `-> 204` (expected 409 LendableUnit.ProductNotLendable), G6 «viewer: not
in the household list» failed, G7 `POST /lendings -> 201` (expected 400). Against the fix every fix assertion passed; the
whole LR set on a fresh database (`ams_modular_lrfix3`) → `LR: 54/54 passed`.

**DECISION LR-FIX-D5:** the pledge of a lending on a sensitive need line follows the purpose rule: hidden without
Members.Health everywhere it is listed or served (household list and file, lending detail, inventory file).

**DECISION LR-FIX-D6 (G3 is a regression proof, not fail-first):** while D7 holds, a receipt's lines can only be cancelled
when stock = counted units, and the per-line and summed checks agree; the toggle refuses to leave a gap
(`Product.LendableUnitsMismatch`), so the review's scenario can't be produced through the API. The summed, locked check
closes the race with a concurrent registration; G3 proves the same-batch cancel still works and D7 holds.

**DEVIATION LR-DEV-F2:** a proof that a Pending kitchen return receipt blocks the toggle needs the whole kitchen chain
(kitchen, staff, issue, delivery, material return); not built. The rule is one query in `OpenDocumentsAsync`, beside the
others F1 already proves.

**Web (LR-FIX-2b, quoted):** `lrfix` 22/22 (5.1 «كل الحالات» picked again, 5.2 no «عُثر عليه» after found, 5.3 donor
offered, 5.4 «تغيير» clears person and search - found by 5.4 itself: the old search text stayed and nothing searched
again), `lrw` 23/23, `lrw3` 12/12, `lrw4` 18/18, `lrz` 32/32. `ng lint` clean, `ng test` 566 passed, `ng build` clean (the
budget warnings are the existing ones), date / hex / NameEn / secret gates 0.

**API gates (LR-FIX-2):** `dotnet build -warnaserror` clean; `format-check` exit 0; `check-resx` 0 missing; `check-ledgers`
OK; AMS0002 positive control (the `HasLiveUnitsAsync` pragma removed → AMS0002 at `LendingReads.cs(155)`, restored → clean).

## LR-FIX-3 — the final pre-release review

A last pair of reviews (code-only and release-readiness) ran on LR-FIX-2 before the merge. Verdicts: «ship with
follow-ups» (business) and one High (code). Every finding was checked in code; the confirmed High / Medium items that
can break the stock invariant or leak Health text were fixed before merging (rule: those never ship).

| # | Finding | Fix | Proof |
|---|---|---|---|
| 1 (High) | A Pending retirement request with a quantity line: turn the product lendable, then approve → stock below its units | `OpenDocumentsAsync` lists Pending requests with a quantity line for the product; approval re-checks `AnyLendableAsync` → 400 `Product.IsLendable` | fix3 H1 H2 |
| 2 (Medium) | Cancelling a confirmed return FROM a household decrements stock; LR-FIX-2 checked only ToSupplier (`Quantity < 0`) | every moved product is checked (`Quantity != 0`), like distribution cancel | fix3 H3 |
| 3 (Medium) | `LendingPurpose.HiddenLinesAsync` failed open: a deleted medical need line exposed the purpose and pledge | fail closed - a line the directory no longer returns is hidden | fix3 H4 |
| 4 (Low, web) | The wizard let a non-historical lending be dated in the past; its handover then failed (stranded draft) | the date field shows only for a historical lending; otherwise today | lrw / lrz |
| 5 (Low) | `scripts/cloud-fresh-check.sh` still expected catalog 204 | 208 | — |

**Fail first (quoted):** `fix3` against the LR-FIX-2 build (fc9dadf in a worktree on :5281, `ams_modular_lrfix4`) → `LR: 0/4
passed` (H1 toggle `-> 200`, H2 approve `-> 204`, H3 cancel `-> 204`, H4 purpose shown after the delete). Against the fix,
every fix assertion passed; the whole LR set on a fresh database (`ams_modular_lrfix5`) → `LR: 58/58 passed`. Web: `lrw`
23/23, `lrw3` 12/12, `lrw4` 18/18, `lrz` 32/32, `lrfix` 22/22; `ng lint` clean, `ng test` 566, `ng build` clean, gates 0.
API: build `-warnaserror` clean, `format-check` 0, `check-resx` six modules 0 missing, `check-ledgers` OK.

**Follow-ups, recorded, not blocking the release** (none breaks D7 or leaks Health text):
- **F-1 (Medium):** goods already in a kitchen's own stock when a product turns lendable can't be received back (the
  kitchen return receipt refuses `Product.IsLendable`); needs a Kitchen.Contracts read in the toggle, or registering units
  on receive.
- **F-2 (Medium):** units registered while the product's flag is off can be stranded by a later distribution (more units
  than stock; no void path). Refuse registration unless lendable, or add a void path.
- **F-3 (Low):** `need-links` returns sensitive need-line ids (no text) to a reader without Health - the accepted D-9 / M3
  inference; filter them out.
- **F-4 (Low):** a final return dated before an earlier partial return sets `ActualEndDate` too early.
- **F-5 (Low, web):** the retirement request picker loads at most 200 units per status (page through).
- **F-6 (Low):** maintenance / condition changes read the unit unscoped, so an out-of-scope on-loan unit answers 409 before
  404.
- **F-7 (Low):** `UpdateLending` without Health replaces a hidden purpose (API only; the web has no edit screen).
- **F-8 (Low):** `BenLendingTimeline.Down` / `LRFix1FoundKind.Down` fail once lending events exist (insert-only); roll back
  by the pre-deploy dump, as `deploy.sh` takes one.

## BLOCKERS

- ~~BLK-1 (R9 cut line): RP4, RP6, inventory lending CSVs~~ **closed in Z**: RP4 / RP6 are API endpoints (L7b) with web
  reports; the lending lists export CSV through the reports hub (LR-DEV-W2). No blocker remains.

## OPEN QUESTIONS

(none yet)
