using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

internal sealed class SocialStatusConfiguration : IEntityTypeConfiguration<SocialStatus>
{
    public void Configure(EntityTypeBuilder<SocialStatus> builder)
    {
        builder.ToTable("SocialStatuses");
        builder.ConfigureEntityConventions();

        builder.Property(s => s.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(s => s.NameEn).HasMaxLength(150);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
