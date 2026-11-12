using BuildingBlocks;
using Finance.Domain.Categories;
using Finance.Domain.Funds;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

internal sealed class SponsorshipConfiguration : IEntityTypeConfiguration<Sponsorship>
{
    public void Configure(EntityTypeBuilder<Sponsorship> builder)
    {
        builder.ToTable("Sponsorships", t =>
        {
            // BS-A5: an open-ended sponsorship has no end date.
            t.HasCheckConstraint("CK_Sponsorships_Dates", "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint("CK_Sponsorships_IntervalCount", "\"IntervalCount\" BETWEEN 1 AND 366");
            t.HasCheckConstraint("CK_Sponsorships_Amount", "\"Amount\" > 0");
        });
        builder.ConfigureEntityConventions();

        builder.Property(s => s.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(s => s.Number).IsUnique();
        builder.Property(s => s.Amount).HasPrecision(18, 2);
        builder.Property(s => s.IntervalUnit).HasConversion<byte>();
        builder.Property(s => s.Preset).HasConversion<byte>();
        builder.Property(s => s.Status).HasConversion<byte>();
        builder.Property(s => s.Purpose).HasMaxLength(500);
        builder.Property(s => s.Notes).HasMaxLength(1000);
        builder.Property(s => s.CancelReason).HasMaxLength(500);
        builder.Property(s => s.CompleteReason).HasMaxLength(500);

        // BS-A5: a stored generated column, read back after each save (never written by EF).
        builder.Property(s => s.IsOpenEnded).HasComputedColumnSql("\"EndDate\" IS NULL", stored: true);

        builder.HasOne<Fund>().WithMany().HasForeignKey(s => s.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TransactionCategory>().WithMany().HasForeignKey(s => s.CategoryId).OnDelete(DeleteBehavior.Restrict);

        // SponsorSupplierId / FamilyId are bare Guids into sup / ben - no foreign key across schemas.
        builder.HasIndex(s => s.SponsorSupplierId);
        builder.HasIndex(s => s.FamilyId);
        builder.HasIndex(s => s.BeneficiaryId); // FAM-A3: a bare Guid into ben.Beneficiaries, no FK (the cross-module convention)
        builder.HasIndex(s => s.Status);

        // SPM (plan §5): the monthly model's columns. NeedLineId is a bare Guid into ben.NeedLines (no cross-schema FK).
        builder.Property(s => s.Model).HasConversion<byte>().HasDefaultValue(SponsorshipModel.Legacy).HasSentinel((SponsorshipModel)0);
        builder.Property(s => s.MonthlyAmount).HasPrecision(18, 2);
        builder.HasIndex(s => s.NeedLineId).HasFilter("\"NeedLineId\" IS NOT NULL").HasDatabaseName("IX_Sponsorships_NeedLineId");
        builder.HasIndex(s => s.Model);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Sponsorships_Model", "\"Model\" IN (1, 2)");
            t.HasCheckConstraint(
                "CK_Sponsorships_Monthly",
                "\"Model\" = 1 OR (\"MonthlyAmount\" > 0 AND \"StartMonth\" IS NOT NULL AND EXTRACT(DAY FROM \"StartMonth\") = 1 "
                + "AND (\"EndMonth\" IS NULL OR EXTRACT(DAY FROM \"EndMonth\") = 1))");
        });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>SPM: the pauses of a Monthly sponsorship.</summary>
internal sealed class SponsorshipPauseConfiguration : IEntityTypeConfiguration<SponsorshipPause>
{
    public void Configure(EntityTypeBuilder<SponsorshipPause> builder)
    {
        builder.ToTable("SponsorshipPauses", t =>
            t.HasCheckConstraint("CK_SponsorshipPauses_Months",
                "EXTRACT(DAY FROM \"FromMonth\") = 1 AND (\"ToMonth\" IS NULL OR \"ToMonth\" >= \"FromMonth\")"));
        builder.HasKey(p => p.Id);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(p => p.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.SponsorshipId);
    }
}

/// <summary>SPM (DV-1): the amount history of a Monthly sponsorship.</summary>
internal sealed class SponsorshipAmountConfiguration : IEntityTypeConfiguration<SponsorshipAmount>
{
    public void Configure(EntityTypeBuilder<SponsorshipAmount> builder)
    {
        builder.ToTable("SponsorshipAmounts", t =>
        {
            t.HasCheckConstraint("CK_SponsorshipAmounts_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_SponsorshipAmounts_Month", "EXTRACT(DAY FROM \"FromMonth\") = 1");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Amount).HasPrecision(18, 2);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(a => a.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.SponsorshipId, a.FromMonth });
    }
}

/// <summary>SPM (plan §5): the sponsor-month credits. SupplierId is a bare Guid into sup (no cross-schema FK).
/// Insert-only except the cancel flag (the migration's trigger).</summary>
internal sealed class SponsorMonthCreditConfiguration : IEntityTypeConfiguration<SponsorMonthCredit>
{
    public void Configure(EntityTypeBuilder<SponsorMonthCredit> builder)
    {
        builder.ToTable("SponsorMonthCredits", t =>
        {
            t.HasCheckConstraint("CK_SponsorMonthCredits_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_SponsorMonthCredits_Month", "EXTRACT(DAY FROM \"Month\") = 1");
            t.HasCheckConstraint("CK_SponsorMonthCredits_Source",
                "\"Source\" IN (1, 2, 3) AND (\"Source\" <> 1 OR \"TransactionId\" IS NOT NULL)");
        });
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Amount).HasPrecision(18, 2);
        builder.Property(c => c.Source).HasConversion<byte>();
        builder.Property(c => c.CancelReason).HasMaxLength(SponsorMonthCredit.CancelReasonMax);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(c => c.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(c => c.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.SupplierId, c.Month });
        builder.HasIndex(c => c.TransactionId);
    }
}

