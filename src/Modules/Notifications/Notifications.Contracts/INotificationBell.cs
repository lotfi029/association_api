namespace Notifications.Contracts;

/// <summary>Who has the bell «الإشعارات»: everyone. While an operator has <c>Notifications:OpenForAll</c> off, only «مدير النظام» has it,
/// receives notifications and may read them; everyone else has no bell.</summary>
public interface INotificationBell
{
    Task<bool> IsOpenForAsync(Guid employeeId, CancellationToken ct = default);
}
