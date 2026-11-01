# Rename impact — families (A0)

> **The rename (FamilyRenameV1, A1):**
> - `ben."Beneficiaries"` (the FAMILY) → `ben."Families"`, with `BeneficiaryNumber` → `FamilyNumber`, `FullNameAr` → `NameAr` and `HouseholdSize` → `DeclaredHouseholdSize`;
> - `ben."FamilyMembers"` (the PERSON) → `ben."Beneficiaries"`, with `MemberNumber` → `BeneficiaryNumber`;
> - `BeneficiaryCaseTypes` → `FamilyCaseTypes`, with `BeneficiaryId` → `FamilyId`;
> - `BeneficiaryAttachments` → `Attachments`, with `BeneficiaryId` → `FamilyId` and a new nullable `BeneficiaryId` (the person);
> - in other modules, the family id `BeneficiaryId` → `FamilyId`, and the sponsorship person `MemberId` → `BeneficiaryId`.
>
> These are RENAMES only: no drop, no re-create, no data moved, except for the social status and the family status, which A1 moves.
>
> **The C# rule:** two classes swap names. The family becomes `Family` and the person becomes `Beneficiary`, so a scripted rename must route the person through a placeholder token.
>
> Counts are from `grep` at master `964f60a`. `.cs` files outside `Migrations/`.

## Not renamed (deliberately)

| Item | Why |
|---|---|
| `Finance.Contracts/Events/FamilyEvents.cs` (`FamilyMembersMoved`, `FamilyMerged`, their `MemberIds`/`FromFamilyId`/`ToFamilyId`) | the outbox stores the assembly-qualified type name and the JSON property names (K0). Never renamed; new fields go beside the old ones. |
| `Inventory.Contracts/Events/StockAlertEvents.cs` `BeneficiaryId` | an integration event, same rule. It keeps meaning "the family". |
| Advisory-lock tags | `0x424C` stays the family link key (`FamilyLinkLock`, ex `BeneficiaryLinkLock`). `0x464D` stays the person link key (`BeneficiaryLinkLock`, ex `FamilyMemberLinkLock`). The key values don't change, so there is no cross-version lock gap during a rolling deploy. |
| `ben."FamilyEvents"` | not renamed; `deploy/migrate/99-grants.sql:40` and `check-ledgers.sh` stay valid. |
| Permission codes `Inventory.Beneficiaries.*` | codes unchanged; only the Arabic labels change («الأسر / المستفيدون»). |
| Sequences `ben.ben_number_seq` (BEN_, family) and `ben.ben_fam_number_seq` (BEN_FAM_, person) | names kept; only the C# constants move. |
| `Attachments.StoragePath` values and the on-disk segments `Beneficiaries/Beneficiary/<familyId>/` | existing files stay where they are. |
| Error codes (`Beneficiary.*`, `Family.*`, `FamilyMember.*`) | they are resx keys and web error-map keys. Kept, with new codes added for the new rules. |
| `shared.audit_logs.EntityName` history | rows written before the release say `Beneficiary` (= family), `FamilyMember` (= person), `BeneficiaryCaseType` and `BeneficiaryAttachment`. They are never rewritten (BR-007); `AuditEntityNames` maps them on read (F2). |

## Beneficiaries module (`src/Modules/Beneficiaries`, 70 files, 5,585 lines)

