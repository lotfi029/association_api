using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.Lookups;
using Inventory.Domain.Products;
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
        // UOM: a batch's quantities are in one unit; a balance is per (product, unit) through it.
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(b => b.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
        // INV2-S5: SourceReceiptId keeps the old receipt id (its row lives in inv_legacy); no foreign key any more.
        builder.HasIndex(b => b.SourceReceiptId);

        // INV2 §2.1: the receipt entry that created the batch (S5 backfills it from SourceReceiptId - same ids, D5).
        builder.HasOne<Inventory.Domain.StockEntries.StockEntry>().WithMany().HasForeignKey(b => b.SourceEntryId).OnDelete(DeleteBehavior.Restrict);

        // split-sup-ben Phase 3/D-SPL-6: NO HasOne<Supplier>() here anymore - Supplier now lives
        // in its own `sup` schema, and D-SPL-6 forbids a foreign key between schemas. SupplierId
        // stays a bare, nullable Guid (ADR-INV-003's own implicit-batch shape, unchanged) - the
        // SPLITSUP migration drops the FK this configuration used to declare
        // (`FK_ProductBatches_Suppliers_SupplierId`). The FK-convention index EF created for that
        // FK (`IX_ProductBatches_SupplierId`) is kept explicitly - WarehouseScopeExtensions'
        // ApplySupplierFilter still queries this column - so SPLITSUP does not drop it too.
        builder.HasIndex(b => b.SupplierId);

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

        // UOM: the unit is part of the implicit key - one untracked product received in two units is two batches.
        builder.HasIndex(b => new { b.ProductId, b.SupplierId, b.UnitValue, b.UnitOfMeasureId }, "UX_ProductBatches_Implicit")
            .IsUnique()
            .AreNullsDistinct(false)
            .HasFilter("\"IsActive\" AND \"BatchNumber\" = '(none)'");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
