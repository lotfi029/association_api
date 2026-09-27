using BuildingBlocks;
using Kitchen.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MealConfiguration : IEntityTypeConfiguration<Meal>
{
    public void Configure(EntityTypeBuilder<Meal> builder)
    {
        builder.ToTable("Meals");
        builder.ConfigureEntityConventions();

        builder.Property(m => m.Code).HasMaxLength(20).IsRequired();
        builder.HasIndex(m => m.Code).IsUnique();

        builder.Property(m => m.NameAr).HasMaxLength(150).IsRequired().UseCollation("ar_eg_icu");
        builder.Property(m => m.NameEn).HasMaxLength(150);

        // KS-A2 (P4): the sponsor - a bare Guid (the supplier lives in `sup`, no cross-schema FK).
        builder.HasIndex(x => x.SponsorSupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
