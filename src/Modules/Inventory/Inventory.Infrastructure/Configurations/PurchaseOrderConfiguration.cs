using BuildingBlocks;
using Inventory.Domain.Items;
using Inventory.Domain.Purchasing;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>KS-A2 (P7): `inv.PurchaseOrders`. The source kitchen / production order / plan / meal and the
/// supplier are bare Guids (other modules' ids, no cross-schema FK - D-SPL-6).</summary>
internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        // PO-6S: six statuses only (the BRD list); KitchenApproved = 7 is gone.
        builder.ToTable("PurchaseOrders", t => t.HasCheckConstraint("CK_PurchaseOrders_Status", "\"Status\" BETWEEN 1 AND 6"));
        builder.ConfigureEntityConventions();

        builder.Property(p => p.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.Number).IsUnique();

        builder.Property(p => p.Status).HasConversion<byte>();
        builder.Property(p => p.Source).HasConversion<byte>();
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property(p => p.CancelReason).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(p => p.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.SupplierId);
        builder.HasIndex(p => p.FundId);
        // INV3 (D10, ERD §6): the kitchen-sourced columns became an external reference.
        builder.Property(p => p.ExternalRefType).HasMaxLength(50);
        builder.Property(p => p.ExternalRefNumber).HasMaxLength(50);
        builder.Ignore(p => p.KitchenLineId); // KV2-K6: computed from the external reference
        builder.Ignore(p => p.KitchenRequestId); // KD-2: computed from the external reference
        builder.HasIndex(p => new { p.ExternalRefType, p.ExternalRefId });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>KS-A2 (P7): `inv.PurchaseOrderLines` - one row per product per PO (unique), quantity &gt; 0,
/// received ≥ 0.</summary>
internal sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        builder.ToTable("PurchaseOrderLines", t =>
        {
            t.HasCheckConstraint("CK_PurchaseOrderLines_Quantity", "\"Quantity\" > 0");
            t.HasCheckConstraint("CK_PurchaseOrderLines_ReceivedQuantity", "\"ReceivedQuantity\" >= 0");
        });
        builder.ConfigureEntityConventions();

        builder.Property(l => l.Quantity).HasPrecision(18, 3);
        builder.Property(l => l.ReceivedQuantity).HasPrecision(18, 3);
        builder.Property(l => l.EstimatedUnitCost).HasPrecision(18, 2);
        builder.Property(l => l.ProductId).HasColumnName("ItemId"); // INV3 (ERD §6)
        builder.Property(l => l.ConversionFactor).HasPrecision(28, 10);
        builder.ToTable(t => t.HasCheckConstraint("CK_PurchaseOrderLines_Factor", "\"ConversionFactor\" > 0"));
        builder.Property(l => l.Notes).HasMaxLength(500);

        builder.HasOne<PurchaseOrder>().WithMany().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Item>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Inventory.Domain.Lookups.UnitOfMeasure>().WithMany().HasForeignKey(l => l.UomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.PurchaseOrderId, l.ProductId, l.UomId }).IsUnique(); // ERD §6

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>NWF (03-schema): `inv.PurchaseOrderNeeds` - which needs a PO line buys for; one row per (line, need).</summary>
internal sealed class PurchaseOrderNeedConfiguration : IEntityTypeConfiguration<PurchaseOrderNeed>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderNeed> builder)
    {
        builder.ToTable("PurchaseOrderNeeds", t => t.HasCheckConstraint("CK_PurchaseOrderNeeds_Quantity", "\"Quantity\" > 0"));
        builder.ConfigureEntityConventions();
        builder.Property(n => n.Quantity).HasPrecision(18, 3);
        builder.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(n => n.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(n => new { n.PurchaseOrderLineId, n.NeedId }).IsUnique();
        builder.HasIndex(n => n.NeedId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
