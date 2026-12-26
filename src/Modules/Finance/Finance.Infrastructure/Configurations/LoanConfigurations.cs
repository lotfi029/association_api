using BuildingBlocks;
using Finance.Domain.Contacts;
using Finance.Domain.Entries;
using Finance.Domain.Funds;
using Finance.Domain.Loans;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class LoanCenterConfiguration : IEntityTypeConfiguration<LoanCenter>
{
    public void Configure(EntityTypeBuilder<LoanCenter> builder)
    {
        builder.ToTable("LoanCenters");
        builder.ConfigureEntityConventions();
        builder.Property(c => c.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(c => c.NameAr, "UX_LoanCenters_NameAr_Active").IsUnique().HasFilter("\"IsActive\"");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LoanVillageConfiguration : IEntityTypeConfiguration<LoanVillage>
{
    public void Configure(EntityTypeBuilder<LoanVillage> builder)
    {
        builder.ToTable("LoanVillages");
        builder.ConfigureEntityConventions();
        builder.Property(v => v.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasOne<LoanCenter>().WithMany().HasForeignKey(v => v.CenterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.CenterId, v.NameAr }).IsUnique();
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LoanProjectConfiguration : IEntityTypeConfiguration<LoanProject>
{
    public void Configure(EntityTypeBuilder<LoanProject> builder)
    {
        builder.ToTable("LoanProjects");
        builder.ConfigureEntityConventions();
        builder.Property(p => p.NameAr).HasMaxLength(100).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(p => p.NameAr, "UX_LoanProjects_NameAr_Active").IsUnique().HasFilter("\"IsActive\"");
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LoanProductConfiguration : IEntityTypeConfiguration<LoanProduct>
{
    public void Configure(EntityTypeBuilder<LoanProduct> builder)
    {
        builder.ToTable("LoanProducts", t =>
        {
            t.HasCheckConstraint("CK_LoanProducts_Amount", "\"Amount\" > 0 AND \"Amount\" <= 100000000");
            t.HasCheckConstraint("CK_LoanProducts_DiscountRate", "\"DiscountRate\" BETWEEN 0 AND 1");
            t.HasCheckConstraint("CK_LoanProducts_Months", "\"Months\" BETWEEN 1 AND 120");
            t.HasCheckConstraint("CK_LoanProducts_Terms", "\"NetDue\" > 0 AND \"Installment\" > 0 AND \"LastInstallment\" > 0");
        });
        builder.ConfigureEntityConventions();
        builder.Property(p => p.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.HasIndex(p => p.NameAr).IsUnique();
        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.DiscountRate).HasPrecision(5, 4);
        builder.Property(p => p.NetDue).HasPrecision(18, 2);
        builder.Property(p => p.Installment).HasPrecision(18, 2);
        builder.Property(p => p.LastInstallment).HasPrecision(18, 2);
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class BorrowerConfiguration : IEntityTypeConfiguration<Borrower>
{
    public void Configure(EntityTypeBuilder<Borrower> builder)
    {
        builder.ToTable("Borrowers", t => t.HasCheckConstraint("CK_Borrowers_NationalId", "\"NationalId\" ~ '^[0-9]{14}$'"));
        builder.ConfigureEntityConventions();
        builder.Property(b => b.FullName).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(b => b.NationalId).HasColumnType("char(14)").IsRequired();
        builder.HasIndex(b => b.NationalId).IsUnique();
        builder.Property(b => b.Phone).HasMaxLength(20);
        builder.Property(b => b.Notes).HasMaxLength(500);
        builder.HasOne<LoanCenter>().WithMany().HasForeignKey(b => b.CenterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LoanVillage>().WithMany().HasForeignKey(b => b.VillageId).OnDelete(DeleteBehavior.Restrict);

        // FamilyId is a bare Guid into ben - no foreign key across schemas.
        builder.HasIndex(b => b.FamilyId);
        builder.HasIndex(b => b.Phone);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LoanConfiguration : IEntityTypeConfiguration<Loan>
{
    public void Configure(EntityTypeBuilder<Loan> builder)
    {
        builder.ToTable("Loans", t =>
        {
            t.HasCheckConstraint("CK_Loans_Collected", "\"CollectedAmount\" BETWEEN 0 AND \"NetDue\"");
            t.HasCheckConstraint("CK_Loans_WrittenOff", "\"WrittenOffAmount\" >= 0");
            t.HasCheckConstraint("CK_Loans_Balance", "\"CollectedAmount\" + \"WrittenOffAmount\" <= \"NetDue\"");
            t.HasCheckConstraint("CK_Loans_InstallmentCount", "\"InstallmentCount\" BETWEEN 1 AND 120");
            t.HasCheckConstraint("CK_Loans_Status", "\"Status\" BETWEEN 1 AND 7");
            t.HasCheckConstraint("CK_Loans_GuarantorNationalId", "\"GuarantorNationalId\" IS NULL OR \"GuarantorNationalId\" ~ '^[0-9]{14}$'");
            t.HasCheckConstraint("CK_Loans_Terms", "\"Amount\" > 0 AND \"NetDue\" > 0 AND \"DiscountRate\" BETWEEN 0 AND 1");
            t.HasCheckConstraint("CK_Loans_OpeningAsOf", "\"IsOpeningBalance\" = (\"OpeningAsOfDate\" IS NOT NULL)");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(l => l.Remaining);
        builder.Ignore(l => l.IsEditable);

        builder.Property(l => l.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(l => l.Number).IsUnique();
        builder.Property(l => l.Amount).HasPrecision(18, 2);
        builder.Property(l => l.DiscountRate).HasPrecision(5, 4);
        builder.Property(l => l.DiscountAmount).HasPrecision(18, 2);
        builder.Property(l => l.NetDue).HasPrecision(18, 2);
        builder.Property(l => l.InstallmentAmount).HasPrecision(18, 2);
        builder.Property(l => l.LastInstallmentAmount).HasPrecision(18, 2);
        builder.Property(l => l.CollectedAmount).HasPrecision(18, 2);
        builder.Property(l => l.WrittenOffAmount).HasPrecision(18, 2);
        builder.Property(l => l.GuarantorName).HasMaxLength(150);
        builder.Property(l => l.GuarantorNationalId).HasColumnType("char(14)");
        builder.Property(l => l.GuarantorPhone).HasMaxLength(20);
        builder.Property(l => l.Status).HasConversion<byte>();
        builder.Property(l => l.CancelReason).HasMaxLength(500);
        builder.Property(l => l.Notes).HasMaxLength(1000);

        builder.HasOne<Borrower>().WithMany().HasForeignKey(l => l.BorrowerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LoanProduct>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LoanProject>().WithMany().HasForeignKey(l => l.ProjectId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(l => l.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(l => l.PayoutTransactionId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => l.PayoutTransactionId, "UX_Loans_PayoutTransactionId").IsUnique().HasFilter("\"PayoutTransactionId\" IS NOT NULL");
        builder.HasIndex(l => new { l.BorrowerId, l.Status });
        builder.HasIndex(l => l.Status);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LoanInstallmentConfiguration : IEntityTypeConfiguration<LoanInstallment>
{
    public void Configure(EntityTypeBuilder<LoanInstallment> builder)
    {
        builder.ToTable("LoanInstallments", t =>
        {
            t.HasCheckConstraint("CK_LoanInstallments_Paid", "\"PaidAmount\" BETWEEN 0 AND \"Amount\"");
            t.HasCheckConstraint("CK_LoanInstallments_Amount", "\"Amount\" > 0");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(i => i.Open);
        builder.Property(i => i.Amount).HasPrecision(18, 2);
        builder.Property(i => i.PaidAmount).HasPrecision(18, 2);
        builder.HasOne<Loan>().WithMany().HasForeignKey(i => i.LoanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.LoanId, i.SeqNo }).IsUnique();
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LoanAllocationConfiguration : IEntityTypeConfiguration<LoanAllocation>
{
    public void Configure(EntityTypeBuilder<LoanAllocation> builder)
    {
        builder.ToTable("LoanAllocations", t =>
        {
            t.HasCheckConstraint("CK_LoanAllocations_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_LoanAllocations_Opening", "\"IsOpening\" = (\"TransactionId\" IS NULL)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(a => a.Amount).HasPrecision(18, 2);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(a => a.TransactionId).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Loan>().WithMany().HasForeignKey(a => a.LoanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LoanInstallment>().WithMany().HasForeignKey(a => a.InstallmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(a => a.ReversedByTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>Insert-only, like the contact log. The migration also adds the trigger that keeps at most one live write-off for a
/// loan: "live" is "has no reversal row", which a unique index can't say.</summary>
internal sealed class LoanWriteOffConfiguration : IEntityTypeConfiguration<LoanWriteOff>
{
    public void Configure(EntityTypeBuilder<LoanWriteOff> builder)
    {
        builder.ToTable("LoanWriteOffs", t =>
        {
            t.HasCheckConstraint("CK_LoanWriteOffs_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_LoanWriteOffs_File", "num_nonnulls(\"AttachmentPath\", \"AttachmentFileName\", \"AttachmentContentType\") IN (0, 3)");
        });
        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Amount).HasPrecision(18, 2);
        builder.Property(w => w.Reason).HasMaxLength(500).IsRequired();
        builder.Property(w => w.AttachmentPath).HasMaxLength(500);
        builder.Property(w => w.AttachmentFileName).HasMaxLength(255);
        builder.Property(w => w.AttachmentContentType).HasMaxLength(100);
        builder.HasOne<Loan>().WithMany().HasForeignKey(w => w.LoanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SimpleEntry>().WithMany().HasForeignKey(w => w.SourceEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => w.LoanId);
        builder.HasIndex(w => w.SourceEntryId, "UX_LoanWriteOffs_SourceEntryId").IsUnique().HasFilter("\"SourceEntryId\" IS NOT NULL");
    }
}

internal sealed class LoanWriteOffReversalConfiguration : IEntityTypeConfiguration<LoanWriteOffReversal>
{
    public void Configure(EntityTypeBuilder<LoanWriteOffReversal> builder)
    {
        builder.ToTable("LoanWriteOffReversals");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Reason).HasMaxLength(500).IsRequired();
        builder.HasOne<LoanWriteOff>().WithMany().HasForeignKey(r => r.WriteOffId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.WriteOffId, "UX_LoanWriteOffReversals_WriteOffId").IsUnique();
    }
}

/// <summary>Insert-only (the migration adds the triggers that refuse UPDATE, DELETE and TRUNCATE) - no <c>xmin</c>.</summary>
internal sealed class ContactLogConfiguration : IEntityTypeConfiguration<ContactLog>
{
    public void Configure(EntityTypeBuilder<ContactLog> builder)
    {
        builder.ToTable("ContactLog", t =>
        {
            t.HasCheckConstraint("CK_ContactLog_PartyType", "\"PartyType\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_ContactLog_Reason", "\"Reason\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_ContactLog_Outcome", "\"Outcome\" BETWEEN 1 AND 7");
        });
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.PartyType).HasConversion<byte>();
        builder.Property(c => c.Reason).HasConversion<byte>();
        builder.Property(c => c.Outcome).HasConversion<byte>();
        builder.Property(c => c.Note).HasMaxLength(500);
        builder.HasOne<Loan>().WithMany().HasForeignKey(c => c.LoanId).OnDelete(DeleteBehavior.Restrict);

        // SponsorshipId stays FK-less on purpose: sponsor contacts arrive with rev. 1 S-15.
        builder.HasIndex(c => new { c.PartyType, c.PartyId, c.ContactedAtUtc });
        builder.HasIndex(c => c.LoanId);
    }
}
