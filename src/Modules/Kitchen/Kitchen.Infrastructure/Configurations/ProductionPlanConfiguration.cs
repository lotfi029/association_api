using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class ProductionPlanConfiguration : IEntityTypeConfiguration<ProductionPlan>
{
    public void Configure(EntityTypeBuilder<ProductionPlan> builder)
    {
        builder.ToTable("ProductionPlans");
        builder.ConfigureEntityConventions();

        builder.Property(p => p.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.Number).IsUnique();

        builder.Property(p => p.Status).HasConversion<byte>();

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(p => p.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.KitchenId);

        // KS-A2 (P12/P13): existing plans are Manual; the PO id is a bare Guid (the PO lives in `inv`).
        builder.Property(p => p.Origin).HasConversion<byte>().HasDefaultValue(Domain.Enums.PlanOrigin.Manual).HasSentinel(Domain.Enums.PlanOrigin.Manual);
        builder.HasIndex(p => p.PurchaseOrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
