using BuildingBlocks;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>SE-A2 (F2): order ↔ request links, unique per pair; both FKs Restrict (nothing is deleted).</summary>
internal sealed class ProductionOrderRequestConfiguration : IEntityTypeConfiguration<ProductionOrderRequest>
{
    public void Configure(EntityTypeBuilder<ProductionOrderRequest> builder)
    {
        builder.ToTable("ProductionOrderRequests");
        builder.ConfigureEntityConventions();

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(l => l.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(l => l.MaterialRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.ProductionOrderId, l.MaterialRequestId }).IsUnique();
        builder.HasIndex(l => l.MaterialRequestId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>SE-A2 (F6): insert-only (the migration adds the trigger that refuses UPDATE/DELETE/TRUNCATE).</summary>
internal sealed class ProductionOrderStatusHistoryConfiguration : IEntityTypeConfiguration<ProductionOrderStatusHistory>
{
    public void Configure(EntityTypeBuilder<ProductionOrderStatusHistory> builder)
    {
        builder.ToTable("ProductionOrderStatusHistory");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.FromStatus).HasConversion<byte?>();
        builder.Property(h => h.ToStatus).HasConversion<byte>();
        builder.Property(h => h.Note).HasMaxLength(200);

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(h => h.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(h => new { h.OrderId, h.AtUtc });
    }
}
