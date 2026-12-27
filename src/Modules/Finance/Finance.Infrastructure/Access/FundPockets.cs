using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Access;

/// <summary>A fund asked for is itself and the pockets inside it: «صندوق الكفالات» reads as one fund with one total.</summary>
internal static class FundPockets
{
#pragma warning disable AMS0002 // ids only; every read that uses them is fund-scoped by its caller, and access to a fund covers its pockets
    public static async Task<Guid[]> WithAsync(FinanceDbContext db, Guid fundId, CancellationToken ct) =>
        [fundId, .. await db.Funds.AsNoTracking().Where(f => f.ParentFundId == fundId).Select(f => f.Id).ToListAsync(ct)];

    /// <summary>Null: every fund.</summary>
    public static async Task<Guid[]?> WithAsync(FinanceDbContext db, Guid? fundId, CancellationToken ct) =>
        fundId is Guid id ? await WithAsync(db, id, ct) : null;
#pragma warning restore AMS0002
}
