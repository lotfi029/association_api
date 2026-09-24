using BuildingBlocks;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        // FR-ADJ-002: the "Other" reason requires free text - enforced here (Reason = 7 is
        // AdjustmentReason.Other) as well as at construction, matching the source's own
        // CK_Adj_OtherText.
        builder.ToTable("StockAdjustments", t => t.HasCheckConstraint(
            "CK_Adjustments_OtherRequiresText", "\"Reason\" <> 7 OR \"ReasonText\" IS NOT NULL"));
        builder.ConfigureEntityConventions();

        builder.Property(a => a.AdjustmentNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => a.AdjustmentNumber).IsUnique();

        builder.Property(a => a.Status).HasConversion<byte>();
        builder.Property(a => a.Reason).HasConversion<byte>();
        builder.Property(a => a.ReasonText).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(a => a.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        // CreatedByEmployeeId/ConfirmedByEmployeeId are bare Guids, no FK to Hr - FR-INT-INV-001.

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
