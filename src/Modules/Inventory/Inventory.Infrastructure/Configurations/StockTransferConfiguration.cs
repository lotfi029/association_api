using BuildingBlocks;
using Inventory.Domain.Transfers;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> builder)
    {
        builder.ToTable("StockTransfers", t => t.HasCheckConstraint(
            "CK_Transfers_DifferentWarehouses", "\"SourceWarehouseId\" <> \"DestinationWarehouseId\""));
        builder.ConfigureEntityConventions();

        builder.Property(t => t.TransferNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(t => t.TransferNumber).IsUnique();

        builder.Property(t => t.Status).HasConversion<byte>();
        builder.Property(t => t.DiscrepancyReason).HasMaxLength(500);
        builder.Property(t => t.Notes).HasMaxLength(500);

        // Two FKs to the same table need distinct constraint names - EF derives them from the
        // navigation shape here (no navigation collection back on Warehouse), which is enough by
        // itself since the FK property names already differ.
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(t => t.SourceWarehouseId)
            .HasConstraintName("FK_Transfers_SourceWarehouse").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(t => t.DestinationWarehouseId)
            .HasConstraintName("FK_Transfers_DestinationWarehouse").OnDelete(DeleteBehavior.Restrict);

        // DispatchedByEmployeeId/ReceivedByEmployeeId are bare Guids, no FK to Hr - FR-INT-INV-001.

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
