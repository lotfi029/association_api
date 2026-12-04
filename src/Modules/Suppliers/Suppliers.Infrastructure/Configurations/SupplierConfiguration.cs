using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Suppliers.Domain;

namespace Suppliers.Infrastructure.Configurations;

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Suppliers");
        builder.ConfigureEntityConventions();

        builder.Property(s => s.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        // PNK D13: the type is a row; the old byte column "SupplierType" stays in the table, nullable and unmapped (BR-007).
        builder.HasOne(s => s.Type).WithMany().HasForeignKey(s => s.SupplierTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.Phone).HasMaxLength(30);
        builder.Property(s => s.Email).HasMaxLength(200);
        builder.Property(s => s.Address).HasMaxLength(300);
        builder.Property(s => s.ContactPerson).HasMaxLength(150);
        builder.Property(s => s.TaxNumber).HasMaxLength(50);
        builder.Property(s => s.Notes).HasMaxLength(500);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
