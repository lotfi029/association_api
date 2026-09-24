using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class KitchenMaterialReturnConfiguration : IEntityTypeConfiguration<KitchenMaterialReturn>
{
    public void Configure(EntityTypeBuilder<KitchenMaterialReturn> builder)
    {
        builder.ToTable("KitchenMaterialReturns");
        builder.ConfigureEntityConventions();

        builder.Property(r => r.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.Number).IsUnique();

        builder.Property(r => r.Status).HasConversion<byte>();

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(r => r.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.KitchenId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
