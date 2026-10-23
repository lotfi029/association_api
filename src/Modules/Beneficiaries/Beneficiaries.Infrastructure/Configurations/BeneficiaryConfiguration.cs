using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

/// <summary>The family (FAM-A1: the same table and id; see <see cref="Beneficiary"/>). The two national-id indexes this
/// table had (<c>UX_Beneficiaries_NationalId</c>, <c>IX_Beneficiaries_NationalId_Search</c>, created by Inventory's
/// <c>InitialInv</c>) were dropped by <c>FamiliesV1</c> with the column itself - the national id is the head member's now,
/// unique across every member (<c>UX_FamilyMembers_NationalId</c>).</summary>
internal sealed class BeneficiaryConfiguration : IEntityTypeConfiguration<Beneficiary>
{
    public void Configure(EntityTypeBuilder<Beneficiary> builder)
    {
        builder.ToTable("Beneficiaries");
        builder.ConfigureEntityConventions();

        builder.Property(b => b.BeneficiaryNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(b => b.BeneficiaryNumber).IsUnique().HasDatabaseName("UX_Beneficiaries_Number");

        builder.Property(b => b.FullNameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(b => b.Phone).HasMaxLength(30);
        builder.Property(b => b.Address).HasMaxLength(300);
        builder.Property(b => b.Notes).HasMaxLength(500);

        builder.HasOne<SocialStatus>().WithMany().HasForeignKey(b => b.SocialStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BeneficiaryPriority>().WithMany().HasForeignKey(b => b.PriorityId).OnDelete(DeleteBehavior.Restrict);

        // FAM-A1: the family's income (O2) and the merge pointer (plan §4.5, a self-FK).
        builder.Property(b => b.MonthlyIncome).HasPrecision(12, 2);
        builder.Property(b => b.IncomeSources).HasMaxLength(Beneficiary.IncomeSourcesMax);
        builder.ToTable(t => t.HasCheckConstraint("CK_Beneficiaries_MonthlyIncome", "\"MonthlyIncome\" IS NULL OR \"MonthlyIncome\" >= 0"));
        builder.HasOne<IncomeStatus>().WithMany().HasForeignKey(b => b.IncomeStatusId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(b => b.MergedIntoId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
