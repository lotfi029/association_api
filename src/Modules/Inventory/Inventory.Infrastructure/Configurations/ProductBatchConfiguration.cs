using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.Products;
using Inventory.Domain.Receiving;
using Inventory.Domain.Suppliers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class ProductBatchConfiguration : IEntityTypeConfiguration<ProductBatch>
{
    public void Configure(EntityTypeBuilder<ProductBatch> builder)
    {
        builder.ToTable("ProductBatches");
        builder.ConfigureEntityConventions();

        builder.Property(b => b.BatchNumber).HasMaxLength(50).IsRequired();
        builder.Property(b => b.UnitValue).HasPrecision(18, 2);

        builder.HasOne<Product>().WithMany().HasForeignKey(b => b.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(b => b.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockReceipt>().WithMany().HasForeignKey(b => b.SourceReceiptId).OnDelete(DeleteBehavior.Restrict);

        // ADR-INV-003's implicit batch relies on this: (ProductId, BatchNumber) is unique while
        // active, so "(none)" can never collide for the same product.
        builder.HasIndex(b => new { b.ProductId, b.BatchNumber }).IsUnique().HasFilter("\"IsActive\"");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
