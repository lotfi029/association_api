using Inventory.Domain.Batches;
using Inventory.Domain.Products;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>The live on-hand quantity row (design doc §7, BR-INV-005). No
/// <c>ConfigureEntityConventions</c> - not a <c>SharedKernel.Entity</c>, matching WBF's own
/// shape. <c>CHECK (Quantity &gt;= 0)</c> is the third of three backstops (N1's own migration);
/// the first two - the validating read and the conditional decrement statement - are N4's
/// job.</summary>
internal sealed class StockConfiguration : IEntityTypeConfiguration<Inventory.Domain.Stock.Stock>
{
    public void Configure(EntityTypeBuilder<Inventory.Domain.Stock.Stock> builder)
    {
        builder.ToTable("Stock", t => t.HasCheckConstraint("CK_Stock_Quantity", "\"Quantity\" >= 0"));
        builder.HasKey(s => new { s.ProductId, s.WarehouseId, s.BatchId });

        builder.Property(s => s.Quantity).HasPrecision(18, 3);

        builder.HasOne<Product>().WithMany().HasForeignKey(s => s.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(s => s.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(s => s.BatchId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => s.BatchId);
        builder.HasIndex(s => s.WarehouseId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
