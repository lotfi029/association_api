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
        builder.Property(k => k.NameEn).HasMaxLength(150);
        builder.Property(k => k.Location).HasMaxLength(300);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
