using BuildingBlocks;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class KitchenReturnReceiptConfiguration : IEntityTypeConfiguration<KitchenReturnReceipt>
{
    public void Configure(EntityTypeBuilder<KitchenReturnReceipt> builder)
    {
        builder.ToTable("KitchenReturnReceipts");
        builder.ConfigureEntityConventions();

        builder.Property(r => r.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.Number).IsUnique();

        builder.Property(r => r.SourceReturnNumber).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.DiscrepancyReason).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        // K6b/D-KIT-18: one KitchenReturnReceipt per (SourceReturnId, WarehouseId) - the event
        // handler creates one per warehouse a kitchen's own return touches. The idempotency
        // backstop for a possible re-delivery, alongside the shared inbox's own dedupe.
        builder.HasIndex(r => new { r.SourceReturnId, r.WarehouseId }).IsUnique();

        // KitchenId is a bare Guid - no FK, FR-INT-INV-001's own cross-module rule.
        builder.HasIndex(r => r.KitchenId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
