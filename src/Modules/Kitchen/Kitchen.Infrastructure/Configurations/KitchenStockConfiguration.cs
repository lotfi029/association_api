using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>Plan §1, key amended by R6: PK <c>(KitchenId, ProductId, SourceBatchId,
/// WarehouseId)</c> - see the entity's own doc comment. No <c>ConfigureEntityConventions</c>,
/// since <see cref="KitchenStock"/> deliberately isn't a <c>SharedKernel.Entity</c> (matching
/// <c>Inventory.Domain.Stock.Stock</c>'s own shape).</summary>
internal sealed class KitchenStockConfiguration : IEntityTypeConfiguration<KitchenStock>
{
    public void Configure(EntityTypeBuilder<KitchenStock> builder)
    {
        builder.ToTable("KitchenStock", t => t.HasCheckConstraint("CK_KitchenStock_Quantity", "\"Quantity\" >= 0"));
        builder.HasKey(s => new { s.KitchenId, s.ProductId, s.SourceBatchId, s.WarehouseId });

        builder.HasOne<KitchenSite>().WithMany().HasForeignKey(s => s.KitchenId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(s => s.BatchNumber).HasMaxLength(100);
        builder.Property(s => s.UnitValue).HasPrecision(18, 4);
        builder.Property(s => s.Quantity).HasPrecision(18, 3);

        // ProductId/SourceBatchId/WarehouseId are bare Guids into Inventory - no FK,
        // FR-INT-INV-001's own cross-module rule.
        builder.HasIndex(s => new { s.KitchenId, s.ProductId });

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
