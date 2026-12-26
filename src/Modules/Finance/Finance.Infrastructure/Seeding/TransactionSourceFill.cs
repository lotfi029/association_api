using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// Ticket 136 «المصدر»: the migration fills <c>FinancialTransactions.Source</c> of the old documents, but the API before it still
/// serves while the migration runs (deploy.sh migrates, then replaces the API) and again after a rollback, and what it makes
/// from a receipt, a loan, a need or a sponsorship keeps the column default 6 (by hand). So the same database function runs at
/// every start. It changes only linked documents still at 6: on a database with none left it writes nothing.
/// </summary>
internal static class TransactionSourceFill
{
    public static async Task RunAsync(FinanceDbContext db, ILogger logger, CancellationToken ct)
    {
        int filled = (await db.Database.SqlQuery<int>($"SELECT fin.fill_transaction_sources() AS \"Value\"").ToListAsync(ct))[0];
        if (filled > 0)
        {
            logger.LogWarning("Transaction sources: {Filled} documents made by the previous version were given their source.", filled);
        }
    }
}
