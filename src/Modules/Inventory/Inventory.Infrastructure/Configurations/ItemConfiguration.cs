using BuildingBlocks;
using Inventory.Domain.Items;
using Inventory.Domain.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>INV3 (ERD §3): Items (was Products).</summary>
internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> builder)
    {
        builder.ToTable("Items", t =>
        {
            t.HasCheckConstraint("CK_Items_Kind", "NOT (\"IsTemplate\" AND \"VariantOfId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_Items_VariantKey", "(\"VariantOfId\" IS NULL) = (\"VariantKey\" IS NULL)");
            t.HasCheckConstraint("CK_Items_DefaultLoanDays", "\"DefaultLoanDays\" IS NULL OR \"DefaultLoanDays\" BETWEEN 1 AND 3650");
        });
        builder.ConfigureEntityConventions();

        builder.Property(i => i.Code).HasMaxLength(80).IsRequired();
        builder.HasIndex(i => i.Code).IsUnique();

        builder.Property(i => i.NameAr).HasMaxLength(250).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(i => i.Description).HasMaxLength(500);
        builder.Property(i => i.VariantKey).HasMaxLength(400);
        builder.Ignore(i => i.IsVariant);
        builder.Ignore(i => i.Sku); // INV3-P2 shims - removed in P3
        builder.Ignore(i => i.CategoryId);
        builder.Ignore(i => i.UnitOfMeasureId);
        builder.Ignore(i => i.IsBatchTracked);
        builder.Ignore(i => i.ShelfLifeDays);

        builder.HasOne<ItemGroup>().WithMany().HasForeignKey(i => i.ItemGroupId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(i => i.StockUomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Item>().WithMany().HasForeignKey(i => i.VariantOfId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => new { i.VariantOfId, i.VariantKey }, "UX_Items_VariantKey")
            .IsUnique().HasFilter("\"VariantOfId\" IS NOT NULL");
        builder.HasIndex(i => i.ItemGroupId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
