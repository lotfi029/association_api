using Kitchen.Domain.Distributions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>No <c>ConfigureEntityConventions</c> - <see cref="MealDistributionAllocation"/>
/// deliberately isn't a <c>SharedKernel.Entity</c>, matching <c>KitchenStaff</c>'s own
/// composite-key shape.</summary>
internal sealed class MealDistributionAllocationConfiguration : IEntityTypeConfiguration<MealDistributionAllocation>
{
    public void Configure(EntityTypeBuilder<MealDistributionAllocation> builder)
    {
        builder.ToTable("MealDistributionAllocations");
        builder.HasKey(a => new { a.LineId, a.MealBatchId });

        builder.HasOne<MealDistributionLine>().WithMany().HasForeignKey(a => a.LineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Kitchen.Domain.Meals.MealBatch>().WithMany().HasForeignKey(a => a.MealBatchId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
