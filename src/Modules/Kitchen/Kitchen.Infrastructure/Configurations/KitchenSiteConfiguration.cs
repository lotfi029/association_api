using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class KitchenSiteConfiguration : IEntityTypeConfiguration<KitchenSite>
{
    public void Configure(EntityTypeBuilder<KitchenSite> builder)
    {
        builder.ToTable("Kitchens");
        builder.ConfigureEntityConventions();

        builder.Property(k => k.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(k => k.Location).HasMaxLength(300);

        // KV2 (KC-5): the one kitchen store warehouse (a bare id in `inv`, no cross-schema FK).
        builder.HasIndex(k => k.StoreWarehouseId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