| Area | Files | What changes |
|---|---|---|
| Domain | `Beneficiary.cs` → `Family`; `FamilyMember.cs` → `Beneficiary`; `BeneficiaryCaseType.cs` → `FamilyCaseType`; `BeneficiaryAttachment.cs` → `Attachment`; `FamilyEnums.cs` (`MemberStatus` → `BeneficiaryStatus`, + `FamilyStatus`, `IdType`) | class and property names; the family loses `SocialStatusId` (moved to the head, F6); `IsActive` is replaced by `Status` |
| Configurations | `BeneficiaryConfiguration`, `FamilyMemberConfiguration` (+ `FamilyEventConfiguration`), `BeneficiaryCaseTypeConfiguration`, `BeneficiaryAttachmentConfiguration` | `ToTable`, index, check and FK names |
| DbContext | `BeneficiariesDbContext.cs:18-31` | DbSets `Families`, `Beneficiaries`, `FamilyCaseTypes`, `Attachments` |
| Contracts | `BeneficiaryContracts.cs`, `FamilyMemberContracts.cs`, `IBeneficiaryDirectory.cs`, `BeneficiaryLinks.cs`, `FamilyRestructureContracts.cs`, `BeneficiaryAttachmentContracts.cs` | `IFamilyDirectory` (+ `GetBeneficiariesAsync`), `FamilyRef`, `BeneficiaryRef` (ex `FamilyMemberRef`), `FamilyLinkGuard`/`Lock`, `IFamilyUsageProbe`, `BeneficiaryLinkGuard`/`Lock` (person), `IBeneficiaryUsageProbe` (person), DTO names and JSON keys |
| Features (flat) | `CreateBeneficiary`, `UpdateBeneficiary`, `DeleteBeneficiary`, `GetBeneficiaries`, `SetBeneficiaryActive`, `BeneficiaryClassification`, `FamilyMembers`, `Restructure`, `Attachments` | handler and record names; raw SQL `Restructure.cs:59` and `DeleteBeneficiary.cs:126` name `ben."Beneficiaries"` → `ben."Families"` |
| Infrastructure | `BeneficiaryDirectory.cs`, `FamilySearch.cs`, `Discovery/BeneficiarySearchSource.cs`, `BeneficiariesModule.cs:32-38`, `DocumentNumbering.cs` | implementations and registrations; search kinds |
| Endpoints | `BeneficiaryEndpoints.cs:22`, `FamilyMemberEndpoints.cs:20`, `FamilyRestructureEndpoints.cs:20`, `BeneficiaryAttachmentEndpoints.cs:31` | canonical `/api/families/*`; persons nested `/api/families/{familyId}/beneficiaries[/{id}…]`; the old `/api/beneficiaries/*` and `/members` kept as family-only aliases (F3) |
| Lookups | `BeneficiaryLookupEndpoints`, `BeneficiaryReferenceLookupEndpoints`, `FamilyLookupEndpoints` | unchanged routes (`/api/social-statuses` …, `/api/beneficiaries/lookups/*` also under `/api/families/lookups/*`) |
| Permission source | `Access/BeneficiariesPermissionSource.cs` (`ExpectedCount` 9) | Arabic labels only in A1; +`Export` in A4 (10) |
| Seeder | `Hr.Infrastructure/Seeding/InventoryRoleSeeder.cs:57-59` | unchanged in A1; A4 adds the `Export` grant step |

## Cross-module (68 files): every token, per file

Token legend:
- `BeneficiaryId` → `FamilyId`;
- `PayeeBeneficiaryId` → `PayeeFamilyId`;
- `MemberId` → `BeneficiaryId`;
- `BeneficiaryNameAr` → `FamilyNameAr`;
- `BeneficiaryNumber` → `FamilyNumber`;
- `IBeneficiaryDirectory` → `IFamilyDirectory`;
- `BeneficiaryRef` → `FamilyRef`;
- `FamilyMemberRef` → `BeneficiaryRef`;
- `BeneficiaryLinkGuard` → `FamilyLinkGuard`;
- `FamilyMemberLinkGuard` → `BeneficiaryLinkGuard`;
- `IBeneficiaryUsageProbe` → `IFamilyUsageProbe`;
- `IFamilyMemberUsageProbe` → `IBeneficiaryUsageProbe`.