internal sealed class SponsorshipInstallmentConfiguration : IEntityTypeConfiguration<SponsorshipInstallment>
{
    public void Configure(EntityTypeBuilder<SponsorshipInstallment> builder)
    {
        builder.ToTable("SponsorshipInstallments", t =>
        {
            t.HasCheckConstraint("CK_SponsorshipInstallments_Paid", "\"PaidAmount\" >= 0 AND \"PaidAmount\" <= \"ExpectedAmount\"");
            t.HasCheckConstraint("CK_SponsorshipInstallments_Expected", "\"ExpectedAmount\" > 0");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(i => i.Remaining);

        builder.Property(i => i.ExpectedAmount).HasPrecision(18, 2);
        builder.Property(i => i.PaidAmount).HasPrecision(18, 2);
        builder.Property(i => i.State).HasConversion<byte>();

        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(i => i.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.SponsorshipId, i.SeqNo }).IsUnique();
        builder.HasIndex(i => new { i.SponsorshipId, i.DueDate });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class SponsorshipAllocationConfiguration : IEntityTypeConfiguration<SponsorshipAllocation>
{
    public void Configure(EntityTypeBuilder<SponsorshipAllocation> builder)
    {
        builder.ToTable("SponsorshipAllocations", t => t.HasCheckConstraint("CK_SponsorshipAllocations_Amount", "\"Amount\" > 0"));
        builder.ConfigureEntityConventions();
        builder.Ignore(a => a.IsCredit);

        builder.Property(a => a.Amount).HasPrecision(18, 2);

        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(a => a.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(a => a.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SponsorshipInstallment>().WithMany().HasForeignKey(a => a.InstallmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialTransaction>().WithMany().HasForeignKey(a => a.ReversedByTransactionId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>O4. Keyed by the sponsor's supplier id (a bare Guid into <c>sup</c>) - no <c>Entity</c> base.</summary>
internal sealed class SponsorSettingsConfiguration : IEntityTypeConfiguration<SponsorSettings>
{
    public void Configure(EntityTypeBuilder<SponsorSettings> builder)
    {
        builder.ToTable("SponsorSettings", t => t.HasCheckConstraint("CK_SponsorSettings_GraceDays", "\"GraceDays\" BETWEEN 0 AND 365"));
        builder.HasKey(s => s.SupplierId);
        builder.Property(s => s.SupplierId).ValueGeneratedNever();

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>FAM-A4: insert-only (the migration adds the triggers and the REVOKE) - no <c>xmin</c>. One row per
/// (sponsorship, source family event): the handlers' idempotency backstop.</summary>
internal sealed class SponsorshipEventConfiguration : IEntityTypeConfiguration<SponsorshipEvent>
{
    public void Configure(EntityTypeBuilder<SponsorshipEvent> builder)
    {
        builder.ToTable("SponsorshipEvents", t =>
        {
            t.HasCheckConstraint("CK_SponsorshipEvents_Kind", "\"Kind\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_SponsorshipEvents_Outcome", "\"Outcome\" BETWEEN 1 AND 2");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasConversion<byte>();
        builder.Property(e => e.Outcome).HasConversion<byte>();
        builder.Property(e => e.Note).HasMaxLength(SponsorshipEvent.NoteMax);

        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(e => e.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.SponsorshipId, e.SourceEventId }).IsUnique();

        // From/To/BeneficiaryId are bare Guids into ben - no foreign key across schemas.
    }
}
