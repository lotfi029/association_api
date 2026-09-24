using Inventory.Domain.Warehouses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Inventory.Infrastructure.Configurations;

/// <summary>N2's warehouse-scope source table. No <c>ConfigureEntityConventions</c> - that
/// extension requires a <c>SharedKernel.Entity</c>, and this composite-key type deliberately
/// isn't one (matching WBF's own shape exactly).</summary>
internal sealed class WarehouseKeeperConfiguration : IEntityTypeConfiguration<WarehouseKeeper>
{
    public void Configure(EntityTypeBuilder<WarehouseKeeper> builder)
    {
        builder.ToTable("WarehouseKeepers");
        builder.HasKey(k => new { k.WarehouseId, k.EmployeeId });

        builder.HasOne<Warehouse>().WithMany().HasForeignKey(k => k.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        // EmployeeId is a bare Guid, no navigation and no foreign key to Hr - FR-INT-INV-001,
        // CLAUDE.md's own no-FK-from-inv-to-hr rule. Indexed for the scope lookup's own query
        // shape (N2: "every warehouse this employee keeps").
        builder.HasIndex(k => k.EmployeeId);

        builder.Property<uint>("xmin").IsRowVersion();
    }
}
