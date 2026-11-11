using BuildingBlocks;
using Inventory.Domain.Attachments;
using Inventory.Domain.Batches;
using Inventory.Domain.Lookups;
using Inventory.Domain.Products;
using Inventory.Domain.StockCounts;
using Inventory.Domain.StockEntries;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>INV2 plan §2.1/§2.2. The CHECK constraints repeat <c>StockEntry.ValidateHeader</c> in the database: the
/// type ↔ purpose pairing, the warehouses each type needs, and the party each purpose needs. Party and employee ids are
/// bare Guids into other schemas (no FK, D-SPL-6).</summary>
internal sealed class StockEntryConfiguration : IEntityTypeConfiguration<StockEntry>
{
    public void Configure(EntityTypeBuilder<StockEntry> builder)
    {
        builder.ToTable("StockEntries", t =>
        {
            t.HasCheckConstraint("CK_StockEntries_TypePurpose",
                "(\"EntryType\" = 1 AND \"Purpose\" IN (1, 2, 3, 4)) OR (\"EntryType\" = 2 AND \"Purpose\" IN (10, 11, 12, 13, 14)) "
                + "OR (\"EntryType\" = 3 AND \"Purpose\" = 20)");
            t.HasCheckConstraint("CK_StockEntries_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_StockEntries_Warehouses",
                "(\"EntryType\" = 1 AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL) "
                + "OR (\"EntryType\" = 2 AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NULL) "
                + "OR (\"EntryType\" = 3 AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NOT NULL "
                + "AND \"SourceWarehouseId\" <> \"TargetWarehouseId\")");
            t.HasCheckConstraint("CK_StockEntries_Party",
                "(\"Purpose\" NOT IN (2, 12) OR \"SupplierId\" IS NOT NULL) "
                + "AND (\"Purpose\" NOT IN (3, 10) OR \"FamilyId\" IS NOT NULL) "
                + "AND (\"Purpose\" NOT IN (4, 11) OR \"KitchenId\" IS NOT NULL) "
                + "AND (\"Purpose\" NOT IN (13, 14) OR (\"Reason\" IS NOT NULL AND btrim(\"Reason\") <> ''))");
            // Review F1: DS-A's source invariant (Supplier exactly when a source supplier is set), Issue/Family only.
            t.HasCheckConstraint("CK_StockEntries_StockSource",
                "(\"StockSource\" IS NULL AND \"StockSourceSupplierId\" IS NULL) OR (\"Purpose\" = 10 AND \"StockSource\" BETWEEN 0 AND 2 "
                + "AND ((\"StockSource\" = 1) = (\"StockSourceSupplierId\" IS NOT NULL)))");
            // Review F2: optional links per purpose (a PO may link a Purchase or a Donation - P4).
            t.HasCheckConstraint("CK_StockEntries_Links",
                "(\"PurchaseOrderId\" IS NULL OR \"Purpose\" IN (1, 2)) AND (\"KitchenRequestId\" IS NULL OR \"Purpose\" = 11) "
                + "AND (\"SourceEntryId\" IS NULL OR \"Purpose\" IN (3, 14))");
            // Review F3: a kitchen return always points at Kitchen's return.
            t.HasCheckConstraint("CK_StockEntries_KitchenReturnRef",
                "\"Purpose\" <> 4 OR (\"ExternalRefType\" IS NOT NULL AND \"ExternalRefId\" IS NOT NULL)");
        });
        builder.ConfigureEntityConventions();

        builder.Property(e => e.Number).HasMaxLength(StockEntry.NumberMaxLength).IsRequired();
        builder.HasIndex(e => e.Number).IsUnique();
        builder.Property(e => e.EntryType).HasConversion<byte>();
        builder.Property(e => e.Purpose).HasConversion<byte>();
        builder.Property(e => e.Status).HasConversion<byte>();
        builder.Property(e => e.StockSource).HasConversion<byte?>();
        builder.Property(e => e.Reason).HasMaxLength(StockEntry.ReasonMaxLength);
        builder.Property(e => e.ReferenceNumber).HasMaxLength(100);
        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.CancelReason).HasMaxLength(500);
        builder.Property(e => e.ExternalRefType).HasMaxLength(40);
        builder.Property(e => e.ExternalRefNumber).HasMaxLength(40);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(e => e.SourceWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(e => e.TargetWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Inventory.Domain.Purchasing.PurchaseOrder>().WithMany().HasForeignKey(e => e.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ContributionKind>().WithMany().HasForeignKey(e => e.ContributionKindId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockEntry>().WithMany().HasForeignKey(e => e.SourceEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockEntry>().WithMany().HasForeignKey(e => e.AmendedFromId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => e.Status);
        builder.HasIndex(e => new { e.EntryType, e.PostingDate });
        builder.HasIndex(e => e.FamilyId).HasFilter("\"FamilyId\" IS NOT NULL");
        builder.HasIndex(e => e.SupplierId).HasFilter("\"SupplierId\" IS NOT NULL");
        builder.HasIndex(e => e.KitchenId).HasFilter("\"KitchenId\" IS NOT NULL");
        builder.HasIndex(e => e.SeasonId);
        // Review D-F2: the old UX_KitchenReturnReceipts (SourceReturnId, WarehouseId) idempotency backstop, kept: one live
        // entry per external document and target warehouse (a cancelled one, or its amendment's source, is history).
        builder.HasIndex(e => new { e.ExternalRefType, e.ExternalRefId, e.TargetWarehouseId }, "UX_StockEntries_ExternalRef_Live")
            .IsUnique().HasFilter("\"ExternalRefId\" IS NOT NULL AND \"IsActive\" AND \"Status\" <> 4");
        builder.HasIndex(e => e.SourceEntryId, "IX_StockEntries_SourceEntryId").HasFilter("\"SourceEntryId\" IS NOT NULL");

        // Review D-F7: one live automatic Loss per short-received transfer.
        builder.HasIndex(e => e.SourceEntryId, "UX_StockEntries_TransitLoss_Live")
            .IsUnique().HasFilter("\"Purpose\" = 14 AND \"SourceEntryId\" IS NOT NULL AND \"Status\" <> 4");

        // Review F11: one live amendment per cancelled entry (a deleted amendment draft frees it).
        builder.HasIndex(e => e.AmendedFromId).IsUnique().HasFilter("\"AmendedFromId\" IS NOT NULL AND \"IsActive\"");

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class StockEntryItemConfiguration : IEntityTypeConfiguration<StockEntryItem>
{
    public void Configure(EntityTypeBuilder<StockEntryItem> builder)
    {
        builder.ToTable("StockEntryItems", t =>
        {
            t.HasCheckConstraint("CK_StockEntryItems_Quantity", "\"Quantity\" > 0");
            t.HasCheckConstraint("CK_StockEntryItems_Received", "\"ReceivedQuantity\" IS NULL OR (\"ReceivedQuantity\" >= 0 AND \"ReceivedQuantity\" <= \"Quantity\")");
            t.HasCheckConstraint("CK_StockEntryItems_LineNo", "\"LineNo\" >= 1");
            t.HasCheckConstraint("CK_StockEntryItems_Override", "NOT \"IsBatchOverridden\" OR \"BatchId\" IS NOT NULL");
        });
        builder.ConfigureEntityConventions();

        builder.Property(i => i.Quantity).HasPrecision(18, 3);
        builder.Property(i => i.ReceivedQuantity).HasPrecision(18, 3);
        builder.Property(i => i.UnitValue).HasPrecision(18, 2);
        builder.Property(i => i.BatchNumber).HasMaxLength(50);
        builder.Property(i => i.Notes).HasMaxLength(500);

        builder.HasOne<StockEntry>().WithMany().HasForeignKey(i => i.EntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);
        // UOM: the line's unit (nullable in the model only until the line rules resolve it; NOT NULL in the database).
        builder.Property(i => i.UnitOfMeasureId).IsRequired();
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(i => i.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.EntryId, i.LineNo });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class StockCountConfiguration : IEntityTypeConfiguration<StockCount>
{
    public void Configure(EntityTypeBuilder<StockCount> builder)
    {
        builder.ToTable("StockCounts", t =>
        {
            t.HasCheckConstraint("CK_StockCounts_Status", "\"Status\" BETWEEN 1 AND 3");
            t.HasCheckConstraint("CK_StockCounts_Reason", "\"Reason\" BETWEEN 1 AND 8");
            t.HasCheckConstraint("CK_StockCounts_Opening", "\"IsOpening\" = (\"Reason\" = 8)");
        });
        builder.ConfigureEntityConventions();

        builder.Property(c => c.Number).HasMaxLength(StockCount.NumberMaxLength).IsRequired();
        builder.HasIndex(c => c.Number).IsUnique();
        builder.Property(c => c.Status).HasConversion<byte>();
        builder.Property(c => c.Reason).HasConversion<byte>();
        builder.Property(c => c.ReasonText).HasMaxLength(500);
        builder.Property(c => c.Notes).HasMaxLength(1000);
        builder.Property(c => c.CancelReason).HasMaxLength(500);

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(c => c.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.Status);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class StockCountItemConfiguration : IEntityTypeConfiguration<StockCountItem>
{
    public void Configure(EntityTypeBuilder<StockCountItem> builder)
    {
        builder.ToTable("StockCountItems", t => t.HasCheckConstraint(
            "CK_StockCountItems_Quantities", "\"SystemQuantity\" >= 0 AND (\"CountedQuantity\" IS NULL OR \"CountedQuantity\" >= 0)"));
        builder.ConfigureEntityConventions();

        builder.Property(i => i.SystemQuantity).HasPrecision(18, 3);
        builder.Property(i => i.CountedQuantity).HasPrecision(18, 3);
        builder.Property(i => i.UnitValue).HasPrecision(18, 2);
        builder.Property(i => i.BatchNumber).HasMaxLength(50);

        builder.HasOne<StockCount>().WithMany().HasForeignKey(i => i.CountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        // UOM: the row's unit.
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(i => i.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.ToTable("Attachments", t =>
        {
            t.HasCheckConstraint("CK_Attachments_OwnerType", "\"OwnerType\" BETWEEN 1 AND 2");
            t.HasCheckConstraint("CK_Attachments_Kind", "\"Kind\" BETWEEN 1 AND 3");
        });
        builder.ConfigureEntityConventions();

        builder.Property(a => a.OwnerType).HasConversion<byte>();
        builder.Property(a => a.Kind).HasConversion<byte>();
        builder.Property(a => a.OriginalName).HasMaxLength(Attachment.OriginalNameMaxLength).IsRequired();
        builder.Property(a => a.RelativePath).HasMaxLength(500).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Sha256).HasMaxLength(64);
        builder.HasIndex(a => new { a.OwnerType, a.OwnerId });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
