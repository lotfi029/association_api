using BuildingBlocks;
using Inventory.Domain.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class UnitOfMeasureConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    public void Configure(EntityTypeBuilder<UnitOfMeasure> builder)
    {
        builder.ToTable("UnitsOfMeasure");
        builder.ConfigureEntityConventions();

        builder.Property(u => u.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(u => u.Code).IsUnique();
        builder.Property(u => u.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(u => u.Symbol).HasMaxLength(10);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
