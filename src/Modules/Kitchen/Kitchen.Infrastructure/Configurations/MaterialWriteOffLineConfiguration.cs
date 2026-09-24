using BuildingBlocks;
using Kitchen.Domain.WriteOffs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MaterialWriteOffLineConfiguration : IEntityTypeConfiguration<MaterialWriteOffLine>
{
    public void Configure(EntityTypeBuilder<MaterialWriteOffLine> builder)
    {
        builder.ToTable("MaterialWriteOffLines");
        builder.ConfigureEntityConventions();

        builder.Property(l => l.Quantity).HasPrecision(18, 3);

        builder.HasOne<MaterialWriteOff>().WithMany().HasForeignKey(l => l.WriteOffId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.WriteOffId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
