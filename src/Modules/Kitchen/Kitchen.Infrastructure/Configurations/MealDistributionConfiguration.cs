using BuildingBlocks;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Kitchens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>K0 disagreement 5, amended by R12 (owner review): <c>UNIQUE (Id, Mode)</c> is the
/// header half of the composite FK <see cref="Kitchen.Infrastructure.Configurations.MealDistributionLineConfiguration"/>
/// declares against it - the mechanism that keeps every line's own <c>Mode</c> in agreement with
/// its header's, at the database layer. The header CHECK covers the other half of the rule: Bulk
/// mode (stored byte value 2) requires a non-null <see cref="MealDistribution.RecipientNote"/>.
/// <see cref="MealDistribution.Mode"/> is set only at create (R12: an EF alternate key cannot be
/// updated at all), so there is no "Mode changed after lines exist" case to guard against
/// separately.</summary>
internal sealed class MealDistributionConfiguration : IEntityTypeConfiguration<MealDistribution>
{
    public void Configure(EntityTypeBuilder<MealDistribution> builder)
    {
        builder.ToTable("MealDistributions", t => t.HasCheckConstraint(
            "CK_MealDistributions_RecipientNote", "\"Mode\" <> 2 OR \"RecipientNote\" IS NOT NULL"));
        builder.ConfigureEntityConventions();

        builder.Property(d => d.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(d => d.Number).IsUnique();

        builder.Property(d => d.Mode).HasConversion<byte>();
        builder.Property(d => d.RecipientNote).HasMaxLength(500);
        builder.Property(d => d.Status).HasConversion<byte>();

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(d => d.KitchenId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => d.KitchenId);

        // The alternate key the line's own composite FK targets - see this class's own doc
        // comment. Never queried by Mode alone; this index exists purely for the FK's referential
        // integrity requirement (Postgres requires a unique constraint on the referenced columns).
        builder.HasAlternateKey(d => new { d.Id, d.Mode });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
