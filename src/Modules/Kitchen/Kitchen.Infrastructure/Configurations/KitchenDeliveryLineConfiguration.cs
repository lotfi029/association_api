using BuildingBlocks;
using Kitchen.Domain.Deliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class KitchenDeliveryLineConfiguration : IEntityTypeConfiguration<KitchenDeliveryLine>
{
    public void Configure(EntityTypeBuilder<KitchenDeliveryLine> builder)
    {
        builder.ToTable("KitchenDeliveryLines");
        builder.ConfigureEntityConventions();

        builder.Property(l => l.BatchNumber).HasMaxLength(100);
        builder.Property(l => l.UnitValue).HasPrecision(18, 4);
        builder.Property(l => l.IssuedQty).HasPrecision(18, 3);
        builder.Property(l => l.ReceivedQty).HasPrecision(18, 3);

        builder.HasOne<KitchenDelivery>().WithMany().HasForeignKey(l => l.DeliveryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.DeliveryId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
