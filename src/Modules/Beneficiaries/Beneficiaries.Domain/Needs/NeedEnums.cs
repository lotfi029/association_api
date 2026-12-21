namespace Beneficiaries.Domain.Needs;

// FC A2/A3 (schema v5 §6) and NWF (03-schema.md): stored as smallints - append only.

/// <summary>NWF (D2): fixed at creation from the input kind - «مخزني» + a lendable item = Lending, another item = Issue;
/// «مالي» = Finance. A Draft edit may re-derive it (D4: one method per need; change it by editing while nothing is made).</summary>
internal enum NeedKind : byte { Issue = 1, Lending = 2, Finance = 3 }

/// <summary>NWF (D11): مسودة → مكتمل → (معكوس | مُسترد), مسودة → ملغى. Only Draft and Cancelled are set by hand; the rest
/// come from the document's module through events (06 "How the status comes back").</summary>
internal enum NeedStatus : byte { Draft = 1, Completed = 2, Cancelled = 3, Reversed = 4, Returned = 5 }

internal enum NeedPriority : byte { Urgent = 1, Normal = 2 }

/// <summary>Whom a root category's needs are for.</summary>
internal enum NeedTarget : byte { Family = 1, Beneficiary = 2, Either = 3 }

/// <summary>NWF (03 <c>PeriodType</c>): a lending need's period, named like Inventory's lending period (<c>Open</c> |
/// <c>Fixed</c>); default open (01-product.md).</summary>
internal enum NeedLendingPeriod : byte { Open = 1, Fixed = 2 }

internal static class NeedLabels
{
    public static string Ar(NeedStatus s) => s switch
    {
        NeedStatus.Draft => "مسودة",
        NeedStatus.Completed => "مكتمل",
        NeedStatus.Cancelled => "ملغى",
        NeedStatus.Reversed => "معكوس",
        NeedStatus.Returned => "مُسترد",
        _ => s.ToString(),
    };

    public static string Ar(NeedKind k) => k switch
    {
        NeedKind.Issue => "صرف مخزني",
        NeedKind.Lending => "إعارة",
        NeedKind.Finance => "مالي",
        _ => k.ToString(),
    };

    public static string Ar(NeedPriority p) => p == NeedPriority.Urgent ? "عاجل" : "عادي";

    public static string Ar(NeedTarget t) => t switch
    {
        NeedTarget.Family => "المستفيد", // F4 (RD2 terms): the household is «المستفيد», a person «فرد»
        NeedTarget.Beneficiary => "فرد",
        _ => "أيٌّ منهما",
    };
}
