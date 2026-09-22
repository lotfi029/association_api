using BuildingBlocks;
using Inventory.Domain.Beneficiaries;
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

        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(d => d.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(d => d.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => d.BeneficiaryId);

        // IssuedByEmployeeId is a bare Guid, no FK to Hr - FR-INT-INV-001. ProofFileId is a bare,
        // unconstrained Guid? in N1 - see the entity's own doc comment.

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
