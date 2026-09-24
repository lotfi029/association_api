using BuildingBlocks;
using Inventory.Domain.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class ContributionKindConfiguration : IEntityTypeConfiguration<ContributionKind>
{
    public void Configure(EntityTypeBuilder<ContributionKind> builder)
    {
        builder.ToTable("ContributionKinds");
        builder.ConfigureEntityConventions();

        builder.Property(c => c.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(c => c.NameEn).HasMaxLength(150);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
