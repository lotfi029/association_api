using Notifications.Contracts.Days;

namespace Notifications.Infrastructure.Days;

/// <summary>Today every number is its default; «المواعيد للجميع» (association_docs#296) keeps what «مدير النظام» sets.</summary>
internal sealed class NotificationDays : INotificationDays
{
    public Task<int> GetAsync(int kind, CancellationToken ct = default) => Task.FromResult(NotificationDayDefaults.ByKind[kind]);
}
