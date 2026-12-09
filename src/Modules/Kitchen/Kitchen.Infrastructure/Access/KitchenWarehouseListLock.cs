namespace Kitchen.Infrastructure.Access;

/// <summary>
/// KLF M5: one advisory key ("KW") for «مخازن المطبخ». Add, remove and set-default take it before they read the list; a line
/// create or update takes it before its on-list check. So a warehouse can't leave the list while a new line is being put on it,
/// and two default changes can't both win. Taken last (after any readiness key or row lock the caller holds); the list writes
/// hold nothing else, so the order can't invert.
/// </summary>
internal static class KitchenWarehouseListLock
{
    public const long Key = 0x4B57L << 48;

    public static Task AcquireAsync(KitchenDbContext db, CancellationToken ct) =>
        BuildingBlocks.Persistence.AdvisoryLock.AcquireXactAsync(db, [Key], ct);
}
