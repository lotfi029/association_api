namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of «الموظفون», by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class EmployeeKinds
{
    /// <summary>«حساب موظف بانتظار فك القفل»; the record is the employee.</summary>
    public const int LockedAccount = 34;

    /// <summary>«حساب دخول بلا دور»; the record is the employee.</summary>
    public const int SignInWithoutRole = 35;

    /// <summary>«حساب دخول بكلمة مرور مؤقتة»; the record is the employee.</summary>
    public const int TemporaryPassword = 36;

    /// <summary>«قرب انتهاء استثناء صلاحية»; the employee concerned has a copy in its own words; the record is the exception.</summary>
    public const int ExceptionEnding = 37;

    /// <summary>«كلمة مرورك تنتهي»; told to the employee alone; the record is the employee.</summary>
    public const int PasswordEnding = 38;

    /// <summary>«قرب انتهاء استثناء في صلاحياتك»: the copy of <see cref="ExceptionEnding"/> for the employee concerned, in its own words. It only
    /// informs them. The owner's list counts it under 37; it has a number of its own here because one record has one open matter for a
    /// kind, and a kind is either one that waits or one that only informs. The record is the exception.</summary>
    public const int OwnExceptionEnding = 40;
}
