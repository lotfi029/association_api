using BuildingBlocks;
using Inventory.Domain.Products;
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
        builder.ToTable("PurchaseOrders");
        builder.ConfigureEntityConventions();

        builder.Property(p => p.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.Number).IsUnique();

        builder.Property(p => p.Status).HasConversion<byte>();
        builder.Property(p => p.Source).HasConversion<byte>();
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.Property(p => p.CancelReason).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(p => p.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.SupplierId);
        builder.HasIndex(p => p.SourceKitchenId);
        builder.HasIndex(p => p.SeasonId);
        builder.HasIndex(p => p.SourceProductionOrderId);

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
        builder.Property(l => l.Notes).HasMaxLength(500);

        builder.HasOne<PurchaseOrder>().WithMany().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.PurchaseOrderId, l.ProductId }).IsUnique();

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
