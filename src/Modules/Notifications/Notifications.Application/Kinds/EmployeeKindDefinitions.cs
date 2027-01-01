using BuildingBlocks;
using Notifications.Contracts.Kinds;

namespace Notifications.Application.Kinds;

/// <summary>Kinds 34 to 40: the accounts and exceptions that who manages employees looks after, and what is a person's own.</summary>
internal sealed class EmployeeKindDefinitions : IKindDefinitions
{
    /// <summary>One text for all four: which of them it is would say too much of a colleague.</summary>
    private const string AccountsToFollowUp = "حسابات موظفين تحتاج متابعة";

    public IEnumerable<KindDefinition> Kinds =>
    [
        new(EmployeeKinds.LockedAccount, NotificationModules.Employees, n =>
            $"{ArabicCount.Of(n, "حساب موظف", "حسابا موظفين", "حسابات موظفين", "حساب موظف")} بانتظار فك القفل")
        {
            ReceivedBy = ["HR.Employees.Unlock"],
            OnLockedScreen = AccountsToFollowUp,
            AlwaysNew = true,
        },
        new(EmployeeKinds.SignInWithoutRole, NotificationModules.Employees, n => $"{SignIns(n)} بلا دور")
        {
            ReceivedBy = ["HR.Employees.AssignRoles"],
            OnLockedScreen = AccountsToFollowUp,
        },
        new(EmployeeKinds.TemporaryPassword, NotificationModules.Employees, n => $"{SignIns(n)} بكلمة مرور مؤقتة")
        {
            ReceivedBy = ["HR.Employees.ResetPassword"],
            OnLockedScreen = AccountsToFollowUp,
        },
        new(EmployeeKinds.ExceptionEnding, NotificationModules.Employees, n =>
            $"قرب انتهاء {ArabicCount.Of(n, "استثناء صلاحية", "استثناءي صلاحية", "استثناءات صلاحية", "استثناء صلاحية")}")
        {
            ReceivedBy = ["HR.Employees.AssignPermissions"],
            OnLockedScreen = AccountsToFollowUp,
        },
        new(EmployeeKinds.OwnExceptionEnding, NotificationModules.Me, ["قرب انتهاء استثناء في صلاحياتك"]) { OnlyInforms = true },
        new(EmployeeKinds.PasswordEnding, NotificationModules.Me, (_, _, days) => $"كلمة مرورك تنتهي {DaysText.Within(days)}"),
        new(EveryoneKinds.Drafts, NotificationModules.Me, n =>
            $"{ArabicCount.Of(n, "مسودة", "مسودتان", "مسودات", "مسودة")} لك بانتظار الإكمال") { RecordsDiffer = true },
    ];

    private static string SignIns(int n) => ArabicCount.Of(n, "حساب دخول", "حسابا دخول", "حسابات دخول", "حساب دخول");
}
