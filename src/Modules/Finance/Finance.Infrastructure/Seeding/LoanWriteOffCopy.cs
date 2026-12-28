using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// association_docs#140: the migration copies the loan write-offs made as simple entries into <c>fin.LoanWriteOffs</c>, but the
/// API before it still serves while the migration runs (deploy.sh migrates, then replaces the API) and again after a
/// rollback, and may post one more. So the same database function runs at every start. It copies only what is missing: on
/// a database with nothing left it reads and writes nothing.
/// </summary>
internal static class LoanWriteOffCopy
{
    public static async Task RunAsync(FinanceDbContext db, ILogger logger, CancellationToken ct)
    {
        int copied = (await db.Database.SqlQuery<int>($"SELECT fin.copy_loan_write_offs() AS \"Value\"").ToListAsync(ct))[0];
        if (copied > 0)
        {
            logger.LogWarning("Loan write-offs: {Copied} records copied from simple entries posted by the previous version.", copied);
        }
    }
}
