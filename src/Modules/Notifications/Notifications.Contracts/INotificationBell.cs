namespace Notifications.Contracts;

/// <summary>Who has the new bell «الإشعارات». Until <c>Notifications:OpenForAll</c> is on, only «مدير النظام» has it, receives
/// notifications and may read them; everyone else keeps the bell of the live counts.</summary>
public interface INotificationBell
{
    Task<bool> IsOpenForAsync(Guid employeeId, CancellationToken ct = default);
}
