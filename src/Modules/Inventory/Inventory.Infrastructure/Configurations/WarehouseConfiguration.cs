using BuildingBlocks;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.ToTable("Warehouses");
        builder.ConfigureEntityConventions();

        builder.Property(w => w.Code).HasMaxLength(50).IsRequired();
        builder.HasIndex(w => w.Code).IsUnique();

        builder.Property(w => w.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(w => w.NameEn).HasMaxLength(150);
        builder.Property(w => w.WarehouseType).HasConversion<byte>();
        builder.Property(w => w.Address).HasMaxLength(300);
        builder.Property(w => w.Notes).HasMaxLength(500);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
