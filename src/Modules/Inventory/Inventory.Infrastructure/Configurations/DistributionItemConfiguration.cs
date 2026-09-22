using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Distribution;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class DistributionItemConfiguration : IEntityTypeConfiguration<DistributionItem>
{
    public void Configure(EntityTypeBuilder<DistributionItem> builder)
    {
        builder.ToTable("DistributionItems");
        builder.ConfigureEntityConventions();

        builder.Property(i => i.Quantity).HasPrecision(18, 3);

        builder.HasOne<Distribution>().WithMany().HasForeignKey(i => i.DistributionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BeneficiaryNeed>().WithMany().HasForeignKey(i => i.NeedId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => i.NeedId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
