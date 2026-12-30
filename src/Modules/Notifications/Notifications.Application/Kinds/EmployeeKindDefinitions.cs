using BuildingBlocks;
using Notifications.Contracts.Kinds;

namespace Notifications.Application.Kinds;

/// <summary>Kinds 34 to 40: the accounts and exceptions that who manages employees looks after, and what is a person's own.</summary>
internal sealed class EmployeeKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(EmployeeKinds.LockedAccount, NotificationModules.Employees, n =>
            $"{ArabicCount.Of(n, "حساب موظف", "حسابا موظفين", "حسابات موظفين", "حساب موظف")} بانتظار فك القفل")
        {
            ReceivedBy = ["HR.Employees.Unlock"],
        },
        new(EmployeeKinds.SignInWithoutRole, NotificationModules.Employees, n => $"{SignIns(n)} بلا دور")
        {
            ReceivedBy = ["HR.Employees.AssignRoles"],
        },
        new(EmployeeKinds.TemporaryPassword, NotificationModules.Employees, n => $"{SignIns(n)} بكلمة مرور مؤقتة")
        {
            ReceivedBy = ["HR.Employees.ResetPassword"],
        },
        new(EmployeeKinds.ExceptionEnding, NotificationModules.Employees, n =>
            $"قرب انتهاء {ArabicCount.Of(n, "استثناء صلاحية", "استثناءي صلاحية", "استثناءات صلاحية", "استثناء صلاحية")}")
        {
            ReceivedBy = ["HR.Employees.AssignPermissions"],
        },
        new(EmployeeKinds.OwnExceptionEnding, NotificationModules.Me, ["قرب انتهاء استثناء في صلاحياتك"]) { OnlyInforms = true },
        new(EmployeeKinds.PasswordEnding, NotificationModules.Me, (_, _, days) => $"كلمة مرورك تنتهي {DaysText.Within(days)}"),
        new(EveryoneKinds.Drafts, NotificationModules.Me, n =>
            $"{ArabicCount.Of(n, "مسودة", "مسودتان", "مسودات", "مسودة")} لك بانتظار الإكمال") { RecordsDiffer = true },
    ];

    private static string SignIns(int n) => ArabicCount.Of(n, "حساب دخول", "حسابا دخول", "حسابات دخول", "حساب دخول");
}
