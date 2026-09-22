using BuildingBlocks;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Batches;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class StockAdjustmentItemConfiguration : IEntityTypeConfiguration<StockAdjustmentItem>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentItem> builder)
    {
        builder.ToTable("StockAdjustmentItems");
        builder.ConfigureEntityConventions();

        builder.Property(i => i.SystemQuantity).HasPrecision(18, 3);
        builder.Property(i => i.CountedQuantity).HasPrecision(18, 3);

        builder.HasOne<StockAdjustment>().WithMany().HasForeignKey(i => i.AdjustmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
