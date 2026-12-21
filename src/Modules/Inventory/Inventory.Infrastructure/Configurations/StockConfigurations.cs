using BuildingBlocks;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Items;
using Inventory.Domain.Lookups;
using Inventory.Domain.Purchasing;
using Inventory.Domain.Stock;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>INV3 (ERD §5): one row per (item, warehouse); ActualQty ≥ 0 is the backstop of D5. No IAuditable - the
/// ledger is the history.</summary>
internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("StockBalances", t => t.HasCheckConstraint("CK_StockBalances_ActualQty", "\"ActualQty\" >= 0"));
        builder.HasKey(b => new { b.ItemId, b.WarehouseId });
        builder.Property(b => b.ActualQty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(b => b.ValuationRate).HasPrecision(18, MovingAverage.RateScale);
        builder.Property(b => b.StockValue).HasPrecision(18, MovingAverage.ValueScale);
        builder.Ignore(b => b.Current);
        builder.HasOne<Item>().WithMany().HasForeignKey(b => b.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(b => b.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => b.WarehouseId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>INV3 (ERD §5): the insert-only ledger (trigger + REVOKE in the migration). No IsActive, no xmin.</summary>
internal sealed class StockLedgerEntryConfiguration : IEntityTypeConfiguration<StockLedgerEntry>
{
    public void Configure(EntityTypeBuilder<StockLedgerEntry> builder)
    {
        builder.ToTable("StockLedgerEntries", t =>
            t.HasCheckConstraint("CK_StockLedgerEntries_VoucherType", "\"VoucherType\" BETWEEN 1 AND 9"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.VoucherType).HasConversion<byte>();
        builder.Property(e => e.VoucherNo).HasMaxLength(40).IsRequired();
        builder.Property(e => e.ActualQty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(e => e.QtyAfter).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(e => e.IncomingRate).HasPrecision(18, MovingAverage.RateScale);
        builder.Property(e => e.ValuationRate).HasPrecision(18, MovingAverage.RateScale);
        builder.Property(e => e.StockValueDifference).HasPrecision(18, MovingAverage.ValueScale);
        builder.Property(e => e.StockValueAfter).HasPrecision(18, MovingAverage.ValueScale);
        builder.HasOne<Item>().WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLedgerEntry>().WithMany().HasForeignKey(e => e.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.ItemId, e.WarehouseId, e.PostingDate, e.CreatedAtUtc });
        builder.HasIndex(e => new { e.VoucherType, e.VoucherId });
        builder.HasIndex(e => e.PostingDate);
        builder.HasIndex(e => e.ReversalOfId).IsUnique().HasFilter("\"ReversalOfId\" IS NOT NULL");
    }
}

/// <summary>INV3 (ERD §5): the document header and its CHECKs.</summary>
internal sealed class StockDocumentConfiguration : IEntityTypeConfiguration<StockDocument>
{
    public void Configure(EntityTypeBuilder<StockDocument> builder)
    {
        builder.ToTable("StockDocuments", t =>
        {
            t.HasCheckConstraint("CK_Doc_Type", "\"DocType\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Doc_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_Doc_Warehouses",
                "(\"DocType\" IN (1, 5) AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL)"
                + " OR (\"DocType\" = 2 AND NOT \"IsReturn\" AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL)"
                + " OR (\"DocType\" = 2 AND \"IsReturn\" AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NULL)"
                + " OR (\"DocType\" = 3 AND NOT \"IsReturn\" AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NULL)"
                + " OR (\"DocType\" = 3 AND \"IsReturn\" AND \"SourceWarehouseId\" IS NULL AND \"TargetWarehouseId\" IS NOT NULL)"
                + " OR (\"DocType\" = 4 AND \"SourceWarehouseId\" IS NOT NULL AND \"TargetWarehouseId\" IS NOT NULL AND \"SourceWarehouseId\" <> \"TargetWarehouseId\")");
            t.HasCheckConstraint("CK_Doc_InTransit", "\"Status\" <> 3 OR \"DocType\" = 4");
            t.HasCheckConstraint("CK_Doc_Return", "(NOT \"IsReturn\" OR \"DocType\" IN (2, 3)) AND \"IsReturn\" = (\"ReturnAgainstId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_Doc_Receipt",
                "(\"DocType\" = 2 AND NOT \"IsReturn\" AND \"SupplierId\" IS NOT NULL AND \"ReceiptKind\" IS NOT NULL)"
                + " OR ((\"DocType\" <> 2 OR \"IsReturn\") AND \"ReceiptKind\" IS NULL)");
            t.HasCheckConstraint("CK_Doc_Issue",
                "\"DocType\" <> 3 OR \"IsReturn\""
                + " OR (\"IssueTo\" = 1 AND \"FamilyId\" IS NOT NULL) OR (\"IssueTo\" = 2 AND \"ExternalRefType\" IS NOT NULL)"
                + " OR (\"IssueTo\" = 3 AND \"Reason\" IS NOT NULL) OR (\"IssueTo\" = 4 AND \"SupplierId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_Doc_Adjustment", "\"DocType\" <> 5 OR \"Reason\" IS NOT NULL");
        });
        builder.ConfigureEntityConventions();
        builder.Property(d => d.Number).HasMaxLength(40).IsRequired();
        builder.HasIndex(d => d.Number).IsUnique();
        builder.Property(d => d.DocType).HasConversion<byte>();
        builder.Property(d => d.Status).HasConversion<byte>();
        builder.Property(d => d.ReceiptKind).HasConversion<byte?>();
        builder.Property(d => d.IssueTo).HasConversion<byte?>();
        builder.Property(d => d.ExternalRefType).HasMaxLength(50);
        builder.Property(d => d.ExternalRefNumber).HasMaxLength(50);
        builder.Property(d => d.Reason).HasMaxLength(500);
        builder.Property(d => d.ShortfallReason).HasMaxLength(500);
        builder.Property(d => d.ReferenceNumber).HasMaxLength(100);
        builder.Property(d => d.Notes).HasMaxLength(2000);
        builder.Property(d => d.CancelReason).HasMaxLength(500);
        builder.Ignore(d => d.OutWarehouseId);
        builder.Ignore(d => d.PrimaryWarehouseId);
        builder.Ignore(d => d.VoucherType);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(d => d.SourceWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(d => d.TargetWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseOrder>().WithMany().HasForeignKey(d => d.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(d => d.ReturnAgainstId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(d => d.AmendedFromId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => new { d.ExternalRefType, d.ExternalRefId }, "UX_Doc_ExternalRef_Live")
            .IsUnique().HasFilter("\"ExternalRefId\" IS NOT NULL AND \"Status\" <> 4 AND \"IsActive\"");
        builder.HasIndex(d => d.AmendedFromId, "UX_Doc_Amend").IsUnique().HasFilter("\"AmendedFromId\" IS NOT NULL AND \"IsActive\"");
        builder.HasIndex(d => new { d.DocType, d.Status, d.PostingDate });
        builder.HasIndex(d => d.SupplierId);
        // KV2 (V2): kitchen documents are found by their production line (the line card, the delete preview).
        builder.HasIndex(d => d.KitchenLineId);
        builder.HasIndex(d => d.FamilyId);
        builder.HasIndex(d => d.BeneficiaryId);
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class StockDocumentItemConfiguration : IEntityTypeConfiguration<StockDocumentItem>
{
    public void Configure(EntityTypeBuilder<StockDocumentItem> builder)
    {
        builder.ToTable("StockDocumentItems", t =>
        {
            t.HasCheckConstraint("CK_DocItems_Factor", "\"ConversionFactor\" > 0");
            t.HasCheckConstraint("CK_DocItems_Qty", "\"Qty\" >= 0");
            t.HasCheckConstraint("CK_DocItems_Received", "\"ReceivedQty\" IS NULL OR (\"ReceivedQty\" >= 0 AND \"ReceivedQty\" <= \"Qty\")");
            t.HasCheckConstraint("CK_DocItems_Counts", "(\"SystemQty\" IS NULL OR \"SystemQty\" >= 0) AND (\"CountedQty\" IS NULL OR \"CountedQty\" >= 0)");
        });
        builder.ConfigureEntityConventions();
        builder.Property(i => i.Qty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(i => i.ConversionFactor).HasPrecision(28, 10);
        builder.Property(i => i.StockQty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(i => i.Rate).HasPrecision(18, MovingAverage.RateScale);
        builder.Property(i => i.ValuationRate).HasPrecision(18, MovingAverage.RateScale);
        builder.Property(i => i.Amount).HasPrecision(18, MovingAverage.ValueScale);
        builder.Property(i => i.SystemQty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(i => i.CountedQty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(i => i.ReceivedQty).HasPrecision(18, MovingAverage.QtyScale);
        builder.Property(i => i.SerialNumbers).HasColumnType("jsonb");
        builder.Property(i => i.UnitIds).HasColumnType("jsonb");
        builder.Property(i => i.Notes).HasMaxLength(500);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(i => i.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Item>().WithMany().HasForeignKey(i => i.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(i => i.UomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocumentItem>().WithMany().HasForeignKey(i => i.ReturnAgainstLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(i => i.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.DocumentId, i.LineNo }).IsUnique();
        builder.HasIndex(i => i.ItemId);
        builder.HasIndex(i => i.NeedId).HasFilter("\"NeedId\" IS NOT NULL"); // NWF: the need → issue link
        builder.Property<uint>("xmin").IsRowVersion();
    }
}

/// <summary>INV3 (ERD §5): one table for document and lending files (LendingAttachments merged in).</summary>
internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.ToTable("Attachments", t =>
        {
            t.HasCheckConstraint("CK_Attachments_OwnerType", "\"OwnerType\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_Attachments_Kind", "\"Kind\" BETWEEN 1 AND 5");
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