| File | Tokens |
|---|---|
| `Modules/Finance/Finance.Application/Features/Loans/BorrowerFeatures.cs` | BeneficiaryId×6 BeneficiaryLinkGuard×1 IBeneficiaryDirectory×4 |
| `Modules/Finance/Finance.Application/Features/Loans/LoanCollectionRules.cs` | IBeneficiaryDirectory×1 |
| `Modules/Finance/Finance.Application/Features/Loans/LoanLifecycle.cs` | BeneficiaryId×1 IBeneficiaryDirectory×4 |
| `Modules/Finance/Finance.Application/Features/Lookups/DimensionLookups.cs` | BeneficiaryRef×2 FamilyMemberRef×1 IBeneficiaryDirectory×2 |
| `Modules/Finance/Finance.Application/Features/Payroll/PayrollFeatures.cs` | IBeneficiaryDirectory×1 |
| `Modules/Finance/Finance.Application/Features/Reports/LedgerReports.cs` | IBeneficiaryDirectory×1 PayeeBeneficiaryId×1 |
| `Modules/Finance/Finance.Application/Features/Reports/OperationalReports.cs` | BeneficiaryId×6 BeneficiaryNameAr×2 IBeneficiaryDirectory×2 |
| `Modules/Finance/Finance.Application/Features/Reports/SponsorshipReports.cs` | BeneficiaryId×13 BeneficiaryNameAr×3 IBeneficiaryDirectory×1 PayeeBeneficiaryId×8 |
| `Modules/Finance/Finance.Application/Features/Sponsorships/GetSponsorships.cs` | BeneficiaryId×16 BeneficiaryNameAr×1 BeneficiaryNumber×1 IBeneficiaryDirectory×5 MemberId×6 |
| `Modules/Finance/Finance.Application/Features/Sponsorships/SponsorshipCommands.cs` | BeneficiaryId×7 BeneficiaryLinkGuard×2 FamilyMemberLinkGuard×2 IBeneficiaryDirectory×4 MemberId×5 |
| `Modules/Finance/Finance.Application/Features/Sponsorships/SponsorshipReporting.cs` | BeneficiaryId×1 PayeeBeneficiaryId×4 |
| `Modules/Finance/Finance.Application/Features/Transactions/CreateIncomeExpense.cs` | IBeneficiaryDirectory×2 PayeeBeneficiaryId×2 |
| `Modules/Finance/Finance.Application/Features/Transactions/GetTransactions.cs` | IBeneficiaryDirectory×1 PayeeBeneficiaryId×2 |
| `Modules/Finance/Finance.Application/Features/Transactions/TransactionRules.cs` | BeneficiaryId×2 BeneficiaryLinkGuard×1 IBeneficiaryDirectory×1 |
| `Modules/Finance/Finance.Application/Features/Transactions/TransactionWorkflow.cs` | IBeneficiaryDirectory×1 PayeeBeneficiaryId×1 |
| `Modules/Finance/Finance.Application/Features/Transactions/UpdateTransaction.cs` | IBeneficiaryDirectory×1 PayeeBeneficiaryId×3 |
| `Modules/Finance/Finance.Contracts/Loans/LoanContracts.cs` | BeneficiaryId×1 |
| `Modules/Finance/Finance.Contracts/Loans/LoanSetupContracts.cs` | BeneficiaryId×3 |
| `Modules/Finance/Finance.Contracts/Reports/ReportContracts.cs` | BeneficiaryId×1 BeneficiaryNameAr×1 |
| `Modules/Finance/Finance.Contracts/Reports/SponsorshipReportContracts.cs` | BeneficiaryId×3 BeneficiaryNameAr×2 |
| `Modules/Finance/Finance.Contracts/Sponsorships/SponsorshipContracts.cs` | BeneficiaryId×10 BeneficiaryNameAr×3 BeneficiaryNumber×4 MemberId×4 |
| `Modules/Finance/Finance.Contracts/Transactions/TransactionContracts.cs` | BeneficiaryNameAr×1 PayeeBeneficiaryId×3 |
| `Modules/Finance/Finance.Domain/Loans/LoanSetup.cs` | BeneficiaryId×3 |
| `Modules/Finance/Finance.Domain/Sponsorships/Sponsorship.cs` | BeneficiaryId×4 MemberId×3 |
| `Modules/Finance/Finance.Domain/Sponsorships/SponsorshipEvent.cs` | BeneficiaryId×8 MemberId×2 |
| `Modules/Finance/Finance.Domain/Transactions/FinancialTransaction.cs` | BeneficiaryId×4 PayeeBeneficiaryId×3 |
| `Modules/Finance/Finance.Infrastructure/Configurations/LoanConfigurations.cs` | BeneficiaryId×2 |
| `Modules/Finance/Finance.Infrastructure/Configurations/SponsorshipConfigurations.cs` | BeneficiaryId×2 MemberId×2 |
| `Modules/Finance/Finance.Infrastructure/Endpoints/FinanceReportEndpoints.cs` | BeneficiaryNameAr×3 |
| `Modules/Finance/Finance.Infrastructure/Endpoints/LoanSetupEndpoints.cs` | BeneficiaryId×3 |
| `Modules/Finance/Finance.Infrastructure/Endpoints/SponsorshipEndpoints.cs` | BeneficiaryId×2 MemberId×2 |
| `Modules/Finance/Finance.Infrastructure/Endpoints/TransactionEndpoints.cs` | PayeeBeneficiaryId×2 |
| `Modules/Finance/Finance.Infrastructure/FinanceModule.cs` | IBeneficiaryUsageProbe×1 IFamilyMemberUsageProbe×1 |
| `Modules/Finance/Finance.Infrastructure/IntegrationEvents/FamilyHandlers.cs` | BeneficiaryId×3 IBeneficiaryDirectory×4 MemberId×4 |
| `Modules/Hr/Hr.Contracts/IEmployeeDirectory.cs` | IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Application/Features/Distribution/ConfirmDistribution.cs` | BeneficiaryId×1 BeneficiaryRef×2 IBeneficiaryDirectory×2 |
| `Modules/Inventory/Inventory.Application/Features/Distribution/CreateDistribution.cs` | BeneficiaryId×3 BeneficiaryLinkGuard×1 IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Application/Features/Distribution/GetDistributions.cs` | BeneficiaryId×7 |
| `Modules/Inventory/Inventory.Application/Features/Distribution/UpdateDistributionHeader.cs` | BeneficiaryId×5 BeneficiaryLinkGuard×1 IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Application/Features/Documents/GetInventoryDocuments.cs` | BeneficiaryId×2 IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Application/Features/Reports/BeneficiaryReports.cs` | BeneficiaryId×6 |
| `Modules/Inventory/Inventory.Application/Features/Reports/GetInventoryDashboard.cs` | BeneficiaryId×1 |
| `Modules/Inventory/Inventory.Application/Features/Returns/CreateReturn.cs` | BeneficiaryId×7 BeneficiaryLinkGuard×1 IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Application/Features/Returns/GetReturns.cs` | BeneficiaryId×2 |
| `Modules/Inventory/Inventory.Contracts/Distribution/DistributionContracts.cs` | BeneficiaryId×6 |
| `Modules/Inventory/Inventory.Contracts/Events/StockAlertEvents.cs` | BeneficiaryId×1 |
| `Modules/Inventory/Inventory.Contracts/IWarehouseDirectory.cs` | IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Contracts/Reports/ReportContracts.cs` | BeneficiaryId×3 |
| `Modules/Inventory/Inventory.Contracts/Returns/ReturnContracts.cs` | BeneficiaryId×3 |
| `Modules/Inventory/Inventory.Domain/Distribution/Distribution.cs` | BeneficiaryId×3 |
| `Modules/Inventory/Inventory.Domain/Returns/StockReturn.cs` | BeneficiaryId×3 |
| `Modules/Inventory/Inventory.Infrastructure/Configurations/DistributionConfiguration.cs` | BeneficiaryId×3 IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Infrastructure/Configurations/StockReturnConfiguration.cs` | BeneficiaryId×7 IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Infrastructure/Endpoints/DistributionEndpoints.cs` | BeneficiaryId×2 |
| `Modules/Inventory/Inventory.Infrastructure/InventoryDbContext.cs` | IBeneficiaryDirectory×1 |
| `Modules/Inventory/Inventory.Infrastructure/InventoryModule.cs` | IBeneficiaryUsageProbe×1 |
| `Modules/Kitchen/Kitchen.Application/Features/Distributions/AddMealDistributionLine.cs` | BeneficiaryId×5 BeneficiaryLinkGuard×2 IBeneficiaryDirectory×1 |
| `Modules/Kitchen/Kitchen.Application/Features/Distributions/ConfirmMealDistribution.cs` | BeneficiaryId×2 BeneficiaryRef×2 IBeneficiaryDirectory×2 |
| `Modules/Kitchen/Kitchen.Application/Features/Distributions/GetMealDistributions.cs` | BeneficiaryId×1 |
| `Modules/Kitchen/Kitchen.Application/Features/Lookups/GetBeneficiaryLookup.cs` | BeneficiaryRef×3 IBeneficiaryDirectory×3 |
| `Modules/Kitchen/Kitchen.Application/Features/Reports/DistributionReports.cs` | BeneficiaryId×5 |
| `Modules/Kitchen/Kitchen.Application/Features/Reports/SeasonReportBuilder.cs` | BeneficiaryId×6 |
| `Modules/Kitchen/Kitchen.Contracts/Distributions/MealDistributionContracts.cs` | BeneficiaryId×3 |
| `Modules/Kitchen/Kitchen.Contracts/Reports/ReportContracts.cs` | BeneficiaryId×2 |
| `Modules/Kitchen/Kitchen.Domain/Distributions/MealDistributionLine.cs` | BeneficiaryId×3 |
| `Modules/Kitchen/Kitchen.Infrastructure/Configurations/MealDistributionLineConfiguration.cs` | BeneficiaryId×6 |
| `Modules/Kitchen/Kitchen.Infrastructure/Endpoints/MealDistributionEndpoints.cs` | BeneficiaryId×2 |
| `Modules/Kitchen/Kitchen.Infrastructure/KitchenModule.cs` | IBeneficiaryUsageProbe×1 |

