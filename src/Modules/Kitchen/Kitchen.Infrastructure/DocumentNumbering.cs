using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kitchen.Infrastructure;

/// <summary>Mirrors <c>Inventory.Infrastructure.DocumentNumbering</c>'s own shape exactly - one
/// PostgreSQL <c>SEQUENCE</c> per document type (created in K1's <c>InitialKit</c> migration:
/// <c>kmr</c>, <c>kdl</c>, <c>kmw</c>, <c>kpl</c>, <c>kpo</c>, <c>kmd</c>, <c>kmx</c>, <c>krt</c>,
/// <c>meal_code</c>), read with <c>nextval</c> inside the same connection/transaction as the
/// caller's own insert. Not gapless, per Inventory's own identical reasoning.</summary>
internal static class DocumentNumbering
{
    public static async Task<string> NextAsync(KitchenDbContext db, string sequenceName, string prefix, int width, CancellationToken ct)
    {
        DbConnection connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT nextval('kit.{sequenceName}')";
        if (db.Database.CurrentTransaction is not null)
        {
            command.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        }

        long next = (long)(await command.ExecuteScalarAsync(ct))!;
        return $"{prefix}_{next.ToString().PadLeft(width, '0')}";
    }
}
