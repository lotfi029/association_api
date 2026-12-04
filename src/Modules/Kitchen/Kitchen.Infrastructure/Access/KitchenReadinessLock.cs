namespace Kitchen.Infrastructure.Access;

/// <summary>
/// FIX-1 C7 / KV2 (F15) / PNK: the production advisory lock (tag 0x4B52 "KR"). PNK removed kitchens, so it is ONE global key:
/// every handler that changes a line's materials or produced quantity - or posts kitchen-store stock through
/// <c>IKitchenStockPosting</c> - takes it before its first write (<c>check-readiness-lock.mjs</c>). Re-entrant within a transaction.
/// </summary>
internal static class KitchenReadinessLock
{
    public const long Key = 0x4B52L << 48;

    public static Task AcquireAsync(KitchenDbContext db, CancellationToken ct) =>
        BuildingBlocks.Persistence.AdvisoryLock.AcquireXactAsync(db, [Key], ct);
}
