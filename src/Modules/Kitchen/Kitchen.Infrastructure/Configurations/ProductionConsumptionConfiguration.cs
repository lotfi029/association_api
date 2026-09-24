using BuildingBlocks;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class ProductionConsumptionConfiguration : IEntityTypeConfiguration<ProductionConsumption>
{
    public void Configure(EntityTypeBuilder<ProductionConsumption> builder)
    {
        builder.ToTable("ProductionConsumption");
        builder.ConfigureEntityConventions();

        builder.Property(c => c.Quantity).HasPrecision(18, 3);
        builder.Property(c => c.UnitValue).HasPrecision(18, 4);

        builder.HasOne<ProductionOrder>().WithMany().HasForeignKey(c => c.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.OrderId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
