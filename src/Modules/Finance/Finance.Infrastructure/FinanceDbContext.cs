using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Finance.Domain.Accounts;
using Finance.Domain.Assets;
using Finance.Domain.Categories;
using Finance.Domain.Contacts;
using Finance.Domain.Entries;
using Finance.Domain.Funds;
using Finance.Domain.Loans;
using Finance.Domain.Parties;
using Finance.Domain.Payroll;
using Finance.Domain.Reconciliations;
using Finance.Domain.Settings;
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
    public DbSet<TransactionNeed> TransactionNeeds => Set<TransactionNeed>();
    public DbSet<TransactionFamily> TransactionFamilies => Set<TransactionFamily>();
    public DbSet<MoneyLedgerEntry> MoneyLedger => Set<MoneyLedgerEntry>();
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
    public DbSet<LoanWriteOff> LoanWriteOffs => Set<LoanWriteOff>();
    public DbSet<LoanWriteOffReversal> LoanWriteOffReversals => Set<LoanWriteOffReversal>();
    public DbSet<ContactLog> ContactLog => Set<ContactLog>();
    public DbSet<SimpleEntry> SimpleEntries => Set<SimpleEntry>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<FixedAsset> FixedAssets => Set<FixedAsset>();
    public DbSet<AssetDepreciation> AssetDepreciation => Set<AssetDepreciation>();
    public DbSet<PayrollPosting> PayrollPostings => Set<PayrollPosting>();
    public DbSet<PayrollPostingLine> PayrollPostingLines => Set<PayrollPostingLine>();
    public DbSet<PartyAccount> PartyAccounts => Set<PartyAccount>();
    public DbSet<PartyLedgerEntry> PartyLedger => Set<PartyLedgerEntry>();
    public DbSet<PartyPocketLimit> PartyPocketLimits => Set<PartyPocketLimit>();
    public DbSet<TransactionPartyLine> TransactionPartyLines => Set<TransactionPartyLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("fin");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);

        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
