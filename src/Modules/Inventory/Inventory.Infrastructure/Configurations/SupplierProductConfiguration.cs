using BuildingBlocks;
using Inventory.Domain.Products;
using Inventory.Domain.Suppliers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class SupplierProductConfiguration : IEntityTypeConfiguration<SupplierProduct>
{
    public void Configure(EntityTypeBuilder<SupplierProduct> builder)
    {
        builder.ToTable("SupplierProducts");
        builder.ConfigureEntityConventions();

        builder.Property(sp => sp.SupplierSku).HasMaxLength(50);
        builder.Property(sp => sp.LastKnownUnitValue).HasPrecision(18, 2);
        builder.Property(sp => sp.Notes).HasMaxLength(500);

        builder.HasOne<Supplier>().WithMany().HasForeignKey(sp => sp.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(sp => sp.ProductId).OnDelete(DeleteBehavior.Restrict);

        // design doc §3: the catalogue link, unique per (supplier, product) while active.
        builder.HasIndex(sp => new { sp.SupplierId, sp.ProductId }).IsUnique().HasFilter("\"IsActive\"");

        // At most one preferred supplier per product, enforced by the database, not application
        // code - setting a second preferred supplier must clear the first in the same
        // transaction (N3), or this index rejects the insert/update.
        builder.HasIndex(sp => sp.ProductId).IsUnique().HasFilter("\"IsPreferred\" AND \"IsActive\"");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
