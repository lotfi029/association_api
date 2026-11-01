using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

internal sealed class HealthStatusConfiguration : IEntityTypeConfiguration<HealthStatus>
{
    public void Configure(EntityTypeBuilder<HealthStatus> builder)
    {
        builder.ToTable("HealthStatuses");
        builder.ConfigureEntityConventions();

        builder.Property(s => s.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
