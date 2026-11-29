using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Finance.Domain.Accounts;
using Finance.Domain.Assets;
using Finance.Domain.Categories;
using Finance.Domain.Contacts;
using Finance.Domain.Entries;
using Finance.Domain.Funds;
using Finance.Domain.Loans;
using Finance.Domain.Payroll;
using Finance.Domain.Programs;
using Finance.Domain.Reconciliations;
using Finance.Domain.Settings;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>Owns schema <c>fin</c>. A plain <see cref="DbContext"/>, like <c>KitchenDbContext</c> - Finance owns neither
/// HR nor Identity. The outbox and the audit log live in <c>shared</c> (<c>ownsMigration: false</c>).</summary>
internal sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    public DbSet<Fund> Funds => Set<Fund>();
    public DbSet<FundAccess> FundAccess => Set<FundAccess>();
    public DbSet<FinancialAccount> FinancialAccounts => Set<FinancialAccount>();
    public DbSet<TransactionCategory> TransactionCategories => Set<TransactionCategory>();
    public DbSet<FinancialTransaction> FinancialTransactions => Set<FinancialTransaction>();
    public DbSet<TransactionStatusHistory> TransactionStatusHistory => Set<TransactionStatusHistory>();
    public DbSet<MoneyLedgerEntry> MoneyLedger => Set<MoneyLedgerEntry>();
    public DbSet<Sponsorship> Sponsorships => Set<Sponsorship>();
    public DbSet<SponsorshipInstallment> SponsorshipInstallments => Set<SponsorshipInstallment>();
    public DbSet<SponsorshipAllocation> SponsorshipAllocations => Set<SponsorshipAllocation>();
    public DbSet<SponsorshipEvent> SponsorshipEvents => Set<SponsorshipEvent>(); // FAM-A4
    public DbSet<SponsorSettings> SponsorSettings => Set<SponsorSettings>();
    public DbSet<SponsorshipPause> SponsorshipPauses => Set<SponsorshipPause>(); // SPM
    public DbSet<SponsorshipAmount> SponsorshipAmounts => Set<SponsorshipAmount>(); // SPM
    public DbSet<SponsorMonthCredit> SponsorMonthCredits => Set<SponsorMonthCredit>(); // SPM
    public DbSet<Reconciliation> Reconciliations => Set<Reconciliation>();
    public DbSet<CashCountLine> CashCountLines => Set<CashCountLine>();
    public DbSet<ReconciliationItem> ReconciliationItems => Set<ReconciliationItem>();
    public DbSet<Setting> Settings => Set<Setting>();

    // Rev. 2: interest-free loans, simple entries, fixed assets, payroll posting (15 tables).
    public DbSet<LoanCenter> LoanCenters => Set<LoanCenter>();
    public DbSet<LoanVillage> LoanVillages => Set<LoanVillage>();
    public DbSet<LoanProject> LoanProjects => Set<LoanProject>();
    public DbSet<LoanProduct> LoanProducts => Set<LoanProduct>();
    public DbSet<Borrower> Borrowers => Set<Borrower>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanInstallment> LoanInstallments => Set<LoanInstallment>();
    public DbSet<LoanAllocation> LoanAllocations => Set<LoanAllocation>();
    public DbSet<ContactLog> ContactLog => Set<ContactLog>();
    public DbSet<SimpleEntry> SimpleEntries => Set<SimpleEntry>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<FixedAsset> FixedAssets => Set<FixedAsset>();
    public DbSet<AssetDepreciation> AssetDepreciation => Set<AssetDepreciation>();
    public DbSet<PayrollPosting> PayrollPostings => Set<PayrollPosting>();
    public DbSet<PayrollPostingLine> PayrollPostingLines => Set<PayrollPostingLine>();

    // SE-1 (sponsor engine): programs, sponsor commitments, enrollments.
    public DbSet<SupportProgram> Programs => Set<SupportProgram>();
    public DbSet<ProgramItem> ProgramItems => Set<ProgramItem>();
    public DbSet<ProgramSponsor> ProgramSponsors => Set<ProgramSponsor>();
    public DbSet<ProgramEnrollment> ProgramEnrollments => Set<ProgramEnrollment>();
    public DbSet<EnrollmentShare> EnrollmentShares => Set<EnrollmentShare>();
    public DbSet<ProgramEvent> ProgramEvents => Set<ProgramEvent>();
    public DbSet<SupportEntry> SupportEntries => Set<SupportEntry>();
    public DbSet<ProgramOrder> ProgramOrders => Set<ProgramOrder>();
    public DbSet<ProgramOrderLine> ProgramOrderLines => Set<ProgramOrderLine>();
    public DbSet<ProgramOrderCharge> ProgramOrderCharges => Set<ProgramOrderCharge>();
    public DbSet<ProgramGoodsContribution> ProgramGoodsContributions => Set<ProgramGoodsContribution>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("fin");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);

        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
