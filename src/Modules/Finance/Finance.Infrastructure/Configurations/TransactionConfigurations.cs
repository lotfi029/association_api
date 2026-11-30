using BuildingBlocks;
using Finance.Domain.Accounts;
using Finance.Domain.Categories;
using Finance.Domain.Entries;
using Finance.Domain.Funds;
using Finance.Domain.Loans;
using Finance.Domain.Payroll;
using Finance.Domain.Programs;
using Finance.Domain.Reconciliations;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class FinancialTransactionConfiguration : IEntityTypeConfiguration<FinancialTransaction>
{
    public void Configure(EntityTypeBuilder<FinancialTransaction> builder)
    {
        builder.ToTable("FinancialTransactions", t =>
        {
            // D-FIN-6: > 0 and ≤ 100,000,000; a system Draft may sit at 0 («بلا سعر», D-FIN-20) until an amount is set
            // (or it is cancelled) - submit refuses 0.
            t.HasCheckConstraint(
                "CK_FinancialTransactions_Amount",
                "\"Amount\" <= 100000000 AND (\"Amount\" > 0 OR (\"Amount\" = 0 AND \"IsSystemGenerated\" AND \"Status\" IN (1, 5)))");

            // Plan §1: the shape per Type. Income/expense: account + category, both optional only on a system Draft
            // (or once it is Cancelled). Transfer: two different accounts, a destination fund, no category.
            // Adjustment: account + category + sign. Reversal: the original it reverses.
            t.HasCheckConstraint(
                "CK_FinancialTransactions_Shape",
                "(\"Type\" IN (1, 2) AND \"FromAccountId\" IS NULL AND \"ToAccountId\" IS NULL AND "
                + "((\"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL) OR (\"IsSystemGenerated\" AND \"Status\" IN (1, 5)))) "
                + "OR (\"Type\" = 3 AND \"FromAccountId\" IS NOT NULL AND \"ToAccountId\" IS NOT NULL AND \"FromAccountId\" <> \"ToAccountId\" "
                + "AND \"ToFundId\" IS NOT NULL AND \"AccountId\" IS NULL AND \"CategoryId\" IS NULL) "
                + "OR (\"Type\" = 4 AND \"AccountId\" IS NOT NULL AND \"CategoryId\" IS NOT NULL AND \"AdjustmentSign\" IN (-1, 1)) "
                + "OR (\"Type\" = 5 AND \"ReversesTransactionId\" IS NOT NULL)");

            // Plan §2 "Kitchen dimension": KitchenId/SeasonId only on a Kitchen-fund document (FundKind copy = 2).
            t.HasCheckConstraint(
                "CK_FinancialTransactions_Kitchen",
                "(\"KitchenId\" IS NULL AND \"SeasonId\" IS NULL) OR \"FundKind\" = 2");

            // A destination fund and the inter-fund flag belong to a transfer (and the reversal of one) only.
            t.HasCheckConstraint(
                "CK_FinancialTransactions_ToFund",
                "\"Type\" IN (3, 5) OR (\"ToFundId\" IS NULL AND NOT \"IsInterFund\")");

            // Rev. 2: a document belongs to at most one of a sponsorship, a loan or a settled entry, so the approval's
            // lock branches (plan §6) are exclusive.
            t.HasCheckConstraint(
                "CK_FinancialTransactions_OneLink",
                "num_nonnulls(\"SponsorshipId\", \"LoanId\", \"SettlesEntryId\", \"ProgramId\") <= 1");

            // SE-3: a program payout names its order line; a contribution names none.
            t.HasCheckConstraint(
                "CK_FinancialTransactions_ProgramLine",
                "\"ProgramOrderLineId\" IS NULL OR (\"ProgramId\" IS NOT NULL AND \"Type\" = 2)");
        });
        builder.ConfigureEntityConventions();

        builder.Property(t => t.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(t => t.Number).IsUnique();
        builder.Property(t => t.Type).HasConversion<byte>();
        builder.Property(t => t.Status).HasConversion<byte>();
        builder.Property(t => t.FundKind).HasConversion<byte>();
        builder.Property(t => t.PaymentMethod).HasConversion<byte?>();
        builder.Property(t => t.Amount).HasPrecision(18, 2);
        builder.Property(t => t.SourceText).HasMaxLength(200);
        builder.Property(t => t.PayeeText).HasMaxLength(200);
        builder.Property(t => t.Reference).HasMaxLength(100);
        builder.Property(t => t.Notes).HasMaxLength(1000);
        builder.Property(t => t.NeedsReviewReason).HasMaxLength(500);
        builder.Property(t => t.AttachmentPath).HasMaxLength(500);
        builder.Property(t => t.AttachmentFileName).HasMaxLength(255);
        builder.Property(t => t.AttachmentContentType).HasMaxLength(100);
        builder.Property(t => t.RejectReason).HasMaxLength(500);
        builder.Property(t => t.CancelReason).HasMaxLength(500);
        builder.Property(t => t.ReversalReason).HasMaxLength(500);

        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(t => t.FromAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(t => t.ToAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(t => t.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(t => t.ToFundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TransactionCategory>().WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(t => t.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Loan>().WithMany().HasForeignKey(t => t.LoanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SimpleEntry>().WithMany().HasForeignKey(t => t.SettlesEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PayrollPosting>().WithMany().HasForeignKey(t => t.PayrollPostingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(t => t.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramOrderLine>().WithMany().HasForeignKey(t => t.ProgramOrderLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.ProgramId, "IX_FinancialTransactions_ProgramId").HasFilter("\"ProgramId\" IS NOT NULL");
        builder.HasIndex(t => t.ProgramOrderLineId, "IX_FinancialTransactions_ProgramOrderLineId").HasFilter("\"ProgramOrderLineId\" IS NOT NULL");
        builder.HasOne<Reconciliation>().WithMany().HasForeignKey(t => t.ReconciliationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(t => t.ReversesTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(t => t.ReversedByTransactionId).OnDelete(DeleteBehavior.Restrict);

        // D-FIN-20 / R9: one draft per vendor receipt - the handler checks first; this is only the backstop.
        builder.HasIndex(t => t.SourceReceiptId, "UX_FinancialTransactions_SourceReceiptId")
            .IsUnique().HasFilter("\"SourceReceiptId\" IS NOT NULL");

        // D-FIN-13: a document is reversed at most once. F3: counted over LIVE reversals only (not Rejected = 4, not
        // Cancelled = 5) - a rejected or cancelled reversal request must not block a new one. The handler checks first
        // under the original's row lock; this is the backstop.
        builder.HasIndex(t => t.ReversesTransactionId, "UX_FinancialTransactions_ReversesTransactionId")
            .IsUnique().HasFilter("\"ReversesTransactionId\" IS NOT NULL AND \"Status\" NOT IN (4, 5)");

        builder.HasIndex(t => new { t.Status, t.Type });
        // SPM (D-2): the monthly model's sponsor payments, per sponsor.
        builder.HasIndex(t => t.SourceSupplierId, "IX_FinancialTransactions_SponsorPayments").HasFilter("\"IsSponsorPayment\"");
        builder.HasIndex(t => new { t.FundId, t.Date });
        builder.HasIndex(t => t.SourcePurchaseOrderId);
        builder.HasIndex(t => t.KitchenId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>Insert-only (the migration adds the trigger that refuses UPDATE, DELETE and TRUNCATE) - no <c>xmin</c>.</summary>
internal sealed class TransactionStatusHistoryConfiguration : IEntityTypeConfiguration<TransactionStatusHistory>
{
    public void Configure(EntityTypeBuilder<TransactionStatusHistory> builder)
    {
        builder.ToTable("TransactionStatusHistory");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.FromStatus).HasConversion<byte?>();
        builder.Property(h => h.ToStatus).HasConversion<byte>();
        builder.Property(h => h.Reason).HasMaxLength(500);

        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(h => h.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(h => new { h.TransactionId, h.AtUtc });
    }
}

/// <summary>The insert-only money ledger, <c>fin.MoneyLedger</c> - no <c>xmin</c> (nothing ever updates a row). REVOKE +
/// row trigger + statement-level no-truncate trigger are raw SQL in <c>InitialFin</c>, the <c>InitialKit</c> shape.</summary>
internal sealed class MoneyLedgerEntryConfiguration : IEntityTypeConfiguration<MoneyLedgerEntry>
{
    public void Configure(EntityTypeBuilder<MoneyLedgerEntry> builder)
    {
        builder.ToTable("MoneyLedger", t =>
        {
            t.HasCheckConstraint("CK_MoneyLedger_Amount", "\"Amount\" <> 0");
            t.HasCheckConstraint("CK_MoneyLedger_Document", "\"TransactionId\" IS NOT NULL OR \"EntryType\" = 1");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.EntryType).HasConversion<byte>();

        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(e => e.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(e => e.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TransactionCategory>().WithMany().HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.AccountId, e.Date });
        builder.HasIndex(e => new { e.FundId, e.Date });
    }
}
