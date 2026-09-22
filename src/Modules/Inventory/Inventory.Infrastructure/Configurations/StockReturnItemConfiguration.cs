using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.Products;
using Inventory.Domain.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class StockReturnItemConfiguration : IEntityTypeConfiguration<StockReturnItem>
{
    public void Configure(EntityTypeBuilder<StockReturnItem> builder)
    {
        builder.ToTable("StockReturnItems");
        builder.ConfigureEntityConventions();

        builder.Property(i => i.Quantity).HasPrecision(18, 3);

        builder.HasOne<StockReturn>().WithMany().HasForeignKey(i => i.ReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
