using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

internal sealed class MealWasteConfiguration : IEntityTypeConfiguration<MealWaste>
{
    public void Configure(EntityTypeBuilder<MealWaste> builder)
    {
        builder.ToTable("MealWaste");
        builder.ConfigureEntityConventions();

        builder.Property(w => w.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(w => w.Number).IsUnique();

        builder.Property(w => w.Quantity).HasPrecision(18, 3);
        builder.Property(w => w.Reason).HasConversion<byte>();
        builder.Property(w => w.Notes).HasMaxLength(500);

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(w => w.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => w.KitchenId);

        builder.HasOne<MealBatch>().WithMany().HasForeignKey(w => w.MealBatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => w.MealBatchId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
