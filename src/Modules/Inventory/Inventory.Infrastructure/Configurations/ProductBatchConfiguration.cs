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

        // INV-FIX-2/D1: split into two partial indexes, one per batch kind, rather than one
        // index widened to cover both - a single (ProductId, BatchNumber, SupplierId, UnitValue)
        // index would let the SAME tracked batch number exist twice for one product whenever the
        // supplier or unit value differed, which is exactly the uniqueness a real physical batch
        // number is supposed to guarantee. A tracked batch (BatchNumber <> "(none)") is unique by
        // (ProductId, BatchNumber) alone, unchanged from before; an implicit batch
        // (BatchNumber = "(none)") is unique by (ProductId, SupplierId, UnitValue) instead -
        // ADR-INV-003's own guarantee, now attributable per donor/value rather than one batch per
        // product.
        builder.HasIndex(b => new { b.ProductId, b.BatchNumber }, "UX_ProductBatches_Tracked")
            .IsUnique()
            .HasFilter("\"IsActive\" AND \"BatchNumber\" <> '(none)'");

        builder.HasIndex(b => new { b.ProductId, b.SupplierId, b.UnitValue }, "UX_ProductBatches_Implicit")
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("\"IsActive\" AND \"BatchNumber\" = '(none)'");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
