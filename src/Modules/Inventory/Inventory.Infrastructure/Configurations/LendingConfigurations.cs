using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.Lending;
using Inventory.Domain.Products;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>LR (plan §4.2, ERD). PascalCase tables like the rest of <c>inv</c> (N1). <c>FamilyId</c> / <c>BeneficiaryId</c> /
/// <c>NeedLineId</c> / <c>SupplierId</c> / employee ids are bare Guids into other modules - no cross-schema FK (D-SPL-6).</summary>
internal sealed class LendableUnitConfiguration : IEntityTypeConfiguration<LendableUnit>
{
    public void Configure(EntityTypeBuilder<LendableUnit> builder)
    {
        builder.ToTable("LendableUnits", t =>
        {
            // Owner review R8: OnLoan ⇒ no warehouse; Available / UnderMaintenance ⇒ a warehouse; the others free.
            t.HasCheckConstraint(
                "CK_LendableUnits_Warehouse",
                "(\"Status\" <> 2 OR \"WarehouseId\" IS NULL) AND (\"Status\" NOT IN (1, 3) OR \"WarehouseId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_LendableUnits_Status", "\"Status\" BETWEEN 1 AND 6");
            t.HasCheckConstraint("CK_LendableUnits_Condition", "\"Condition\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_LendableUnits_TimesLent", "\"TimesLent\" >= 0");
        });
        builder.ConfigureEntityConventions();

        builder.Property(u => u.UnitNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(u => u.UnitNumber).IsUnique();
        builder.Property(u => u.SerialNumber).HasMaxLength(100);
        builder.HasIndex(u => new { u.ProductId, u.SerialNumber }, "UX_LendableUnits_ProductSerial")
            .IsUnique().HasFilter("\"SerialNumber\" IS NOT NULL AND \"Status\" <> 6");
        builder.Property(u => u.Status).HasConversion<byte>();
        builder.Property(u => u.Condition).HasConversion<byte>();
        builder.Property(u => u.UnitValue).HasPrecision(18, 2);
        builder.Property(u => u.Notes).HasMaxLength(500);

        builder.HasOne<Product>().WithMany().HasForeignKey(u => u.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(u => u.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(u => u.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        // INV2-S5: SourceReceiptId keeps the old receipt id (its row lives in inv_legacy); no foreign key any more.
        builder.HasIndex(u => u.SourceReceiptId);

        // INV2 §2.1: the receipt entry that brought the unit in (S5 backfills it from SourceReceiptId).
        builder.HasOne<Inventory.Domain.StockEntries.StockEntry>().WithMany().HasForeignKey(u => u.SourceEntryId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(u => new { u.ProductId, u.Status });
        builder.HasIndex(u => new { u.WarehouseId, u.Status });
        builder.HasIndex(u => u.SupplierId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>ERD §3: insert-only (the migration adds the trigger and the REVOKE). No xmin - nothing updates a row.</summary>
internal sealed class LendableUnitEventConfiguration : IEntityTypeConfiguration<LendableUnitEvent>
{
    public void Configure(EntityTypeBuilder<LendableUnitEvent> builder)
    {
        builder.ToTable("LendableUnitEvents");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.EventType).HasConversion<byte>();
        builder.Property(e => e.StatusBefore).HasConversion<byte?>();
        builder.Property(e => e.StatusAfter).HasConversion<byte>();
        builder.Property(e => e.ConditionBefore).HasConversion<byte?>();
        builder.Property(e => e.ConditionAfter).HasConversion<byte>();
        builder.Property(e => e.DocumentType).HasMaxLength(40);
        builder.Property(e => e.DocumentNumber).HasMaxLength(30);
        builder.Property(e => e.Note).HasMaxLength(1000);

        builder.HasOne<LendableUnit>().WithMany().HasForeignKey(e => e.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.UnitId, e.OccurredAtUtc });
        builder.HasIndex(e => e.FamilyId);
    }
}

internal sealed class LendingConfiguration : IEntityTypeConfiguration<Lending>
{
    public void Configure(EntityTypeBuilder<Lending> builder)
    {
        builder.ToTable("Lendings", t =>
        {
            // D4b: Fixed ⇒ a date on or after the lending date; Open ⇒ none.
            t.HasCheckConstraint(
                "CK_Lendings_Period",
                "(\"PeriodType\" = 1 AND \"ExpectedReturnDate\" IS NOT NULL AND \"ExpectedReturnDate\" >= \"LentOn\") " +
                "OR (\"PeriodType\" = 2 AND \"ExpectedReturnDate\" IS NULL)");
            t.HasCheckConstraint("CK_Lendings_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Lendings_ActualEnd", "\"ActualEndDate\" IS NULL OR \"ActualEndDate\" >= \"LentOn\"");
        });
        builder.ConfigureEntityConventions();

        builder.Property(l => l.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(l => l.Number).IsUnique();
        builder.Property(l => l.Purpose).HasMaxLength(Lending.PurposeMax).IsRequired();
        builder.Property(l => l.PeriodType).HasConversion<byte>();
        builder.Property(l => l.Status).HasConversion<byte>();
        builder.Property(l => l.ReceiverName).HasMaxLength(150).IsRequired();
        builder.Property(l => l.ReceiverNationalId).HasMaxLength(20);
        builder.Property(l => l.ReceiverPhone).HasMaxLength(30);
        builder.Property(l => l.CancelReason).HasMaxLength(500);
        builder.Property(l => l.Notes).HasMaxLength(1000);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(l => l.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.FamilyId, l.Status });
        builder.HasIndex(l => l.BeneficiaryId);
        builder.HasIndex(l => l.NeedLineId);
        builder.HasIndex(l => new { l.WarehouseId, l.Status });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LendingItemConfiguration : IEntityTypeConfiguration<LendingItem>
{
    public void Configure(EntityTypeBuilder<LendingItem> builder)
    {
        builder.ToTable("LendingItems");
        builder.ConfigureEntityConventions();
        builder.Property(i => i.ConditionOut).HasConversion<byte>();
        builder.Property(i => i.Outcome).HasConversion<byte?>();
        builder.Property(i => i.NotesOut).HasMaxLength(500);

        builder.HasOne<Lending>().WithMany().HasForeignKey(i => i.LendingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LendableUnit>().WithMany().HasForeignKey(i => i.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LendingReturn>().WithMany().HasForeignKey(i => i.ReturnId).OnDelete(DeleteBehavior.Restrict);

        // D-L9: a unit can't be on two open (handed-over, unclosed) loans. Drafts may share a unit - the handover CAS decides.
        builder.HasIndex(i => i.UnitId, "UX_LendingItems_OpenUnit").IsUnique()
            .HasFilter("\"ClosedAtUtc\" IS NULL AND \"HandedOverAtUtc\" IS NOT NULL");
        builder.HasIndex(i => i.LendingId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LendingPeriodChangeConfiguration : IEntityTypeConfiguration<LendingPeriodChange>
{
    public void Configure(EntityTypeBuilder<LendingPeriodChange> builder)
    {
        builder.ToTable("LendingPeriodChanges");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.ChangeType).HasConversion<byte>();
        builder.Property(c => c.OldPeriodType).HasConversion<byte>();
        builder.Property(c => c.NewPeriodType).HasConversion<byte>();
        builder.Property(c => c.Reason).HasMaxLength(LendingPeriodChange.ReasonMax).IsRequired();
        builder.HasOne<Lending>().WithMany().HasForeignKey(c => c.LendingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.LendingId, c.AtUtc });
    }
}

internal sealed class LendingReturnConfiguration : IEntityTypeConfiguration<LendingReturn>
{
    public void Configure(EntityTypeBuilder<LendingReturn> builder)
    {
        builder.ToTable("LendingReturns");
        builder.ConfigureEntityConventions();
        builder.Property(r => r.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.Number).IsUnique();
        builder.Property(r => r.ReturnedByName).HasMaxLength(LendingReturn.NameMax).IsRequired();
        builder.Property(r => r.Notes).HasMaxLength(1000);
        builder.HasOne<Lending>().WithMany().HasForeignKey(r => r.LendingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.LendingId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class LendingReturnItemConfiguration : IEntityTypeConfiguration<LendingReturnItem>
{
    public void Configure(EntityTypeBuilder<LendingReturnItem> builder)
    {
        builder.ToTable("LendingReturnItems");
        builder.ConfigureEntityConventions();
        builder.Property(i => i.ConditionIn).HasConversion<byte>();
        builder.Property(i => i.Outcome).HasConversion<byte>();
        builder.Property(i => i.NotesIn).HasMaxLength(500);
        builder.HasOne<LendingReturn>().WithMany().HasForeignKey(i => i.ReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LendingItem>().WithMany().HasForeignKey(i => i.LendingItemId).OnDelete(DeleteBehavior.Restrict);

        // ERD §2: a lending line is closed once.
        builder.HasIndex(i => i.LendingItemId).IsUnique();
    }
}

internal sealed class RetirementRequestConfiguration : IEntityTypeConfiguration<RetirementRequest>
{
    public void Configure(EntityTypeBuilder<RetirementRequest> builder)
    {
        builder.ToTable("RetirementRequests", t =>
        {
            t.HasCheckConstraint("CK_RetirementRequests_Decider", "\"DecidedByEmployeeId\" IS NULL OR \"DecidedByEmployeeId\" <> \"RequestedByEmployeeId\"");
            t.HasCheckConstraint("CK_RetirementRequests_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_RetirementRequests_Reason", "\"Reason\" BETWEEN 1 AND 6");
        });
        builder.ConfigureEntityConventions();
        builder.Property(r => r.Number).HasMaxLength(20).IsRequired();
        builder.HasIndex(r => r.Number).IsUnique();
        builder.Property(r => r.Reason).HasConversion<byte>();
        builder.Property(r => r.DisposalMethod).HasConversion<byte?>();
        builder.Property(r => r.Status).HasConversion<byte>();
        builder.Property(r => r.Details).HasMaxLength(RetirementRequest.TextMax);
        builder.Property(r => r.DecisionNote).HasMaxLength(RetirementRequest.TextMax);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LendingReturn>().WithMany().HasForeignKey(r => r.SourceReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.WarehouseId, r.Status });
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class RetirementRequestItemConfiguration : IEntityTypeConfiguration<RetirementRequestItem>
{
    public void Configure(EntityTypeBuilder<RetirementRequestItem> builder)
    {
        // ERD §2: a unit line XOR a quantity line.
        builder.ToTable("RetirementRequestItems", t => t.HasCheckConstraint(
            "CK_RetirementRequestItems_Kind",
            "(\"UnitId\" IS NOT NULL AND \"ProductId\" IS NULL AND \"BatchId\" IS NULL AND \"Quantity\" IS NULL) " +
            "OR (\"UnitId\" IS NULL AND \"ProductId\" IS NOT NULL AND \"BatchId\" IS NOT NULL AND \"Quantity\" > 0)"));
        builder.ConfigureEntityConventions();
        builder.Property(i => i.Quantity).HasPrecision(18, 3);
        builder.Property(i => i.UnitValueSnapshot).HasPrecision(18, 2);
        builder.Property(i => i.PreviousUnitStatus).HasConversion<byte?>();
        builder.HasOne<RetirementRequest>().WithMany().HasForeignKey(i => i.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LendableUnit>().WithMany().HasForeignKey(i => i.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => i.RequestId);
    }
}

internal sealed class LendingAttachmentConfiguration : IEntityTypeConfiguration<LendingAttachment>
{
    public void Configure(EntityTypeBuilder<LendingAttachment> builder)
    {
        builder.ToTable("LendingAttachments");
        builder.ConfigureEntityConventions();
        builder.Property(a => a.OwnerType).HasConversion<byte>();
        builder.Property(a => a.Kind).HasConversion<byte>();
        builder.Property(a => a.OriginalName).HasMaxLength(255).IsRequired();
        builder.Property(a => a.RelativePath).HasMaxLength(500).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Sha256).HasMaxLength(64).IsRequired();
        builder.HasIndex(a => new { a.OwnerType, a.OwnerId });
    }
}
