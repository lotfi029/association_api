using BuildingBlocks;
using Inventory.Domain.Lookups;
using Inventory.Domain.Receiving;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class StockReceiptConfiguration : IEntityTypeConfiguration<StockReceipt>
{
    public void Configure(EntityTypeBuilder<StockReceipt> builder)
    {
        builder.ToTable("StockReceipts");
        builder.ConfigureEntityConventions();

        builder.Property(r => r.ReceiptNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.ReceiptNumber).IsUnique();

        builder.Property(r => r.ReferenceNumber).HasMaxLength(100);
        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.CancelReason).HasMaxLength(500);
        builder.Property(r => r.Notes).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ContributionKind>().WithMany().HasForeignKey(r => r.ContributionKindId).OnDelete(DeleteBehavior.Restrict);

        // ReceivedByEmployeeId/CancelledByEmployeeId are bare Guids, no FK to Hr - FR-INT-INV-001.
        // split-sup-ben Phase 3/D-SPL-6: SupplierId is now the same shape - a bare Guid, no FK -
        // Supplier lives in its own `sup` schema; existence is checked via ISupplierDirectory.
        // The SPLITSUP migration drops the FK this configuration used to declare
        // (`FK_StockReceipts_Suppliers_SupplierId`). The FK-convention index
        // (`IX_StockReceipts_SupplierId`) is kept explicitly - ApplySupplierFilter/the
        // supplier-history report still query this column.
        builder.HasIndex(r => r.SupplierId);

        // KS-A2 (P9): the purchase order this receipt delivers against.
        builder.HasOne<Inventory.Domain.Purchasing.PurchaseOrder>().WithMany().HasForeignKey(r => r.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.PurchaseOrderId);

        // SE-A1 (N4): bare Guid into kit.Seasons - no FK across schemas.
        builder.HasIndex(r => r.SeasonId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
