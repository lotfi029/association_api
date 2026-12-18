using Finance.Domain.Funds;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

/// <summary>PTY - <c>fin.PartyAccounts</c>. One row per (type, party); the Association is the one row with a null party
/// (<c>UX_PartyAccounts_Party</c> is NULLS NOT DISTINCT). Opened by <c>PartyAccounts.EnsureAsync</c> with
/// <c>INSERT … ON CONFLICT DO NOTHING</c>.</summary>
internal sealed class PartyAccountConfiguration : IEntityTypeConfiguration<PartyAccount>
{
    public void Configure(EntityTypeBuilder<PartyAccount> builder)
    {
        builder.ToTable("PartyAccounts", t =>
        {
            t.HasCheckConstraint("CK_PartyAccounts_Type", "\"PartyType\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_PartyAccounts_Status", "\"Status\" IN (1, 2)");
            t.HasCheckConstraint("CK_PartyAccounts_Party", "(\"PartyType\" = 3) = (\"PartyId\" IS NULL)");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => a.Number).IsUnique();
        builder.Property(a => a.PartyType).HasConversion<byte>();
        builder.Property(a => a.Status).HasConversion<byte>();
        builder.HasIndex(a => new { a.PartyType, a.PartyId }).IsUnique().AreNullsDistinct(false)
            .HasDatabaseName("UX_PartyAccounts_Party");

        builder.HasOne<Fund>().WithMany().HasForeignKey(a => a.FreeFundId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>PTY - the insert-only <c>fin.PartyLedger</c>: no <c>xmin</c> (nothing updates a row). REVOKE + row trigger +
/// no-truncate trigger are raw SQL in <c>PartyAccountsV1</c>, the <c>MoneyLedger</c> shape.</summary>
internal sealed class PartyLedgerEntryConfiguration : IEntityTypeConfiguration<PartyLedgerEntry>
{
    public void Configure(EntityTypeBuilder<PartyLedgerEntry> builder)
    {
        builder.ToTable("PartyLedger", t =>
        {
            t.HasCheckConstraint("CK_PartyLedger_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_PartyLedger_Direction", "\"Direction\" IN (1, 2)");
            t.HasCheckConstraint("CK_PartyLedger_Kind", "\"Kind\" BETWEEN 1 AND 10");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.Direction).HasConversion<byte>();
        builder.Property(e => e.Kind).HasConversion<byte>();

        builder.HasOne<PartyAccount>().WithMany().HasForeignKey(e => e.PartyAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PartyAccount>().WithMany().HasForeignKey(e => e.ForPartyAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(e => e.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(e => e.TransactionId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.PartyAccountId, e.FundId, e.SponsorshipId });
        builder.HasIndex(e => e.FundId);
        builder.HasIndex(e => e.TransactionId);
        builder.HasIndex(e => e.MoveId);
    }
}

/// <summary>PTY decision 13 - <c>fin.PartyPocketLimits</c>, one optional limit per sponsorship pocket.</summary>
internal sealed class PartyPocketLimitConfiguration : IEntityTypeConfiguration<PartyPocketLimit>
{
    public void Configure(EntityTypeBuilder<PartyPocketLimit> builder)
    {
        builder.ToTable("PartyPocketLimits", t =>
            t.HasCheckConstraint("CK_PartyPocketLimits_Limit", "\"SpendLimit\" > 0 AND \"SpendLimit\" <= 10000000"));
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.SpendLimit).HasPrecision(18, 2);
        builder.HasIndex(l => new { l.PartyAccountId, l.FundId, l.SponsorshipId }).IsUnique();

        builder.HasOne<PartyAccount>().WithMany().HasForeignKey(l => l.PartyAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(l => l.FundId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>PTY - <c>fin.TransactionPartyLines</c>, the planned attribution of a system Draft.</summary>
internal sealed class TransactionPartyLineConfiguration : IEntityTypeConfiguration<TransactionPartyLine>
{
    public void Configure(EntityTypeBuilder<TransactionPartyLine> builder)
    {
        builder.ToTable("TransactionPartyLines", t =>
        {
            t.HasCheckConstraint("CK_TransactionPartyLines_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_TransactionPartyLines_Party", "(\"PartyType\" = 3) = (\"PartyId\" IS NULL)");
            t.HasCheckConstraint("CK_TransactionPartyLines_Kind", "\"Kind\" BETWEEN 1 AND 10");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Amount).HasPrecision(18, 2);
        builder.Property(l => l.PartyType).HasConversion<byte>();
        builder.Property(l => l.ForPartyType).HasConversion<byte?>();
        builder.Property(l => l.Direction).HasConversion<byte>();
        builder.Property(l => l.Kind).HasConversion<byte>();

        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(l => l.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(l => l.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.TransactionId);
    }
}
