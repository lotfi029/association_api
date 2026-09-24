using BuildingBlocks;
using Kitchen.Domain.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class KitchenMaterialReturnLineConfiguration : IEntityTypeConfiguration<KitchenMaterialReturnLine>
{
    public void Configure(EntityTypeBuilder<KitchenMaterialReturnLine> builder)
    {
        builder.ToTable("KitchenMaterialReturnLines");
        builder.ConfigureEntityConventions();

        builder.Property(l => l.Quantity).HasPrecision(18, 3);

        builder.HasOne<KitchenMaterialReturn>().WithMany().HasForeignKey(l => l.ReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.ReturnId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
