using BuildingBlocks;
using Inventory.Domain.Lookups;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products");
        builder.ConfigureEntityConventions();

        builder.Property(p => p.Sku).HasMaxLength(50).IsRequired();
        builder.HasIndex(p => p.Sku).IsUnique();

        builder.Property(p => p.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(p => p.Description).HasMaxLength(500);

        // INV2 §2.1: a new product is untracked unless the caller says otherwise (column default only; existing rows
        // keep their value - owner amendment S4).
        builder.Property(p => p.IsBatchTracked).HasDefaultValue(false);

        builder.HasOne<ProductCategory>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(p => p.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);

        // LR (D5): lendable products are unit-tracked and only lent.
        builder.ToTable(t => t.HasCheckConstraint("CK_Products_DefaultLoanDays", "\"DefaultLoanDays\" IS NULL OR \"DefaultLoanDays\" BETWEEN 1 AND 3650"));

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
