using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class KitchenIssueItemConfiguration : IEntityTypeConfiguration<KitchenIssueItem>
{
    public void Configure(EntityTypeBuilder<KitchenIssueItem> builder)
    {
        builder.ToTable("KitchenIssueItems");
        builder.ConfigureEntityConventions();

        builder.Property(i => i.Quantity).HasPrecision(18, 3);

        builder.HasOne<KitchenIssue>().WithMany().HasForeignKey(i => i.IssueId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
