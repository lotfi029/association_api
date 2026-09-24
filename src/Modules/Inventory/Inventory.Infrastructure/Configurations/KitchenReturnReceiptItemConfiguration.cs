using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class KitchenReturnReceiptItemConfiguration : IEntityTypeConfiguration<KitchenReturnReceiptItem>
{
    public void Configure(EntityTypeBuilder<KitchenReturnReceiptItem> builder)
    {
        builder.ToTable("KitchenReturnReceiptItems");
        builder.ConfigureEntityConventions();

        builder.Property(i => i.ReturnedQty).HasPrecision(18, 3);
        builder.Property(i => i.ReceivedQty).HasPrecision(18, 3);

        builder.HasOne<KitchenReturnReceipt>().WithMany().HasForeignKey(i => i.ReceiptId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.SourceBatchId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
