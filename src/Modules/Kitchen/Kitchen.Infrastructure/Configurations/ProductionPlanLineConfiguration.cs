using BuildingBlocks;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class ProductionPlanLineConfiguration : IEntityTypeConfiguration<ProductionPlanLine>
{
    public void Configure(EntityTypeBuilder<ProductionPlanLine> builder)
    {
        builder.ToTable("ProductionPlanLines");
        builder.ConfigureEntityConventions();

        builder.HasOne<ProductionPlan>().WithMany().HasForeignKey(l => l.PlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.PlanId);

        builder.HasOne<Meal>().WithMany().HasForeignKey(l => l.MealId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
