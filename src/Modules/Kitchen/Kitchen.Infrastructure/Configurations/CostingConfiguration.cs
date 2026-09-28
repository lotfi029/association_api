using BuildingBlocks;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>MC-A1 (M1): <c>ProductId</c> is a bare Guid into <c>inv.Products</c>; the "price on a date" read uses the
/// (product, effective-from) index.</summary>
internal sealed class IngredientPriceConfiguration : IEntityTypeConfiguration<IngredientPrice>
{
    public void Configure(EntityTypeBuilder<IngredientPrice> builder)
    {
        builder.ToTable("IngredientPrices", t => t.HasCheckConstraint("CK_IngredientPrices_UnitPrice", "\"UnitPrice\" >= 0"));
        builder.ConfigureEntityConventions();
        builder.Property(p => p.UnitPrice).HasPrecision(18, 2);
        builder.Property(p => p.Notes).HasMaxLength(500);
        builder.HasIndex(p => new { p.ProductId, p.EffectiveFrom });
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class MealCostExtraConfiguration : IEntityTypeConfiguration<MealCostExtra>
{
    public void Configure(EntityTypeBuilder<MealCostExtra> builder)
    {
        builder.ToTable("MealCostExtras", t => t.HasCheckConstraint("CK_MealCostExtras_Amount", "\"Amount\" >= 0"));
        builder.ConfigureEntityConventions();
        builder.Property(e => e.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(e => e.Basis).HasConversion<byte>();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.HasOne<Meal>().WithMany().HasForeignKey(e => e.MealId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.MealId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class MealStandardCostConfiguration : IEntityTypeConfiguration<MealStandardCost>
{
    public void Configure(EntityTypeBuilder<MealStandardCost> builder)
    {
        builder.ToTable("MealStandardCosts");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.PerMealCost).HasPrecision(18, 4);
        builder.Property(s => s.BatchCost).HasPrecision(18, 4);
        builder.Property(s => s.LinesJson).HasColumnType("jsonb").IsRequired();
        builder.HasOne<Meal>().WithMany().HasForeignKey(s => s.MealId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.MealId, s.AsOfDate, s.CreatedAtUtc });
    }
}

internal sealed class ProductionOrderExtraConfiguration : IEntityTypeConfiguration<ProductionOrderExtra>
{
    public void Configure(EntityTypeBuilder<ProductionOrderExtra> builder)
    {
        builder.ToTable("ProductionOrderExtras", t => t.HasCheckConstraint("CK_ProductionOrderExtras_Amount", "\"Amount\" >= 0"));
        builder.ConfigureEntityConventions();
        builder.Property(e => e.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.OrderId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
