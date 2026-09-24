using BuildingBlocks;
using Kitchen.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class RecipeIngredientConfiguration : IEntityTypeConfiguration<RecipeIngredient>
{
    public void Configure(EntityTypeBuilder<RecipeIngredient> builder)
    {
        builder.ToTable("RecipeIngredients");
        builder.ConfigureEntityConventions();

        builder.Property(r => r.QuantityPerYield).HasPrecision(18, 3);

        builder.HasOne<Meal>().WithMany().HasForeignKey(r => r.MealId).OnDelete(DeleteBehavior.Restrict);

        // ProductId is a bare Guid into Inventory, no FK - FR-INT-INV-001's own cross-module rule.
        // Unique on (MealId, ProductId) while active - matches Inventory's own
        // UX_ProductBatches-shaped precedent for a filtered composite uniqueness constraint.
        builder.HasIndex(r => new { r.MealId, r.ProductId })
            .IsUnique()
            .HasDatabaseName("UX_RecipeIngredients_MealId_ProductId")
            .HasFilter("\"IsActive\"");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
