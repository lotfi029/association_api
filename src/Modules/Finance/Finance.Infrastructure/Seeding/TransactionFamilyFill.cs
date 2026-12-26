using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// The migration fills <c>fin.TransactionFamilies</c> for the sponsorship orders already recorded, but the API before it still
/// serves while the migration runs (deploy.sh migrates, then replaces the API) and again after a rollback, and may record one
/// more order without its families. So the same database function runs at every start. It fills only documents that have no
/// row: on a database with nothing left it writes nothing.
/// </summary>
internal static class TransactionFamilyFill
{
    public static async Task RunAsync(FinanceDbContext db, ILogger logger, CancellationToken ct)
    {
        int added = (await db.Database.SqlQuery<int>($"SELECT fin.fill_transaction_families() AS \"Value\"").ToListAsync(ct))[0];
        if (added > 0)
        {
            logger.LogWarning("Transaction families: {Added} rows added for sponsorship orders recorded by the previous version.", added);
        }
    }
}
