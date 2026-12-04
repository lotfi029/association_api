using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Microsoft.EntityFrameworkCore;
using Suppliers.Domain;
using Suppliers.Domain.Types;

namespace Suppliers.Infrastructure;

/// <summary>
/// Owns schema <c>sup</c>. Plain <see cref="DbContext"/>, matching <c>InventoryDbContext</c>'s
/// own N0-era shape (not <c>IdentityDbContext</c> - that base type is Hr's own special case for
/// owning Identity, Association's D4). split-sup-ben Phase 3: <c>Supplier</c>/<c>SupplierProduct</c>
/// moved in from Inventory, data intact (<c>ALTER TABLE ... SET SCHEMA</c>, never copied).
/// </summary>
internal sealed class SuppliersDbContext(DbContextOptions<SuppliersDbContext> options) : DbContext(options)
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierProduct> SupplierProducts => Set<SupplierProduct>();
    public DbSet<SupplierType> SupplierTypes => Set<SupplierType>();
    public DbSet<SupplierTypeRule> SupplierTypeRules => Set<SupplierTypeRule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("sup");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SuppliersDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
