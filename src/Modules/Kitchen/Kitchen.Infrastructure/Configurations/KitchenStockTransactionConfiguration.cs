using BuildingBlocks;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>Mirrors <c>Inventory.Infrastructure.Configurations.StockTransactionConfiguration</c>'s
/// own shape - the one insert-only raw-material ledger, deliberately no <c>xmin</c> (nothing ever
/// updates a row once written). Database-enforced immutability (REVOKE + row trigger + statement-
/// level no-truncate trigger) is K1's own migration raw SQL.</summary>
internal sealed class KitchenStockTransactionConfiguration : IEntityTypeConfiguration<KitchenStockTransaction>
{
    public void Configure(EntityTypeBuilder<KitchenStockTransaction> builder)
    {
        builder.ToTable("KitchenStockTransactions");
        builder.ConfigureEntityConventions();

        builder.Property(t => t.Quantity).HasPrecision(18, 3);
        builder.Property(t => t.TransactionType).HasConversion<byte>();
        builder.Property(t => t.SourceDocumentType).HasMaxLength(50).IsRequired();

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(t => t.KitchenId).OnDelete(DeleteBehavior.Restrict);

        // ProductId/SourceBatchId/WarehouseId are bare Guids into Inventory - no FK.
        builder.HasIndex(t => new { t.KitchenId, t.ProductId, t.SourceBatchId, t.WarehouseId });

        builder.HasOne<KitchenStockTransaction>().WithMany().HasForeignKey(t => t.ReversalOfTransactionId).OnDelete(DeleteBehavior.Restrict);

        // Deliberately not a foreign key - SourceDocumentType names one of several document
        // tables, a polymorphic reference EF cannot span (matches Inventory's own precedent).
        builder.HasIndex(t => new { t.SourceDocumentType, t.SourceDocumentId });
    }
}
