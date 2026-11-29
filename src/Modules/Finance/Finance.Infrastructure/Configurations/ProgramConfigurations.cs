using BuildingBlocks;
using Finance.Domain.Funds;
using Finance.Domain.Programs;
using Finance.Domain.Sponsorships;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Finance.Infrastructure.Configurations;

/// <summary>SE-1 (sponsor engine). ItemId / WarehouseId / SponsorSupplierId / FamilyId / BeneficiaryId / NeedLineId are bare
/// Guids into inv / sup / ben - no foreign key across schemas.</summary>
internal sealed class SupportProgramConfiguration : IEntityTypeConfiguration<SupportProgram>
{
    public void Configure(EntityTypeBuilder<SupportProgram> builder)
    {
        builder.ToTable("Programs", t =>
        {
            t.HasCheckConstraint("CK_Programs_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_Programs_Dates", "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint("CK_Programs_Kind", "\"SupportsCash\" OR \"SupportsGoods\"");
            t.HasCheckConstraint("CK_Programs_LeadTime", "\"LeadTimeDays\" BETWEEN 0 AND 90");
        });
        builder.ConfigureEntityConventions();

        builder.Property(p => p.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.Number).IsUnique();
        builder.Property(p => p.NameAr).HasMaxLength(SupportProgram.NameMax).IsRequired();
        builder.HasIndex(p => p.NameAr).IsUnique();
        builder.Property(p => p.Description).HasMaxLength(SupportProgram.TextMax);
        builder.Property(p => p.Notes).HasMaxLength(SupportProgram.TextMax);
        builder.Property(p => p.CloseReason).HasMaxLength(500);
        builder.Property(p => p.Status).HasConversion<byte>();
        builder.Property(p => p.MonthlyBudget).HasPrecision(18, 2);
        builder.Property(p => p.MaxMonthlyIncome).HasPrecision(18, 2);
        builder.Property(p => p.EligibleCaseTypeIds).HasColumnType("uuid[]");
        builder.Property(p => p.EligiblePriorityIds).HasColumnType("uuid[]");

        builder.HasOne<Fund>().WithMany().HasForeignKey(p => p.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.FundId).IsUnique().HasFilter("\"IsDefault\" AND \"Status\" <> 4").HasDatabaseName("UX_Programs_DefaultPerFund");
        builder.HasIndex(p => p.Status);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class ProgramItemConfiguration : IEntityTypeConfiguration<ProgramItem>
{
    public void Configure(EntityTypeBuilder<ProgramItem> builder)
    {
        builder.ToTable("ProgramItems", t => t.HasCheckConstraint("CK_ProgramItems_Price", "\"Price\" IS NULL OR \"Price\" > 0"));
        builder.ConfigureEntityConventions();
        builder.Property(i => i.Price).HasPrecision(18, 6);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(i => i.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.ProgramId, i.ItemId }).IsUnique().HasFilter("\"IsActive\"").HasDatabaseName("UX_ProgramItems_Live");
    }
}

internal sealed class ProgramSponsorConfiguration : IEntityTypeConfiguration<ProgramSponsor>
{
    public void Configure(EntityTypeBuilder<ProgramSponsor> builder)
    {
        builder.ToTable("ProgramSponsors", t =>
        {
            t.HasCheckConstraint("CK_ProgramSponsors_Amount", "\"MonthlyAmount\" > 0");
            t.HasCheckConstraint("CK_ProgramSponsors_Kind", "\"Kind\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_ProgramSponsors_Status", "\"Status\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_ProgramSponsors_Months",
                "EXTRACT(DAY FROM \"StartMonth\") = 1 AND (\"EndMonth\" IS NULL OR (EXTRACT(DAY FROM \"EndMonth\") = 1 AND \"EndMonth\" >= \"StartMonth\"))");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(s => s.IsLinked);
        builder.Property(s => s.MonthlyAmount).HasPrecision(18, 2);
        builder.Property(s => s.Kind).HasConversion<byte>();
        builder.Property(s => s.Status).HasConversion<byte>();
        builder.Property(s => s.Notes).HasMaxLength(SupportProgram.TextMax);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(s => s.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(s => s.SponsorshipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => s.SponsorshipId).IsUnique().HasFilter("\"SponsorshipId\" IS NOT NULL").HasDatabaseName("UX_ProgramSponsors_Sponsorship");
        builder.HasIndex(s => new { s.ProgramId, s.SponsorSupplierId });
        builder.HasIndex(s => s.SponsorSupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class ProgramEnrollmentConfiguration : IEntityTypeConfiguration<ProgramEnrollment>
{
    public void Configure(EntityTypeBuilder<ProgramEnrollment> builder)
    {
        builder.ToTable("ProgramEnrollments", t =>
        {
            t.HasCheckConstraint("CK_ProgramEnrollments_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_ProgramEnrollments_Exit",
                "(\"Status\" = 4) = (\"ExitedOn\" IS NOT NULL) AND (\"ExitSettlement\" IS NULL OR \"ExitSettlement\" BETWEEN 1 AND 2)");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(e => e.IsLive);
        builder.Property(e => e.Status).HasConversion<byte>();
        builder.Property(e => e.ExitSettlement).HasConversion<byte?>();
        builder.Property(e => e.ExitReason).HasMaxLength(500);
        builder.Property(e => e.Notes).HasMaxLength(SupportProgram.TextMax);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(e => e.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sponsorship>().WithMany().HasForeignKey(e => e.SponsorshipId).OnDelete(DeleteBehavior.Restrict);

        // A live enrollment per (program, family, person); a whole-family enrollment has a null person (NULLS NOT DISTINCT).
        // A linked (sponsorship-backed) enrollment is exempt: one family may hold several monthly sponsorships.
        builder.HasIndex(e => new { e.ProgramId, e.FamilyId, e.BeneficiaryId }).IsUnique().AreNullsDistinct(false)
            .HasFilter("\"Status\" <> 4 AND \"SponsorshipId\" IS NULL").HasDatabaseName("UX_ProgramEnrollments_Live");
        builder.HasIndex(e => e.SponsorshipId).IsUnique().HasFilter("\"SponsorshipId\" IS NOT NULL").HasDatabaseName("UX_ProgramEnrollments_Sponsorship");
        builder.HasIndex(e => e.FamilyId);
        builder.HasIndex(e => new { e.ProgramId, e.Status });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class EnrollmentShareConfiguration : IEntityTypeConfiguration<EnrollmentShare>
{
    public void Configure(EntityTypeBuilder<EnrollmentShare> builder)
    {
        builder.ToTable("EnrollmentShares", t => t.HasCheckConstraint("CK_EnrollmentShares_Percent", "\"Percent\" > 0 AND \"Percent\" <= 100"));
        builder.ConfigureEntityConventions();
        builder.Property(s => s.Percent).HasPrecision(5, 2);
        builder.HasOne<ProgramEnrollment>().WithMany().HasForeignKey(s => s.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramSponsor>().WithMany().HasForeignKey(s => s.ProgramSponsorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.EnrollmentId, s.ProgramSponsorId }).IsUnique().HasFilter("\"IsActive\"").HasDatabaseName("UX_EnrollmentShares_Live");
        builder.HasIndex(s => s.ProgramSponsorId);
    }
}

/// <summary>Insert-only (the migration adds the triggers and the REVOKE) - no <c>xmin</c>.</summary>
internal sealed class ProgramEventConfiguration : IEntityTypeConfiguration<ProgramEvent>
{
    public void Configure(EntityTypeBuilder<ProgramEvent> builder)
    {
        builder.ToTable("ProgramEvents", t => t.HasCheckConstraint("CK_ProgramEvents_Kind", "\"Kind\" BETWEEN 1 AND 31"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasConversion<byte>();
        builder.Property(e => e.Note).HasMaxLength(ProgramEvent.NoteMax);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(e => e.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProgramId, e.AtUtc });
    }
}

/// <summary>SE-2: a support entry. The kind decides which of amount / item + quantity is set (the domain rule, again as a
/// CHECK). NeedLineId is a bare Guid into ben.</summary>
internal sealed class SupportEntryConfiguration : IEntityTypeConfiguration<SupportEntry>
{
    public void Configure(EntityTypeBuilder<SupportEntry> builder)
    {
        builder.ToTable("SupportEntries", t =>
        {
            t.HasCheckConstraint("CK_SupportEntries_Kind",
                "(\"Kind\" = 1 AND \"Amount\" > 0 AND \"ProgramItemId\" IS NULL AND \"Quantity\" IS NULL) OR "
                + "(\"Kind\" = 2 AND \"Amount\" IS NULL AND \"ProgramItemId\" IS NOT NULL AND \"Quantity\" > 0)");
            t.HasCheckConstraint("CK_SupportEntries_Frequency", "\"Frequency\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_SupportEntries_Status", "\"Status\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_SupportEntries_Dates",
                "\"EndDate\" IS NULL OR (\"EndDate\" >= \"StartDate\" AND (\"Frequency\" <> 1 OR \"Status\" = 3))");
        });
        builder.ConfigureEntityConventions();
        builder.Property(e => e.Kind).HasConversion<byte>();
        builder.Property(e => e.Frequency).HasConversion<byte>();
        builder.Property(e => e.Status).HasConversion<byte>();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.Quantity).HasPrecision(18, 3);
        builder.Property(e => e.Notes).HasMaxLength(SupportProgram.TextMax);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(e => e.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramEnrollment>().WithMany().HasForeignKey(e => e.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramItem>().WithMany().HasForeignKey(e => e.ProgramItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ProgramId, e.Status });
        builder.HasIndex(e => e.EnrollmentId);
        builder.HasIndex(e => e.NeedLineId).HasFilter("\"NeedLineId\" IS NOT NULL");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}


/// <summary>SE-3: an order. FundId is a copy of the program's fund (fund scope reads it directly).</summary>
internal sealed class ProgramOrderConfiguration : IEntityTypeConfiguration<ProgramOrder>
{
    public void Configure(EntityTypeBuilder<ProgramOrder> builder)
    {
        builder.ToTable("ProgramOrders", t =>
        {
            t.HasCheckConstraint("CK_ProgramOrders_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_ProgramOrders_Kind", "\"Kind\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_ProgramOrders_Emergency", "NOT \"IsEmergency\" OR \"Reason\" IS NOT NULL");
            t.HasCheckConstraint("CK_ProgramOrders_Maker", "\"ApprovedBy\" IS NULL OR \"ApprovedBy\" <> \"PreparedBy\"");
        });
        builder.ConfigureEntityConventions();
        builder.Ignore(o => o.IsOpen);
        builder.Property(o => o.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(o => o.Number).IsUnique();
        builder.Property(o => o.Kind).HasConversion<byte>();
        builder.Property(o => o.Status).HasConversion<byte>();
        builder.Property(o => o.Reason).HasMaxLength(500);
        builder.Property(o => o.CancelReason).HasMaxLength(500);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(o => o.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Fund>().WithMany().HasForeignKey(o => o.FundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.ProgramId, o.Status });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>SE-3: an order line. One active line per (entry, due date): the backstop against ordering an occurrence twice.
/// FamilyId / BeneficiaryId / NeedLineId / ItemId / WarehouseId are bare Guids into ben / inv.</summary>
internal sealed class ProgramOrderLineConfiguration : IEntityTypeConfiguration<ProgramOrderLine>
{
    public void Configure(EntityTypeBuilder<ProgramOrderLine> builder)
    {
        builder.ToTable("ProgramOrderLines", t =>
        {
            t.HasCheckConstraint("CK_ProgramOrderLines_Kind",
                "(\"Kind\" = 1 AND \"Amount\" > 0 AND \"ProgramItemId\" IS NULL AND \"Funding\" BETWEEN 1 AND 3) OR "
                + "(\"Kind\" = 2 AND \"Amount\" IS NULL AND \"ProgramItemId\" IS NOT NULL AND \"Quantity\" > 0 AND \"Funding\" = 4)");
            t.HasCheckConstraint("CK_ProgramOrderLines_Occurrence", "(\"SupportEntryId\" IS NULL) = (\"DueDate\" IS NULL)");
            t.HasCheckConstraint("CK_ProgramOrderLines_Delivery",
                "\"Delivery\" BETWEEN 1 AND 3 AND (\"Delivery\" <> 2 OR \"ProofPath\" IS NOT NULL) AND (\"Delivery\" <> 3 OR \"DeliveryNote\" IS NOT NULL)");
            t.HasCheckConstraint("CK_ProgramOrderLines_Money", "\"Value\" >= 0 AND \"PoolPart\" >= 0 AND \"DebtAmount\" >= 0");
        });
        builder.ConfigureEntityConventions();
        builder.Property(l => l.Kind).HasConversion<byte>();
        builder.Property(l => l.Funding).HasConversion<byte>();
        builder.Property(l => l.Delivery).HasConversion<byte>();
        builder.Property(l => l.Amount).HasPrecision(18, 2);
        builder.Property(l => l.Quantity).HasPrecision(18, 3);
        builder.Property(l => l.UnitValue).HasPrecision(18, 6);
        builder.Property(l => l.Value).HasPrecision(18, 2);
        builder.Property(l => l.PoolPart).HasPrecision(18, 2);
        builder.Property(l => l.DebtAmount).HasPrecision(18, 2);
        builder.Property(l => l.DeliveryNote).HasMaxLength(ProgramOrderLine.NoteMax);
        builder.Property(l => l.ProofPath).HasMaxLength(500);
        builder.Property(l => l.ProofFileName).HasMaxLength(255);
        builder.Property(l => l.ProofContentType).HasMaxLength(100);
        builder.HasOne<ProgramOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(l => l.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramEnrollment>().WithMany().HasForeignKey(l => l.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportEntry>().WithMany().HasForeignKey(l => l.SupportEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramItem>().WithMany().HasForeignKey(l => l.ProgramItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.SupportEntryId, l.DueDate }).IsUnique()
            .HasFilter("\"IsActive\" AND \"SupportEntryId\" IS NOT NULL").HasDatabaseName("UX_ProgramOrderLines_Occurrence");
        builder.HasIndex(l => l.OrderId);
        builder.HasIndex(l => new { l.ProgramId, l.IsActive });
        builder.HasIndex(l => l.FamilyId);
        builder.HasIndex(l => l.IssueGroupId).HasFilter("\"IssueGroupId\" IS NOT NULL");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class ProgramOrderChargeConfiguration : IEntityTypeConfiguration<ProgramOrderCharge>
{
    public void Configure(EntityTypeBuilder<ProgramOrderCharge> builder)
    {
        builder.ToTable("ProgramOrderCharges", t =>
            t.HasCheckConstraint("CK_ProgramOrderCharges_Amount", "\"Amount\" > 0 AND \"DebtAmount\" >= 0 AND \"DebtAmount\" <= \"Amount\""));
        builder.ConfigureEntityConventions();
        builder.Property(c => c.Amount).HasPrecision(18, 2);
        builder.Property(c => c.DebtAmount).HasPrecision(18, 2);
        builder.HasOne<ProgramOrderLine>().WithMany().HasForeignKey(c => c.LineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(c => c.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramSponsor>().WithMany().HasForeignKey(c => c.ProgramSponsorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.LineId);
        builder.HasIndex(c => new { c.ProgramId, c.SponsorSupplierId });
    }
}

internal sealed class ProgramGoodsContributionConfiguration : IEntityTypeConfiguration<ProgramGoodsContribution>
{
    public void Configure(EntityTypeBuilder<ProgramGoodsContribution> builder)
    {
        builder.ToTable("ProgramGoodsContributions", t =>
            t.HasCheckConstraint("CK_ProgramGoodsContributions_Amounts", "\"Quantity\" > 0 AND \"UnitValue\" > 0 AND \"Value\" >= 0"));
        builder.ConfigureEntityConventions();
        builder.Property(c => c.Quantity).HasPrecision(18, 3);
        builder.Property(c => c.UnitValue).HasPrecision(18, 6);
        builder.Property(c => c.Value).HasPrecision(18, 2);
        builder.Property(c => c.Notes).HasMaxLength(500);
        builder.HasOne<SupportProgram>().WithMany().HasForeignKey(c => c.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProgramItem>().WithMany().HasForeignKey(c => c.ProgramItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.ProgramId, c.SponsorSupplierId });
    }
}
