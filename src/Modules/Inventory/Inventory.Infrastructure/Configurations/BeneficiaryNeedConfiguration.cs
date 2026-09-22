using BuildingBlocks;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class BeneficiaryNeedConfiguration : IEntityTypeConfiguration<BeneficiaryNeed>
{
    public void Configure(EntityTypeBuilder<BeneficiaryNeed> builder)
    {
        builder.ToTable("BeneficiaryNeeds");
        builder.ConfigureEntityConventions();

        builder.Property(n => n.RequiredQuantity).HasPrecision(18, 3);
        builder.Property(n => n.Frequency).HasConversion<byte>();
        builder.Property(n => n.Status).HasConversion<byte>();
        builder.Property(n => n.Notes).HasMaxLength(500);
        builder.Property(n => n.CancellationReason).HasMaxLength(500);

        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(n => n.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(n => n.ProductId).OnDelete(DeleteBehavior.Restrict);

        // Non-unique - overlap rejection (a second active need for the same beneficiary/product
        // with overlapping dates, N5) is application logic, not a database constraint.
        builder.HasIndex(n => new { n.BeneficiaryId, n.ProductId });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
