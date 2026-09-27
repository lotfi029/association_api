using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>R4 (owner review): the partial unique index on <see cref="ProductionOrder.PlanLineId"/>
/// lets K9's "generate orders" regenerate exactly the line whose own order was cancelled - the
/// filter excludes <c>Status = 3</c> (<c>ProductionOrderStatus.Cancelled</c>'s own stored byte
/// value, <c>HasConversion&lt;byte&gt;</c>) so a cancelled order's <c>PlanLineId</c> becomes free
/// again for a fresh Draft to claim.</summary>
internal sealed class ProductionOrderConfiguration : IEntityTypeConfiguration<ProductionOrder>
{
    public void Configure(EntityTypeBuilder<ProductionOrder> builder)
    {
        builder.ToTable("ProductionOrders");
        builder.ConfigureEntityConventions();

        builder.Property(o => o.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(o => o.Number).IsUnique();

        builder.Property(o => o.Status).HasConversion<byte>();
        builder.Property(o => o.TotalCost).HasPrecision(18, 4);
        builder.Property(o => o.ValuedQty).HasPrecision(18, 3);
        builder.Property(o => o.UnvaluedQty).HasPrecision(18, 3);

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(o => o.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => o.KitchenId);

        builder.HasOne<Meal>().WithMany().HasForeignKey(o => o.MealId).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductionPlanLine>().WithMany().HasForeignKey(o => o.PlanLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => o.PlanLineId)
            .IsUnique()
            .HasDatabaseName("UX_ProductionOrders_PlanLineId_Live")
            .HasFilter("\"PlanLineId\" IS NOT NULL AND \"Status\" <> 3");

        // KW-A (K3): the request a released order waits on. Restrict - a request is never deleted
        // (BR-007), and the FK keeps a stale id from ever being written.
        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(o => o.MaterialRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => o.MaterialRequestId);

        // KS-A2 (P4): the sponsor - a bare Guid (the supplier lives in `sup`, no cross-schema FK).
        builder.HasIndex(o => o.SponsorSupplierId);

        // KS-A2 (P11): the pre-assigned purchase-order id - a bare Guid (the PO lives in `inv`).
        builder.HasIndex(o => o.PurchaseOrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
