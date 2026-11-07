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
        builder.Property(w => w.WarehouseType).HasConversion<byte>();
        builder.Property(w => w.Address).HasMaxLength(300);
        builder.Property(w => w.Notes).HasMaxLength(500);

        // KS-A1 (S1): a kitchen store's kitchen - a bare Guid (the kitchen lives in `kit`, no
        // cross-schema FK, D-SPL-6), existence checked through IKitchenDirectory.
        builder.HasIndex(w => w.KitchenId);

        // INV2 D2: two-step transfers into this warehouse; existing rows default to one step.
        builder.Property(w => w.RequireReceiving).HasDefaultValue(false);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
