using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>
/// Owns schema <c>inv</c>. Plain <see cref="DbContext"/>, not <c>IdentityDbContext</c> -
/// <c>HrDbContext</c>'s own base type is Hr's special case for owning Identity (Association's D4),
/// not a pattern for a second module to copy. Ships with zero entities/configurations in N0 -
/// scaffold only, the whole <c>inv</c> schema lands in N1.
/// </summary>
internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("inv");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
