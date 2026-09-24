using BuildingBlocks;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class KitchenIssueConfiguration : IEntityTypeConfiguration<KitchenIssue>
{
    public void Configure(EntityTypeBuilder<KitchenIssue> builder)
    {
        builder.ToTable("KitchenIssues");
        builder.ConfigureEntityConventions();

        builder.Property(i => i.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(i => i.Number).IsUnique();

        builder.Property(i => i.Status).HasConversion<byte>();
        builder.Property(i => i.CancelReason).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(i => i.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        // KitchenId/RequestId/IssuedByEmployeeId are bare Guids - no FK, FR-INT-INV-001's own
        // cross-module rule, mirrored for the Inventory -> Kitchen direction.
        builder.HasIndex(i => i.KitchenId);
        builder.HasIndex(i => i.RequestId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
