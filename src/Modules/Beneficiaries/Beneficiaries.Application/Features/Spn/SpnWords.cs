using BuildingBlocks.Documents;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>EXP-B: the Arabic words of the papers for the engine's enum names, group by group, for one name has several words here
/// («معلق» of a payment, «لم يؤكَّد» of a delivery). Twins of the <c>spn*</c> and <c>financeState</c> groups of the web's
/// <c>util/enum-labels.ts</c>: change both together.</summary>
internal static class SpnWords
{
    public static string Type(string s) => Say(s, ("Direct", "مباشرة"), ("Batch", "دفعة"));

    public static string Sponsorship(string s) => Say(s, ("Draft", "مسودة"), ("Active", "نشطة"), ("Suspended", "موقوفة"), ("Closed", "مغلقة"));

    public static string Share(string s) => Say(s, ("Full", "كامل"), ("Fixed", "مبلغ ثابت"), ("Responsible", "مسؤول"));

    public static string Nature(string s) => Say(s, ("Cash", "نقدي"), ("Goods", "عيني"));

    public static string Member(string s) => Say(s, ("Active", "نشط"), ("Ended", "منتهٍ"));

    public static string Payment(string s) => Say(s, ("Pending", "معلق"), ("Approved", "معتمد"), ("Rejected", "مرفوض"), ("Cancelled", "ملغى"));

    public static string Order(string s) => Say(s,
        ("Prepared", "مُعدّ"), ("Approved", "معتمد"), ("Executed", "منفّذ"), ("Completed", "مكتمل"), ("Cancelled", "ملغى"));

    public static string Funding(string s) => Say(s, ("Member", "من الكفيل"), ("Pool", "من رصيد الكفالة"), ("Advance", "سُلفة على الكفيل"), ("Held", "معلّق"));

    public static string Delivery(string s) => Say(s, ("Pending", "لم يؤكَّد"), ("Delivered", "سُلّم"), ("NotReceived", "لم يُستلم"));

    public static string Issue(string? s) => Say(s, ("Draft", "مسودة"), ("Submitted", "منفَّذ"), ("Cancelled", "ملغى"));

    public static string NeedKind(string s) => Say(s, ("OneTime", "مرة واحدة"), ("Repeating", "متكرر"));

    public static string Need(string s) => Say(s,
        ("Draft", "مسودة"), ("PendingApproval", "بانتظار الاعتماد"), ("Approved", "معتمد"), ("Sponsored", "مكفول"), ("Ended", "منتهٍ"), ("Cancelled", "ملغى"));

    public static string PriceSource(string s) => Say(s, ("Manual", "يدوي"), ("Inventory", "من المخزون"));

    public static string CostKind(string s) => Say(s, ("Cost", "التكلفة"), ("CashAlternative", "البديل النقدي"));

    public static string Cost(string s) => Say(s, ("Proposed", "مقترح"), ("Approved", "معتمد"), ("Rejected", "مرفوض"));

    /// <summary>Null until the money has a document in Finance.</summary>
    public static string? Finance(string? s) => s is null ? null : Say(s,
        ("Waiting", "بانتظار الترحيل"), ("Posted", "مُرحّل"), ("Rejected", "مرفوض في المالية"), ("Cancelled", "أُلغي في المالية"), ("Reversed", "معكوس"));

    private static string Say(string? name, params (string Name, string Ar)[] words) =>
        words.FirstOrDefault(w => w.Name == name).Ar ?? ArabicFormat.Dash;
}