**Database columns renamed in the other modules** (each module's own `FamilyRenameV1`, using `RenameColumn` only):
- `fin."Sponsorships"`: `BeneficiaryId` → `FamilyId` first, then `MemberId` → `BeneficiaryId`;
- `fin."SponsorshipEvents"`: `FromBeneficiaryId` → `FromFamilyId`, `ToBeneficiaryId` → `ToFamilyId`, `MemberId` → `BeneficiaryId`;
- `fin."Borrowers"`: `BeneficiaryId` → `FamilyId`;
- `fin."FinancialTransactions"`: `PayeeBeneficiaryId` → `PayeeFamilyId`;
- `inv."Distributions"`, `inv."StockReturns"` and `kit."MealDistributionLines"`: `BeneficiaryId` → `FamilyId`.

The check constraints `CK_StockReturns_*` and `CK_MealDistributionLines_BeneficiaryId` are re-created with the new column name, because Postgres rewrites a column reference inside a CHECK on a rename; only the constraint NAME is renamed. Each index and FK name that embeds the old column is renamed.

**Query parameters and JSON keys** that the web sends or reads change with the DTO property names: `beneficiaryId` → `familyId`, `memberId` → `beneficiaryId`, `beneficiaryNameAr` → `familyNameAr`, `payeeBeneficiaryId` → `payeeFamilyId`. Web W1 follows them all; the list is in its PROGRESS hand-off.

## Proof scripts that name the old tables or columns

`scripts/kproof/proofs/fam.mjs`, `bs.mjs`, `rv3.mjs`, `fin3/4/6/8/9/12/14.mjs`, `finlib.mjs`, `scripts/fam/*`: their SQL and route strings move to the new names in A1, so the existing suites keep running as regression gates.

## Web (`association_web`) — W1

| Area | Files |
|---|---|
| Data layer | `src/app/data/beneficiaries/*` (5 services, 3 models) → `src/app/data/families/*`; routes `/api/families/*` |
| Feature | `src/app/features/beneficiaries/*` (list, drawer, profile, create, family, members, restructure, attachments, history, lookups) |
| IA / routing | `core/nav/ia.ts:260-273,547`, `app.pages.ts:58,146,298-303`, `core/router/legacy-map.ts:50-53`, `core/nav/quick-actions.ts:21`, `data/reference/discovery-api.service.ts:58`, the baselines `bs-baseline.ts` / `fam-baseline.ts` |
| Consumers | Finance: sponsorships (picker, form, drawer, dashboard), transactions (payee), loans, the reports registry. Inventory: the distributions drawer and API service, returns, the report registry. Kitchen: the distributions drawer, the lookups service. `reference-store.ts:509,528`, `master-data-api.service.ts:75`, `reference-lookups-api.service.ts:84`, `use-resolved-names.ts`, `util/enum-labels.ts`, `core/csv/csv.ts`, `core/errors/error-display.service.ts` |
| Permissions | `core/permissions/permissions.ts:233-254` (labels; +Export in W4) |
