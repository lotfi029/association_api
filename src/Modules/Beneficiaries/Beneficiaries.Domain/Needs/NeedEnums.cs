namespace Beneficiaries.Domain.Needs;

// FC A2/A3 (schema v5 §6): append only.

/// <summary>A need line's status; a need's status is derived from its lines (H3).</summary>
internal enum NeedLineStatus : byte { Open = 1, Waiting = 2, InProgress = 3, Fulfilled = 4, Cancelled = 5 }

internal enum NeedFrequency : byte { OneTime = 1, Monthly = 2, Yearly = 3 }

internal enum NeedPriority : byte { Urgent = 1, Normal = 2 }

/// <summary>Whom a root category's needs are for.</summary>
internal enum NeedTarget : byte { Family = 1, Beneficiary = 2, Either = 3 }

internal static class NeedLabels
{
    public static string Ar(NeedLineStatus s) => s switch
    {
        NeedLineStatus.Open => "مفتوح",
        NeedLineStatus.Waiting => "انتظار",
        NeedLineStatus.InProgress => "قيد التنفيذ",
        NeedLineStatus.Fulfilled => "تم",
        NeedLineStatus.Cancelled => "ملغى",
        _ => s.ToString(),
    };

    public static string Ar(NeedFrequency f) => f switch
    {
        NeedFrequency.OneTime => "مرة واحدة",
        NeedFrequency.Monthly => "شهري",
        NeedFrequency.Yearly => "سنوي",
        _ => f.ToString(),
    };

    public static string Ar(NeedPriority p) => p == NeedPriority.Urgent ? "عاجل" : "عادي";

    public static string Ar(NeedTarget t) => t switch
    {
        NeedTarget.Family => "المستفيد", // F4 (RD2 terms): the household is «المستفيد», a person «فرد»
        NeedTarget.Beneficiary => "فرد",
        _ => "أيٌّ منهما",
    };
}

/// <summary>FC-FIX-2 (Part C): the one definition of an OPEN need or line - Open, Waiting or InProgress (ERD rule 10).
/// <see cref="Open"/> is for EF queries (<c>NeedStatuses.Open.Contains(n.Status)</c>, translated to <c>= ANY</c>);
/// <see cref="IsOpen"/> for memory.</summary>
internal static class NeedStatuses
{
    public static readonly NeedLineStatus[] Open = [NeedLineStatus.Open, NeedLineStatus.Waiting, NeedLineStatus.InProgress];

    public static bool IsOpen(NeedLineStatus status) => status is NeedLineStatus.Open or NeedLineStatus.Waiting or NeedLineStatus.InProgress;
}
