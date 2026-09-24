using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Suppliers.Domain;

namespace Suppliers.Infrastructure.Configurations;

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

        // split-sup-ben Phase 3/D-SPL-6: NO HasOne<Product>() here - Product now lives in
        // Inventory's own `inv` schema, and D-SPL-6 forbids a foreign key between schemas.
        // ProductId's existence is checked at write time through IProductDirectory instead
        // (LinkSupplierProductHandler). The SPLITSUP migration drops the FK this configuration
        // used to declare (`FK_SupplierProducts_Products_ProductId`).

        // design doc §3: the catalogue link, unique per (supplier, product) while active.
        builder.HasIndex(sp => new { sp.SupplierId, sp.ProductId }).IsUnique().HasFilter("\"IsActive\"");

        // At most one preferred supplier per product, enforced by the database, not application
        // code - setting a second preferred supplier must clear the first in the same
        // transaction (N3), or this index rejects the insert/update.
        builder.HasIndex(sp => sp.ProductId).IsUnique().HasFilter("\"IsPreferred\" AND \"IsActive\"");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
