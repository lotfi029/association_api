using BuildingBlocks;
using Kitchen.Domain.Distributions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>K0 disagreement 5: the composite FK <c>(DistributionId, Mode)</c> ->
/// <c>MealDistributions(Id, Mode)</c> is what enforces "this line's Mode matches its header's" at
/// the database layer; the CHECK below enforces the header/line pairing rule itself
/// (Beneficiaries, stored 1, requires a non-null <see cref="MealDistributionLine.BeneficiaryId"/>;
/// Bulk, stored 2, requires it null).</summary>
internal sealed class MealDistributionLineConfiguration : IEntityTypeConfiguration<MealDistributionLine>
{
    public void Configure(EntityTypeBuilder<MealDistributionLine> builder)
    {
        builder.ToTable("MealDistributionLines", t => t.HasCheckConstraint(
            "CK_MealDistributionLines_BeneficiaryId",
            "(\"Mode\" = 1 AND \"BeneficiaryId\" IS NOT NULL) OR (\"Mode\" = 2 AND \"BeneficiaryId\" IS NULL)"));
        builder.ConfigureEntityConventions();

        builder.Property(l => l.Mode).HasConversion<byte>();

        builder.HasOne<MealDistribution>()
            .WithMany()
            .HasForeignKey(l => new { l.DistributionId, l.Mode })
            .HasPrincipalKey(d => new { d.Id, d.Mode })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.DistributionId);

        // BeneficiaryId is a bare Guid into Beneficiaries - no FK, mirroring FR-INT-INV-001's own
        // cross-module rule.
        builder.HasIndex(l => l.BeneficiaryId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
