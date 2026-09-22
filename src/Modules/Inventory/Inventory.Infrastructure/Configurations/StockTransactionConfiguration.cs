using BuildingBlocks;
using Inventory.Domain.Batches;
using Inventory.Domain.Products;
using Inventory.Domain.Stock;
using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>
/// FR-TRX-003. The one insert-only ledger. No <c>ConfigureEntityConventions</c>'s
/// <c>IgnoreDomainEvents</c> concern applies any differently here, but note the deliberate
/// absence of an <c>xmin</c> concurrency token - nothing ever updates a row once written, so
/// there is nothing to protect against a lost update. Database-enforced immutability
/// (<c>REVOKE UPDATE, DELETE</c> plus a <c>BEFORE UPDATE OR DELETE</c> trigger that raises,
/// plan §2.4) is this session's own migration, applied via raw SQL in its <c>Up()</c> - EF's
/// fluent configuration API has no first-class way to express either.
/// </summary>
internal sealed class StockTransactionConfiguration : IEntityTypeConfiguration<StockTransaction>
{
    public void Configure(EntityTypeBuilder<StockTransaction> builder)
    {
        builder.ToTable("StockTransactions");
        builder.ConfigureEntityConventions();

        builder.Property(t => t.Quantity).HasPrecision(18, 3);
        builder.Property(t => t.TransactionType).HasConversion<byte>();
        builder.Property(t => t.SourceDocumentType).HasMaxLength(50).IsRequired();

        builder.HasOne<Product>().WithMany().HasForeignKey(t => t.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(t => t.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductBatch>().WithMany().HasForeignKey(t => t.BatchId).OnDelete(DeleteBehavior.Restrict);

        // Self-reference to the transaction this one reverses (N6's cancellation shape) - bare
        // FK, no navigation collection back (nothing needs "every reversal of me").
        builder.HasOne<StockTransaction>().WithMany().HasForeignKey(t => t.ReversalOfTransactionId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => new { t.ProductId, t.WarehouseId, t.BatchId });

        // Deliberately not a foreign key (design doc §3) - SourceDocumentType names one of six
        // different document tables, a polymorphic reference EF cannot span.
        builder.HasIndex(t => new { t.SourceDocumentType, t.SourceDocumentId });
    }
}
