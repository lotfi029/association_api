using System.Data.Common;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Application.Features.KitchenStock;

/// <summary>
/// KV2 ADR-KV2-1 (first choice): an <see cref="InventoryDbContext"/> built on the kitchen context's OWN open
/// <see cref="DbConnection"/>, enlisted in its CURRENT transaction (the kitchen command decorator's). One commit, one
/// rollback: Inventory's validation, moving average, ledger trigger and outbox rows all land in the kitchen transaction.
/// The caller must be inside a transaction (every kitchen command is, through <c>DomainEventDispatchDecorator</c>).
/// </summary>
internal static class KitchenInventoryScope
{
    public static InventoryDbContext Open(IServiceProvider services, DbContext caller)
    {
        IDbContextTransaction tx = caller.Database.CurrentTransaction
            ?? throw new InvalidOperationException("IKitchenStockPosting needs the caller's open transaction.");
        DbConnection connection = caller.Database.GetDbConnection();

        // The module's own registered options (the audit interceptor included), with the connection swapped for the
        // kitchen's: SetDbConnection before first use, then enlist in the kitchen's transaction.
        InventoryDbContext db = new(services.GetRequiredService<DbContextOptions<InventoryDbContext>>());
        db.Database.SetDbConnection(connection, contextOwnsConnection: false);
        db.Database.UseTransaction(tx.GetDbTransaction());
        return db;
    }
}
