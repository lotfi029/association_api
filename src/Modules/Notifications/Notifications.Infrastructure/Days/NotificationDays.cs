using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;

namespace Notifications.Infrastructure.Days;

/// <summary>What «مدير النظام» set in «المواعيد للجميع», and the default until then. Read anew each time: a change counts from the next
/// check.</summary>
internal sealed class NotificationDays(NotificationsDbContext db) : INotificationDays
{
    public async Task<int> GetAsync(int kind, CancellationToken ct = default) => (await GetAllAsync(ct))[kind];

    /// <summary>Every number the center keeps, by kind.</summary>
    public async Task<IReadOnlyDictionary<int, int>> GetAllAsync(CancellationToken ct = default)
    {
        Dictionary<int, int> set = await db.Days.ToDictionaryAsync(d => d.Kind, d => d.Days, ct);
        return NotificationDayDefaults.ByKind.ToDictionary(d => d.Key, d => set.GetValueOrDefault(d.Key, d.Value));
    }
}
