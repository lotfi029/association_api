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

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.OrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
