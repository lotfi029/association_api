using BuildingBlocks;
using Inventory.Domain.Batches;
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

        // split-sup-ben Phase 4/D-SPL-6: NO HasOne<BeneficiaryNeed>() here anymore - BeneficiaryNeed
        // now lives in its own `ben` schema; NeedId is a bare Guid?, checked via
        // IBeneficiaryNeedReader where it matters. The SPLITBEN migration drops the FK this
        // configuration used to declare (`FK_DistributionItems_BeneficiaryNeeds_NeedId`). This
        // index was already explicit, so it survives the FK's removal unchanged.
        builder.HasIndex(i => i.NeedId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
