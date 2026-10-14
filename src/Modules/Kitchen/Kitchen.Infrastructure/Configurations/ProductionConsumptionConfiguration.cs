using BuildingBlocks;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class ProductionConsumptionConfiguration : IEntityTypeConfiguration<ProductionConsumption>
{
    public void Configure(EntityTypeBuilder<ProductionConsumption> builder)
    {
        builder.ToTable("ProductionConsumption");
        builder.ConfigureEntityConventions();

        builder.Property(c => c.Quantity).HasPrecision(18, 3);
        builder.Property(c => c.UnitValue).HasPrecision(18, 4);
        builder.Property(c => c.EstimatedUnitValue).HasPrecision(18, 4);
        builder.Property(c => c.EstimateSource).HasConversion<byte?>();
        builder.Property(c => c.ChargeToOverhead).HasDefaultValue(false); // KX (X-D19): false on every pre-KX row

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(c => c.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.OrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>FIX-2 (B2): one order's share of one product of a purchase order - unique per (order, PO, product);
/// <c>PurchaseOrderId</c> is a bare Guid into <c>inv.PurchaseOrders</c> (no cross-schema FK).</summary>
internal sealed class ProductionOrderPurchaseShareConfiguration : IEntityTypeConfiguration<ProductionOrderPurchaseShare>
{
    public void Configure(EntityTypeBuilder<ProductionOrderPurchaseShare> builder)
    {
        builder.ToTable("ProductionOrderPurchaseShares", t => t.HasCheckConstraint("CK_ProductionOrderPurchaseShares_MissingQty", "\"MissingQty\" >= 0"));
        builder.ConfigureEntityConventions();
        builder.Property(s => s.MissingQty).HasPrecision(18, 3);
        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(s => s.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.ProductionOrderId, s.PurchaseOrderId, s.ProductId }).IsUnique();
        builder.HasIndex(s => s.PurchaseOrderId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
