using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Domain.Sponsorships;
using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>
/// Owns schema <c>ben</c>. Plain <see cref="DbContext"/>, matching <c>InventoryDbContext</c>'s own
/// N0-era shape. split-sup-ben Phase 4: <c>Family</c>/<c>FamilyNeed</c>/<c>SocialStatus</c>/
/// <c>CaseType</c> moved in from Inventory, data intact (<c>ALTER TABLE ... SET SCHEMA</c>, never
/// copied), along with the <c>ben_number_seq</c> sequence (Phase 0's own C7 finding: not
/// column-owned, so no <c>HasSequence</c> declaration is needed here even after the move - it is
/// read purely through raw ADO.NET, never through this model).
/// </summary>
internal sealed class BeneficiariesDbContext(DbContextOptions<BeneficiariesDbContext> options) : DbContext(options)
{
    public DbSet<Family> Families => Set<Family>();
    public DbSet<SocialStatus> SocialStatuses => Set<SocialStatus>();
    public DbSet<CaseType> CaseTypes => Set<CaseType>();
    public DbSet<BeneficiaryPriority> BeneficiaryPriorities => Set<BeneficiaryPriority>();
    public DbSet<FamilyCaseType> FamilyCaseTypes => Set<FamilyCaseType>();
    public DbSet<Attachment> Attachments => Set<Attachment>();

    // FAM-A1: the members, the family history and the four member/family lookups.
    public DbSet<Beneficiary> Beneficiaries => Set<Beneficiary>();
    public DbSet<FamilyEvent> FamilyEvents => Set<FamilyEvent>();
    public DbSet<EducationStatus> EducationStatuses => Set<EducationStatus>();
    public DbSet<WorkStatus> WorkStatuses => Set<WorkStatus>();
    public DbSet<HealthStatus> HealthStatuses => Set<HealthStatus>();
    public DbSet<IncomeStatus> IncomeStatuses => Set<IncomeStatus>();

    // FC A2: the case-study data and the needs tables (A3's logic).
    public DbSet<Governorate> Governorates => Set<Governorate>();
    public DbSet<Center> Centers => Set<Center>();
    public DbSet<Village> Villages => Set<Village>();
    public DbSet<IncomeType> IncomeTypes => Set<IncomeType>();
    public DbSet<ExpenseType> ExpenseTypes => Set<ExpenseType>();
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<FamilyIncome> FamilyIncomes => Set<FamilyIncome>();
    public DbSet<FamilyExpense> FamilyExpenses => Set<FamilyExpense>();
    public DbSet<FamilyHousing> FamilyHousing => Set<FamilyHousing>();
    public DbSet<FamilyResearch> FamilyResearch => Set<FamilyResearch>();
    public DbSet<NeedCategory> NeedCategories => Set<NeedCategory>();
    public DbSet<Need> Needs => Set<Need>();
    public DbSet<NeedDocument> NeedDocuments => Set<NeedDocument>();
    public DbSet<LegacySensitiveId> LegacySensitiveIds => Set<LegacySensitiveId>();
    public DbSet<FamilyExport> FamilyExports => Set<FamilyExport>(); // FC A4

    // SPN: the sponsorship engine (schema spn).
    public DbSet<DurationType> DurationTypes => Set<DurationType>();
    public DbSet<SponsorEngineSettings> SponsorSettings => Set<SponsorEngineSettings>();
    public DbSet<SponsorNeed> SponsorNeeds => Set<SponsorNeed>();
    public DbSet<NeedCost> NeedCosts => Set<NeedCost>();
    public DbSet<Sponsorship> Sponsorships => Set<Sponsorship>();
    public DbSet<SponsorshipMember> SponsorshipMembers => Set<SponsorshipMember>();
    public DbSet<MemberAmount> MemberAmounts => Set<MemberAmount>();
    public DbSet<NeedAssignment> NeedAssignments => Set<NeedAssignment>();
    public DbSet<SponsorPayment> SponsorPayments => Set<SponsorPayment>();
    public DbSet<DisbursementOrder> DisbursementOrders => Set<DisbursementOrder>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<OrderCharge> OrderCharges => Set<OrderCharge>();
    public DbSet<SpnEvent> SpnEvents => Set<SpnEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("ben");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BeneficiariesDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
