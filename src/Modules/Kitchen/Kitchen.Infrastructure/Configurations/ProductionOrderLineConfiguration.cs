using BuildingBlocks;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class ProductionOrderLineConfiguration : IEntityTypeConfiguration<ProductionOrderLine>
{
    public void Configure(EntityTypeBuilder<ProductionOrderLine> builder)
    {
        builder.ToTable("ProductionOrderLines");
        builder.ConfigureEntityConventions();

        builder.Property(l => l.PlannedQty).HasPrecision(18, 3);
        builder.Property(l => l.ActualQty).HasPrecision(18, 3);
        builder.Property(l => l.IsExtra).HasDefaultValue(false);
        builder.Property(l => l.ChargeToOverhead).HasDefaultValue(false);

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.OrderId);

        // KX (FR-017.9): the extra that created the line (null on a recipe line); one line per extra.
        builder.HasOne<ProductionExtra>().WithMany().HasForeignKey(l => l.ExtraId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.ExtraId).IsUnique().HasFilter("\"ExtraId\" IS NOT NULL");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
