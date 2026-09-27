using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MealBatchConfiguration : IEntityTypeConfiguration<MealBatch>
{
    public void Configure(EntityTypeBuilder<MealBatch> builder)
    {
        builder.ToTable("MealBatches", t => t.HasCheckConstraint("CK_MealBatches_RemainingQty", "\"RemainingQty\" >= 0"));
        builder.ConfigureEntityConventions();

        builder.Property(b => b.ProducedQty).HasPrecision(18, 3);
        builder.Property(b => b.RemainingQty).HasPrecision(18, 3);
        builder.Property(b => b.UnitCost).HasPrecision(18, 4);

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(b => b.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => b.KitchenId);

        builder.HasOne<Meal>().WithMany().HasForeignKey(b => b.MealId).OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(b => b.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => b.ProductionOrderId).IsUnique();

        // K8's own FEFO-by-use-by allocation needs "every non-expired batch for this meal,
        // cheapest to find by use-by order."
        builder.HasIndex(b => new { b.MealId, b.UseByUtc });

        // KS-A2 (P4): the sponsor - a bare Guid (the supplier lives in `sup`, no cross-schema FK).
        builder.HasIndex(x => x.SponsorSupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
