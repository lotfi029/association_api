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

        // Production without kitchens (D7): exactly one hidden system kitchen store.
        builder.Property(w => w.IsKitchenStore).HasDefaultValue(false);
        builder.HasIndex(w => w.IsKitchenStore).IsUnique().HasFilter("\"IsKitchenStore\"").HasDatabaseName("UX_Warehouses_KitchenStore");

        // D12: every warehouse has a category.
        builder.HasOne<WarehouseCategory>().WithMany().HasForeignKey(w => w.CategoryId).OnDelete(DeleteBehavior.Restrict);

        // INV2 D2: two-step transfers into this warehouse; existing rows default to one step.
        builder.Property(w => w.RequireReceiving).HasDefaultValue(false);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>D12: `inv.WarehouseCategories`.</summary>
internal sealed class WarehouseCategoryConfiguration : IEntityTypeConfiguration<WarehouseCategory>
{
    public void Configure(EntityTypeBuilder<WarehouseCategory> builder)
    {
        builder.ToTable("WarehouseCategories");
        builder.ConfigureEntityConventions();

        builder.Property(c => c.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(c => c.Code).IsUnique();
        builder.Property(c => c.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(c => c.Notes).HasMaxLength(500);
        builder.Ignore(c => c.IsGeneral);

        // J (D-7): the deferrable unique constraint UX_SortOrder_WarehouseCategories is raw SQL in the migration.
        builder.HasIndex(c => c.SortOrder).HasDatabaseName("IX_WarehouseCategories_SortOrder");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
