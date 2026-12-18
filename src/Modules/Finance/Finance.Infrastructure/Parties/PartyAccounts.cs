using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Parties;

/// <summary>An opened party account: its id, its free-pocket fund and whether it is closed.</summary>
internal sealed record PartyAccountRef(Guid Id, PartyType PartyType, Guid? PartyId, Guid FreeFundId, PartyStatus Status);

/// <summary>
/// PTY: party accounts are opened lazily, the first time money is attributed to a party. One raw
/// <c>INSERT … ON CONFLICT ("PartyType","PartyId") DO NOTHING</c> (the unique index is NULLS NOT DISTINCT, so the one
/// association row collides with itself), then a read - two writers racing to open the same account both end with the one
/// row, and the number comes from <c>fin.pty_number_seq</c> only when a row is really inserted. A set-based write on an
/// <c>IAuditable</c> entity, listed in <c>SharedKernel/IAuditable.cs</c>: the opening is recorded by the account's own
/// <c>CreatedAtUtc</c>.
/// </summary>
internal static class PartyAccounts
{
    /// <summary>The system General fund - the default free-pocket fund of a new account.</summary>
    public static Task<Guid> GeneralFundIdAsync(FinanceDbContext db, CancellationToken ct) =>
        db.Funds.AsNoTracking().Where(f => f.Kind == FundKind.General && f.IsSystem).Select(f => f.Id).FirstAsync(ct);

    public static async Task<PartyAccountRef> EnsureAsync(
        FinanceDbContext db, PartyType partyType, Guid? partyId, Guid freeFundId, DateTime nowUtc, CancellationToken ct)
    {
        PartyAccountRef? found = await FindAsync(db, partyType, partyId, ct);
        if (found is not null)
        {
            return found;
        }

        byte type = (byte)partyType;
        var id = Guid.CreateVersion7();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO fin."PartyAccounts" ("Id", "Number", "PartyType", "PartyId", "Status", "FreeFundId", "IsActive", "CreatedAtUtc")
            VALUES ({id}, {PartyAccount.NumberPrefix} || '_' || lpad(nextval('fin.pty_number_seq')::text, 6, '0'),
                    {type}, {partyId}, 1, {freeFundId}, true, {nowUtc})
            ON CONFLICT ("PartyType", "PartyId") DO NOTHING
            """,
            ct);

        return await FindAsync(db, partyType, partyId, ct)
            ?? throw new InvalidOperationException("The party account was not opened.");
    }

#pragma warning disable AMS0002 // one party's account by its key, for the writer and the opening step (callers passed their fund gate)
    private static Task<PartyAccountRef?> FindAsync(FinanceDbContext db, PartyType partyType, Guid? partyId, CancellationToken ct) =>
        db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyType == partyType && a.PartyId == partyId)
            .Select(a => new PartyAccountRef(a.Id, a.PartyType, a.PartyId, a.FreeFundId, a.Status))
            .FirstOrDefaultAsync(ct);
#pragma warning restore AMS0002
}
