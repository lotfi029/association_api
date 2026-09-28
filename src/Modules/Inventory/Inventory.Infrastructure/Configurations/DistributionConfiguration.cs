using BuildingBlocks;
using Inventory.Domain.Distribution;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class DistributionConfiguration : IEntityTypeConfiguration<Distribution>
{
    public void Configure(EntityTypeBuilder<Distribution> builder)
    {
        builder.ToTable("Distributions");
        builder.ConfigureEntityConventions();

        builder.Property(d => d.DistributionNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(d => d.DistributionNumber).IsUnique();

        builder.Property(d => d.Status).HasConversion<byte>();
        builder.Property(d => d.EntitlementOverrideReason).HasMaxLength(500);
        builder.Property(d => d.CancelReason).HasMaxLength(500);
        builder.Property(d => d.Notes).HasMaxLength(500);

        // DS-A (A3): byte like Status; existing rows migrate to 0 (Any), so their behaviour is unchanged.
        builder.Property(d => d.Source).HasConversion<byte>();
        builder.HasIndex(d => d.SourceSupplierId);

        // split-sup-ben Phase 4/D-SPL-6: NO HasOne<Beneficiary>() here anymore - Beneficiary now
        // lives in its own `ben` schema; BeneficiaryId is a bare Guid, existence checked via
        // IBeneficiaryDirectory. The SPLITBEN migration drops the FK this configuration used to
        // declare (`FK_Distributions_Beneficiaries_BeneficiaryId`). This index was already
        // explicit (not FK-convention-only), so it survives the FK's removal unchanged.
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(d => d.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => d.BeneficiaryId);

        // IssuedByEmployeeId is a bare Guid, no FK to Hr - FR-INT-INV-001. ProofFileId is a bare,
        // unconstrained Guid? in N1 - see the entity's own doc comment.

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
