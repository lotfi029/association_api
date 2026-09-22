using Inventory.Domain.Products;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>No <c>ConfigureEntityConventions</c> - composite-key type, not a
/// <c>SharedKernel.Entity</c>, matching WBF's own shape.</summary>
internal sealed class ProductStockLevelConfiguration : IEntityTypeConfiguration<ProductStockLevel>
{
    public void Configure(EntityTypeBuilder<ProductStockLevel> builder)
    {
        builder.ToTable("ProductStockLevels");
        builder.HasKey(l => new { l.ProductId, l.WarehouseId });

        builder.Property(l => l.MinimumQuantity).HasPrecision(18, 3);

        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(l => l.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => l.WarehouseId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
