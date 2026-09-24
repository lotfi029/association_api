using Beneficiaries.Domain;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Beneficiaries.Infrastructure.Configurations;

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

        // split-sup-ben Phase 4/D-SPL-6: NO HasOne<Product>() here - Product now lives in
        // Inventory's own `inv` schema, and D-SPL-6 forbids a foreign key between schemas.
        // ProductId's existence is checked at write time through IProductDirectory instead
        // (CreateNeedHandler). The SPLITBEN migration drops the FK this configuration used to
        // declare (`FK_BeneficiaryNeeds_Products_ProductId`). The FK-convention index EF created
        // for it is kept explicitly, since Inventory's own confirm-time need lookups and reports
        // still filter by ProductId.
        builder.HasIndex(n => n.ProductId);

        // Non-unique - overlap rejection (a second active need for the same beneficiary/product
        // with overlapping dates, N5) is application logic, not a database constraint.
        builder.HasIndex(n => new { n.BeneficiaryId, n.ProductId });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
