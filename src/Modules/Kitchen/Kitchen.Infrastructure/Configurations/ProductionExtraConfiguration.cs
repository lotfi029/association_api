using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>KX (FR-017, plan §2.1): one extra material per row. Enum columns are bytes with range CHECKs (append
/// only); the reason text is 3..500 characters; quantities are (18,3) and positive; the split adds up to the
/// quantity. <c>ProductId</c> and <c>PurchaseOrderId</c> are bare Guids into <c>inv</c> (no cross-schema FK).</summary>
internal sealed class ProductionExtraConfiguration : IEntityTypeConfiguration<ProductionExtra>
{
    public void Configure(EntityTypeBuilder<ProductionExtra> builder)
    {
        builder.ToTable("ProductionExtras", t =>
        {
            t.HasCheckConstraint("CK_ProductionExtras_Kind", "\"Kind\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_ProductionExtras_ReasonCategory", "\"ReasonCategory\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_ProductionExtras_Charge", "\"Charge\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_ProductionExtras_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_ProductionExtras_SourceStatus", "\"SourceStatus\" IS NULL OR \"SourceStatus\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_ProductionExtras_Quantity", "\"Quantity\" > 0");
            t.HasCheckConstraint("CK_ProductionExtras_Split",
                "\"FromKitchenQty\" >= 0 AND \"FromStoreQty\" >= 0 AND \"ToPurchaseQty\" >= 0 "
                + "AND \"FromKitchenQty\" + \"FromStoreQty\" + \"ToPurchaseQty\" = \"Quantity\"");
            t.HasCheckConstraint("CK_ProductionExtras_ReasonText", "char_length(btrim(\"ReasonText\")) BETWEEN 3 AND 500");
        });
        builder.ConfigureEntityConventions();

        builder.Property(e => e.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(e => e.Number).IsUnique();

        builder.Property(e => e.Kind).HasConversion<byte>();
        builder.Property(e => e.ReasonCategory).HasConversion<byte>();
        builder.Property(e => e.Charge).HasConversion<byte>();
        builder.Property(e => e.Status).HasConversion<byte>();
        builder.Property(e => e.SourceStatus).HasConversion<byte?>();
        builder.Property(e => e.ReasonText).HasMaxLength(ProductionExtra.ReasonTextMax).IsRequired();
        builder.Property(e => e.DecisionNote).HasMaxLength(500);

        builder.Property(e => e.Quantity).HasPrecision(18, 3);
        builder.Property(e => e.FromKitchenQty).HasPrecision(18, 3);
        builder.Property(e => e.FromStoreQty).HasPrecision(18, 3);
        builder.Property(e => e.ToPurchaseQty).HasPrecision(18, 3);
        builder.Property(e => e.EstimatedUnitValue).HasPrecision(18, 4);
        builder.Property(e => e.EstimatedValue).HasPrecision(18, 2);

        // KV2: an extra belongs to a production LINE (was an order); PlanId is the line's operational plan, no FK.
        builder.HasOne<Kitchen.Domain.Lines.ProductionLine>().WithMany().HasForeignKey(e => e.ProductionLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.ProductionLineId);
        builder.HasIndex(e => e.PlanId);
        builder.HasOne<Meal>().WithMany().HasForeignKey(e => e.MealId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.MealId, e.ProductId });
        // KX-A2: MaterialRequestId is a POINTER to the extra's live request, not a foreign key - the request already points
        // back with MaterialRequests.SourceExtraId (C3), and two FKs between the same new rows made EF refuse to order the
        // inserts (a circular dependency). The index stays.
        builder.HasIndex(e => e.MaterialRequestId);
        // KXF-3 (L9): the extra's kitchen is a real FK (migration KXFExtrasFollowUp), like its order, plan and meal.
        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(e => e.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.KitchenId);
        builder.HasIndex(e => e.Status);
        builder.HasIndex(e => e.PurchaseOrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>KX (plan §2.3): insert-only (the migration adds the same trigger as the order history; no REVOKE, like it).</summary>
internal sealed class ProductionExtraStatusHistoryConfiguration : IEntityTypeConfiguration<ProductionExtraStatusHistory>
{
    public void Configure(EntityTypeBuilder<ProductionExtraStatusHistory> builder)
    {
        builder.ToTable("ProductionExtraStatusHistory");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.FromStatus).HasConversion<byte?>();
        builder.Property(h => h.ToStatus).HasConversion<byte>();
        builder.Property(h => h.Note).HasMaxLength(500);

        builder.HasOne<ProductionExtra>().WithMany().HasForeignKey(h => h.ExtraId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(h => new { h.ExtraId, h.AtUtc });
    }
}
