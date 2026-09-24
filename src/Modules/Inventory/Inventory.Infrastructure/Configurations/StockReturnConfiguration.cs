using BuildingBlocks;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Distribution;
using Inventory.Domain.Returns;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

internal sealed class StockReturnConfiguration : IEntityTypeConfiguration<StockReturn>
{
    public void Configure(EntityTypeBuilder<StockReturn> builder)
    {
        // Direction = 1 (FromBeneficiary) requires BeneficiaryId set and SupplierId null;
        // Direction = 2 (ToSupplier) requires the opposite - matching the source's own
        // CK_Ret_DirectionParty, enforced here as well as at construction.
        builder.ToTable("StockReturns", t => t.HasCheckConstraint(
            "CK_Returns_DirectionParty",
            "(\"Direction\" = 1 AND \"BeneficiaryId\" IS NOT NULL AND \"SupplierId\" IS NULL) "
            + "OR (\"Direction\" = 2 AND \"SupplierId\" IS NOT NULL AND \"BeneficiaryId\" IS NULL)"));
        builder.ConfigureEntityConventions();

        builder.Property(r => r.ReturnNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.ReturnNumber).IsUnique();

        builder.Property(r => r.Direction).HasConversion<byte>();
        builder.Property(r => r.Reason).HasMaxLength(500).IsRequired();
        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.Notes).HasMaxLength(500);
        builder.Property(r => r.CancelReason).HasMaxLength(500);

        // split-sup-ben Phase 3/D-SPL-6: HasOne<Beneficiary>() stays (Phase 4's own job - both
        // ends are still in `inv` until then). NO HasOne<Supplier>() anymore - Supplier now lives
        // in its own `sup` schema; SupplierId is a bare Guid, existence checked via
        // ISupplierDirectory. The SPLITSUP migration drops the FK this configuration used to
        // declare (`FK_StockReturns_Suppliers_SupplierId`).
        builder.HasOne<Beneficiary>().WithMany().HasForeignKey(r => r.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Distribution>().WithMany().HasForeignKey(r => r.SourceDistributionId).OnDelete(DeleteBehavior.Restrict);

        // PerformedByEmployeeId is a bare Guid, no FK to Hr - FR-INT-INV-001.
        // split-sup-ben Phase 3: the FK-convention index for SupplierId (`IX_StockReturns_SupplierId`)
        // is kept explicitly, same reasoning as StockReceiptConfiguration's own identical case.
        builder.HasIndex(r => r.SupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
