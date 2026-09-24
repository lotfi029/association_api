using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Suppliers.Infrastructure;

/// <summary>
/// split-sup-ben Phase 2. Owns schema <c>sup</c>. Plain <see cref="DbContext"/>, matching
/// <c>InventoryDbContext</c>'s own N0-era shape (not <c>IdentityDbContext</c> - that base type is
/// Hr's own special case for owning Identity, Association's D4). Empty for now - Phase 3 moves
/// <c>Supplier</c>/<c>SupplierProduct</c> and their own <c>DbSet</c>s in.
/// </summary>
internal sealed class SuppliersDbContext(DbContextOptions<SuppliersDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("sup");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SuppliersDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
