using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>FC A1: the family, table <c>Families</c> (renamed from <c>Beneficiaries</c> by <c>FamilyRenameV1</c>; same rows
/// and ids). <c>IsActive</c> is a STORED GENERATED column (<c>"Status" &lt;&gt; 4</c>, RUN-STATE D-3): EF reads it and never
/// writes it; <c>Status</c> is the stored state (<c>CK_Families_Status</c> 1..4).</summary>
internal sealed class FamilyConfiguration : IEntityTypeConfiguration<Family>
{
    public void Configure(EntityTypeBuilder<Family> builder)
    {
        builder.ToTable("Families", t =>
        {
            t.HasCheckConstraint("CK_Families_MonthlyIncome", "\"MonthlyIncome\" IS NULL OR \"MonthlyIncome\" >= 0");
            t.HasCheckConstraint("CK_Families_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_Families_AddressChain", "(\"CenterId\" IS NULL OR \"GovernorateId\" IS NOT NULL) AND (\"VillageId\" IS NULL OR \"CenterId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_Families_Totals", "\"TotalIncome\" >= 0 AND \"TotalExpenses\" >= 0");
            t.HasCheckConstraint("CK_Families_HouseholdSize", "\"DeclaredHouseholdSize\" IS NULL OR \"DeclaredHouseholdSize\" BETWEEN 1 AND 50");
        });
        builder.ConfigureEntityConventions();

        builder.Property(f => f.FamilyNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(f => f.FamilyNumber, "UX_Families_Number").IsUnique();

        builder.Property(f => f.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(f => f.Phone).HasMaxLength(30);
        builder.Property(f => f.Address).HasMaxLength(300);
        builder.Property(f => f.Notes).HasMaxLength(1000); // FC-FIX-2: schema v5 length

        builder.HasOne<BeneficiaryPriority>().WithMany().HasForeignKey(f => f.PriorityId).OnDelete(DeleteBehavior.Restrict);

        // FAM-A1: the family's income (O2) and the merge pointer (plan §4.5, a self-FK).
        builder.Property(f => f.MonthlyIncome).HasPrecision(12, 2);
        builder.Property(f => f.IncomeSources).HasMaxLength(Family.IncomeSourcesMax);
        builder.HasOne<IncomeStatus>().WithMany().HasForeignKey(f => f.IncomeStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Family>().WithMany().HasForeignKey(f => f.MergedIntoId).OnDelete(DeleteBehavior.Restrict);

        // FC A1: the family state.
        builder.Property(f => f.Status).HasConversion<byte>().HasDefaultValue(FamilyStatus.Active).HasSentinel((FamilyStatus)0);
        builder.Property(f => f.StatusReason).HasMaxLength(Family.StatusReasonMax);
        builder.HasIndex(f => f.Status, "IX_Families_Status");
        PropertyBuilder<bool> isActive = builder.Property(f => f.IsActive).HasComputedColumnSql("\"Status\" <> 4", stored: true);
        isActive.Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        isActive.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);

        // FC A2: the address chain, the flags, the stored totals.
        builder.HasOne<Governorate>().WithMany().HasForeignKey(f => f.GovernorateId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Center>().WithMany().HasForeignKey(f => f.CenterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Village>().WithMany().HasForeignKey(f => f.VillageId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(f => f.GovernorateId, "IX_Families_GovernorateId");
        builder.HasIndex(f => f.CenterId, "IX_Families_CenterId");
        builder.HasIndex(f => f.VillageId, "IX_Families_VillageId");
        builder.Property(f => f.TotalIncome).HasPrecision(12, 2);
        builder.Property(f => f.TotalExpenses).HasPrecision(12, 2);
        builder.Property(f => f.NetIncome).HasPrecision(12, 2);
        builder.Property(f => f.IncomePerCapita).HasPrecision(12, 2);
        builder.Property(f => f.OpenNeedsOneTimeCost).HasPrecision(12, 2);
        builder.Property(f => f.OpenNeedsMonthlyCost).HasPrecision(12, 2);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
