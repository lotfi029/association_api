using Inventory.Domain.Items;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>INV3 (ERD §3): ItemReorderLevels (was ProductStockLevels).</summary>
internal sealed class ItemReorderLevelConfiguration : IEntityTypeConfiguration<ItemReorderLevel>
{
    public void Configure(EntityTypeBuilder<ItemReorderLevel> builder)
    {
        builder.ToTable("ItemReorderLevels", t => t.HasCheckConstraint("CK_ItemReorderLevels_MinQty", "\"MinQty\" >= 0"));
        builder.HasKey(l => new { l.ItemId, l.WarehouseId });

        builder.Property(l => l.MinQty).HasPrecision(18, 3);

        builder.HasOne<Item>().WithMany().HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(l => l.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.WarehouseId);
        builder.Ignore(l => l.ProductId); // INV3-P2 shims - removed in P3
        builder.Ignore(l => l.MinimumQuantity);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
