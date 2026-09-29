using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Finance.Infrastructure;

/// <summary>The Inventory/Kitchen <c>DocumentNumbering</c> shape for the <c>fin</c> sequences (<c>InitialFin</c>: <c>fac</c>,
/// <c>inc</c>, <c>exp</c>, <c>trf</c>, <c>adj</c>, <c>rev</c>, <c>spn</c>, <c>rec</c>), read with <c>nextval</c> on the caller's
/// own connection and transaction. Not gapless: a sequence never serialises two concurrent creations.</summary>
internal static class DocumentNumbering
{
    public static async Task<string> NextAsync(FinanceDbContext db, string sequence, string prefix, CancellationToken ct, int width = 6)
    {
        DbConnection connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT nextval('fin.{sequence}_number_seq')";
        if (db.Database.CurrentTransaction is not null)
        {
            command.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        }

        long next = (long)(await command.ExecuteScalarAsync(ct))!;
        return $"{prefix}_{next.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(width, '0')}";
    }
}
