using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.WriteOffs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MaterialWriteOffConfiguration : IEntityTypeConfiguration<MaterialWriteOff>
{
    public void Configure(EntityTypeBuilder<MaterialWriteOff> builder)
    {
        builder.ToTable("MaterialWriteOffs");
        builder.ConfigureEntityConventions();

        builder.Property(w => w.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(w => w.Number).IsUnique();

        builder.Property(w => w.Reason).HasConversion<byte>();
        builder.Property(w => w.Status).HasConversion<byte>();

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(w => w.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => w.KitchenId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
