using BuildingBlocks;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MaterialRequestLineConfiguration : IEntityTypeConfiguration<MaterialRequestLine>
{
    public void Configure(EntityTypeBuilder<MaterialRequestLine> builder)
    {
        builder.ToTable("MaterialRequestLines");
        builder.ConfigureEntityConventions();

        builder.Property(l => l.RequestedQty).HasPrecision(18, 3);
        builder.Property(l => l.IssuedQty).HasPrecision(18, 3);

        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(l => l.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.RequestId);

        // KX (FR-017.8): the extra a line carries (reporting).
        builder.HasIndex(l => l.ExtraId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
