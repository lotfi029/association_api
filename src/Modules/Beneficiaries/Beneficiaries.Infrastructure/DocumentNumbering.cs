using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Beneficiaries.Infrastructure;

/// <summary>
/// split-sup-ben Phase 4: the <c>BEN_</c> numbering's own home, moved out of Inventory's identical
/// helper (which reads schema <c>inv</c>) - this copy reads schema <c>ben</c>, where
/// <c>ben_number_seq</c> moved to (Phase 0's own C7 finding: the sequence is not column-owned, so
/// the move needs an explicit <c>ALTER SEQUENCE ... SET SCHEMA</c>, not a model-level declaration).
/// One PostgreSQL <c>SEQUENCE</c>, read with <c>nextval</c> inside the same connection/transaction
/// as the caller's own insert - not gapless, no FR requires gapless numbering.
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
    public static Task<string> NextAsync(BeneficiariesDbContext db, string sequenceName, string prefix, int width, CancellationToken ct) =>
        NextAsync(db, "ben", sequenceName, prefix, width, ct);

    /// <summary>SPN: the same, for a sequence in another schema of this module (<c>spn</c>).</summary>
    public static async Task<string> NextAsync(
        BeneficiariesDbContext db, string schema, string sequenceName, string prefix, int width, CancellationToken ct)
    {
        DbConnection connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT nextval('{schema}.{sequenceName}')";
        if (db.Database.CurrentTransaction is not null)
        {
            command.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        }

        long next = (long)(await command.ExecuteScalarAsync(ct))!;
        return $"{prefix}_{next.ToString().PadLeft(width, '0')}";
    }
}
