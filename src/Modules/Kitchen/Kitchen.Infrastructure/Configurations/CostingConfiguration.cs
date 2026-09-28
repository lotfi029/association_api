using BuildingBlocks;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Kitchens;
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

        // FIX-2 (B7): one active price per (product, kitchen, effective date) - NULLS NOT DISTINCT so the global price
        // (KitchenId null) is unique too (PostgreSQL 15+). A correction is a new row; the old one is deactivated.
        builder.HasIndex(p => new { p.ProductId, p.KitchenId, p.EffectiveFrom }, "UX_IngredientPrices_Active")
            .IsUnique()
            .HasFilter("\"IsActive\"")
            .AreNullsDistinct(false);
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

/// <summary>MC-A2 (M5): <c>DQ_000001</c> numbering (sequence <c>kit.dq_number_seq</c>, created by the migration).
/// <c>DonorSupplierId</c> is a bare Guid into <c>sup</c>.</summary>
internal sealed class DonationQuoteConfiguration : IEntityTypeConfiguration<DonationQuote>
{
    public void Configure(EntityTypeBuilder<DonationQuote> builder)
    {
        builder.ToTable("DonationQuotes", t => t.HasCheckConstraint("CK_DonationQuotes_Servings", "\"Servings\" > 0"));
        builder.ConfigureEntityConventions();
        builder.Property(q => q.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(q => q.Number).IsUnique();
        builder.Property(q => q.DonorNameAr).HasMaxLength(150).UseCollation("ar_eg_icu");
        builder.Property(q => q.DonorPhone).HasMaxLength(30);
        builder.Property(q => q.Mode).HasConversion<byte>();
        builder.Property(q => q.Status).HasConversion<byte>();
        builder.Property(q => q.AgreedAmount).HasPrecision(18, 2);
        builder.Property(q => q.PerMealTotal).HasPrecision(18, 4);
        builder.Property(q => q.Total).HasPrecision(18, 4);
        builder.Property(q => q.MoneyTotal).HasPrecision(18, 4);
        builder.Property(q => q.InKindTotal).HasPrecision(18, 4);
        builder.Property(q => q.Notes).HasMaxLength(1000);
        builder.HasOne<Meal>().WithMany().HasForeignKey(q => q.MealId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(q => q.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Kitchen.Domain.Seasons.Season>().WithMany().HasForeignKey(q => q.SeasonId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(q => q.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(q => q.ProductionOrderId);
        builder.HasIndex(q => q.DonorSupplierId);
        builder.HasIndex(q => new { q.SeasonId, q.Status });
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>MC-A2 (M6): the snapshot lines; never updated once written (a Draft's lines are replaced as a set).</summary>
internal sealed class DonationQuoteLineConfiguration : IEntityTypeConfiguration<DonationQuoteLine>
{
    public void Configure(EntityTypeBuilder<DonationQuoteLine> builder)
    {
        builder.ToTable("DonationQuoteLines");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Kind).HasConversion<byte>();
        builder.Property(l => l.PriceSource).HasConversion<byte>();
        builder.Property(l => l.NameAr).HasMaxLength(200).IsRequired();
        builder.Property(l => l.UnitAr).HasMaxLength(100);
        builder.Property(l => l.QtyPerMeal).HasPrecision(18, 4);
        builder.Property(l => l.Quantity).HasPrecision(18, 4);
        builder.Property(l => l.UnitPrice).HasPrecision(18, 2);
        builder.Property(l => l.ValuePerMeal).HasPrecision(18, 4);
        builder.Property(l => l.Value).HasPrecision(18, 4);
        builder.HasOne<DonationQuote>().WithMany().HasForeignKey(l => l.QuoteId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.QuoteId);
    }
}
