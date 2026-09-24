using BuildingBlocks;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class KitchenDeliveryConfiguration : IEntityTypeConfiguration<KitchenDelivery>
{
    public void Configure(EntityTypeBuilder<KitchenDelivery> builder)
    {
        builder.ToTable("KitchenDeliveries");
        builder.ConfigureEntityConventions();

        builder.Property(d => d.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(d => d.Number).IsUnique();

        builder.Property(d => d.SourceIssueNumber).HasMaxLength(20).IsRequired();

        // Plan §1: the idempotency backstop for K5's event handler - unique on the source
        // KitchenIssue id, alongside the shared inbox's own dedupe.
        builder.HasIndex(d => d.SourceIssueId).IsUnique();

        builder.Property(d => d.Status).HasConversion<byte>();
        builder.Property(d => d.DiscrepancyReason).HasMaxLength(500);
        builder.Property(d => d.HandlerNote).HasMaxLength(500);

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(d => d.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => d.KitchenId);

        // WarehouseId is a bare Guid into Inventory - no FK, FR-INT-INV-001's own cross-module rule.
        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(d => d.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => d.RequestId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
