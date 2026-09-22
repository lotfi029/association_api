using BuildingBlocks;
using Inventory.Domain.Lookups;
using Inventory.Domain.Receiving;
using Inventory.Domain.Suppliers;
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

        builder.HasOne<Supplier>().WithMany().HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ContributionKind>().WithMany().HasForeignKey(r => r.ContributionKindId).OnDelete(DeleteBehavior.Restrict);

        // ReceivedByEmployeeId/CancelledByEmployeeId are bare Guids, no FK to Hr - FR-INT-INV-001.

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
