using System.Globalization;
using BuildingBlocks.Persistence;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Infrastructure;

/// <summary>The pocket of a sponsorship program: a fund with the id the program holds, inside the fund that serves the sponsorships.
/// The only place that makes one.</summary>
internal static class SponsorshipPockets
{
    public const string ParentCode = "SPO";
    public const string ParentNameAr = "صندوق الكفالات";

    private const long NamespaceTag = 0x4650; // "FP"

    /// <summary>The program's fund, tracked; made when it isn't there yet (a payment may arrive before the request for the pocket).
    /// Stages only - the caller saves.</summary>
#pragma warning disable AMS0002 // a program's own pocket, by the id the program holds: no caller to scope by
    public static async Task<Fund> EnsureAsync(FinanceDbContext db, Guid id, string code, string nameAr, CancellationToken ct)
    {
        if (await db.Funds.FirstOrDefaultAsync(f => f.Id == id, ct) is { } there)
        {
            return there;
        }

        // The request and a payment may both be first: one makes it, the other waits here and then finds it.
        await AdvisoryLock.AcquireXactAsync(db, [AdvisoryLockKey.For(NamespaceTag, id)], ct);
        return await db.Funds.FirstOrDefaultAsync(f => f.Id == id, ct)
            ?? Fund.CreatePocket(id, await FreeCodeAsync(db, code.Trim().ToUpperInvariant(), ct), nameAr, (await ParentAsync(db, ct)).Id)
                .AddTo(db.Funds).ValueOrThrow();
    }

    /// <summary>The fund that serves the sponsorships: the active one first, then a stopped one, then the one the system made.</summary>
    private static async Task<Fund> ParentAsync(FinanceDbContext db, CancellationToken ct) =>
        await db.Funds.Where(f => f.ParentFundId == null && (f.ServesModule == FundModule.Sponsorships || f.Code == ParentCode))
            .OrderByDescending(f => f.ServesModule == FundModule.Sponsorships).ThenByDescending(f => f.IsActive).ThenBy(f => f.Id)
            .FirstOrDefaultAsync(ct)
        ?? Fund.Create(ParentCode, ParentNameAr, null).AddTo(db.Funds).ValueOrThrow();

    /// <summary>The program's number; with a suffix when a fund already has that code. A pocket is never left unmade for its code.</summary>
    private static async Task<string> FreeCodeAsync(FinanceDbContext db, string code, CancellationToken ct)
    {
        List<string> taken = await db.Funds.Where(f => f.Code.StartsWith(code)).Select(f => f.Code).ToListAsync(ct);
        string free = code;
        for (int n = 2; taken.Contains(free); n++)
        {
            free = code + "-" + n.ToString(CultureInfo.InvariantCulture);
        }

        return free;
    }
#pragma warning restore AMS0002
}
