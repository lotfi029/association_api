using BuildingBlocks;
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

        // split-sup-ben Phase 3/4, D-SPL-6: NO HasOne<Supplier>()/HasOne<Beneficiary>() anymore -
        // both now live in their own schemas (`sup`/`ben`); SupplierId/BeneficiaryId are bare
        // Guids, existence checked via ISupplierDirectory/IBeneficiaryDirectory. SPLITSUP/SPLITBEN
        // drop the FKs this configuration used to declare (`FK_StockReturns_Suppliers_SupplierId`,
        // `FK_StockReturns_Beneficiaries_BeneficiaryId`).
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Distribution>().WithMany().HasForeignKey(r => r.SourceDistributionId).OnDelete(DeleteBehavior.Restrict);

        // PerformedByEmployeeId is a bare Guid, no FK to Hr - FR-INT-INV-001.
        // The FK-convention indexes for SupplierId/BeneficiaryId are kept explicitly -
        // ApplySupplierFilter/the supplier-history report and ConfirmReturn's own
        // returned-so-far history check still query these columns.
        builder.HasIndex(r => r.SupplierId);
        builder.HasIndex(r => r.BeneficiaryId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
