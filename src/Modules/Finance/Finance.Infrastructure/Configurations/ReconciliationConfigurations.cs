using BuildingBlocks;
using Finance.Domain.Accounts;
using Finance.Domain.Funds;
using Finance.Domain.Reconciliations;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class ReconciliationConfiguration : IEntityTypeConfiguration<Reconciliation>
{
    public void Configure(EntityTypeBuilder<Reconciliation> builder)
    {
        builder.ToTable("Reconciliations");
        builder.ConfigureEntityConventions();

        builder.Property(r => r.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.Number).IsUnique();
        builder.Property(r => r.Kind).HasConversion<byte>();
        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.SystemBalance).HasPrecision(18, 2);
        builder.Property(r => r.CountedBalance).HasPrecision(18, 2);
        builder.Property(r => r.StatementBalance).HasPrecision(18, 2);
        builder.Property(r => r.OutstandingIn).HasPrecision(18, 2);
        builder.Property(r => r.OutstandingOut).HasPrecision(18, 2);
        builder.Property(r => r.Difference).HasPrecision(18, 2);
        builder.Property(r => r.Reason).HasMaxLength(500);
        builder.Property(r => r.Notes).HasMaxLength(1000);
        builder.Property(r => r.CancelReason).HasMaxLength(500);

        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(r => r.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(r => r.AdjustmentTransactionId).OnDelete(DeleteBehavior.Restrict);

        // Plan §1: one open (Draft or PendingApproval) reconciliation per account.
        builder.HasIndex(r => r.AccountId, "UX_Reconciliations_Open").IsUnique().HasFilter("\"Status\" IN (1, 2)");
        builder.HasIndex(r => new { r.AccountId, r.Status, r.AsOfDate });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class CashCountLineConfiguration : IEntityTypeConfiguration<CashCountLine>
{
    public void Configure(EntityTypeBuilder<CashCountLine> builder)
    {
        builder.ToTable("CashCountLines", t =>
        {
            t.HasCheckConstraint("CK_CashCountLines_Denomination", "\"Denomination\" > 0");
            t.HasCheckConstraint("CK_CashCountLines_Count", "\"Count\" >= 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Ignore(l => l.Total);
        builder.Property(l => l.Denomination).HasPrecision(10, 2);

        builder.HasOne<Reconciliation>().WithMany().HasForeignKey(l => l.ReconciliationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.ReconciliationId, l.Denomination }).IsUnique();
    }
}

/// <summary>The ledger row is the key: a row can be cleared by one reconciliation only.</summary>
internal sealed class ReconciliationItemConfiguration : IEntityTypeConfiguration<ReconciliationItem>
{
    public void Configure(EntityTypeBuilder<ReconciliationItem> builder)
    {
        builder.ToTable("ReconciliationItems");
        builder.HasKey(i => i.LedgerEntryId);
        builder.Property(i => i.LedgerEntryId).ValueGeneratedNever();

        builder.HasOne<MoneyLedgerEntry>().WithMany().HasForeignKey(i => i.LedgerEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Reconciliation>().WithMany().HasForeignKey(i => i.ReconciliationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => i.ReconciliationId);
    }
}

/// <summary>O9 - a copy of Inventory's <c>SettingConfiguration</c>.</summary>
internal sealed class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public void Configure(EntityTypeBuilder<Setting> builder)
    {
        builder.ToTable("Settings");
        builder.HasKey(s => s.Key);
        builder.Property(s => s.Key).HasMaxLength(100);
        builder.Property(s => s.Value).HasMaxLength(500).IsRequired();
        builder.Property(s => s.Category).HasMaxLength(50).IsRequired();
        builder.Property(s => s.Description).HasMaxLength(500);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
