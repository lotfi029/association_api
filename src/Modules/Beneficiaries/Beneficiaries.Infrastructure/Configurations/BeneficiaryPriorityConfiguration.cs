using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

internal sealed class BeneficiaryPriorityConfiguration : IEntityTypeConfiguration<BeneficiaryPriority>
{
    public void Configure(EntityTypeBuilder<BeneficiaryPriority> builder)
    {
        builder.ToTable("BeneficiaryPriorities");
        builder.ConfigureEntityConventions();

        builder.Property(p => p.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(p => p.ColorToken).HasMaxLength(BeneficiaryPriority.MaxColorTokenLength).IsRequired();
        builder.HasIndex(p => p.Rank).IsUnique().HasDatabaseName("UX_BeneficiaryPriorities_Rank");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
