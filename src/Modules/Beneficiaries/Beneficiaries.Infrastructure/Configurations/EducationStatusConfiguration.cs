using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

internal sealed class EducationStatusConfiguration : IEntityTypeConfiguration<EducationStatus>
{
    public void Configure(EntityTypeBuilder<EducationStatus> builder)
    {
        builder.ToTable("EducationStatuses");
        builder.ConfigureEntityConventions();

        builder.Property(s => s.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
