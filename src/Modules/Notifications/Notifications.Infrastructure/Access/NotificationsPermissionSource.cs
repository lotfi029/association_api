using BuildingBlocks.Access;
using Notifications.Contracts;

namespace Notifications.Infrastructure.Access;

/// <summary>The one permission of the center. Everything else in it is each person's own. «مدير النظام» holds every declared permission and
/// is given a new one at the start (<c>RoleClaimSeeder</c>), on existing databases too; no other default role has it.</summary>
internal sealed class NotificationsPermissionSource : IPermissionSource
{
    public int ExpectedCount => 1;

    public IReadOnlyList<PermissionDefinition> Declare() =>
    [
        new(NotificationsPermissions.Settings.Manage, "Notifications", "Settings", "Manage", "تحديد مواعيد الإشعارات للجميع"),
    ];
}
