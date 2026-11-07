using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Inventory.Infrastructure;

/// <summary>
/// Plan §2.5: no source document specifies how a document number (<c>BEN_0001</c>,
/// <c>SKU_00001</c>, <c>RCV_000001</c>, <c>DST_000001</c>, <c>RET_000001</c>, <c>TRF_000001</c>,
/// and this port's own <c>ADJ_000001</c> - see N1's CLAUDE.md entry) is generated - one
/// PostgreSQL <c>SEQUENCE</c> per document type (created in the <c>InitialInv</c> migration),
/// read with <c>nextval</c> inside the same connection/transaction as the caller's own insert.
/// Not gapless - a sequence trades gaplessness for never serialising two concurrent creations
/// behind one another, and no FR requires gapless numbering.
/// <para>
/// Raw ADO.NET against <c>db.Database.GetDbConnection()</c> rather than EF Core's own
/// <c>SqlQueryRaw&lt;T&gt;</c> - a scalar raw query's column-naming convention varies across EF
/// Core versions, and this needs to share whatever ambient transaction the caller's own
/// <c>SaveChangesAsync</c> will commit under, so reusing the same connection/transaction
/// explicitly is the only way to guarantee that.
/// </para>
/// </summary>
internal static class DocumentNumbering
{
    public static Task<string> NextAsync(InventoryDbContext db, string sequenceName, string prefix, int width, CancellationToken ct) =>
        NextAsync(db, sequenceName, prefix, width, "_", ct);

    /// <summary>INV2 §2.1: the new documents number with a dash (<c>IN-000001</c>, <c>OUT-</c>, <c>TRF-</c>, <c>CNT-</c>), so a
    /// new number can never equal an old one (<c>TRF_000001</c>) - owner amendment S5.</summary>
    public static async Task<string> NextAsync(InventoryDbContext db, string sequenceName, string prefix, int width, string separator, CancellationToken ct)
    {
        DbConnection connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT nextval('inv.{sequenceName}')";
        if (db.Database.CurrentTransaction is not null)
        {
            command.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        }

        long next = (long)(await command.ExecuteScalarAsync(ct))!;
        return $"{prefix}{separator}{next.ToString().PadLeft(width, '0')}";
    }

    /// <summary>INV2: the four new sequences (created by <c>INV2_S1_StockEntries</c>) and their prefixes.</summary>
    public static class StockEntrySequences
    {
        public const string In = "stock_entry_in_seq";
        public const string Out = "stock_entry_out_seq";
        public const string Transfer = "stock_entry_trf_seq";
        public const string Count = "stock_count_seq";
    }
}
