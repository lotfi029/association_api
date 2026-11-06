namespace Inventory.Domain.Lending;

/// <summary>LR (plan §3): a lendable unit's state. Values are stored as smallint and never renumbered. <see cref="Voided"/>
/// (owner review R4) is the terminal state of a unit whose receipt was cancelled - it never existed; excluded from every
/// list, report and count.</summary>
internal enum LendableUnitStatus : byte
{
    Available = 1,
    OnLoan = 2,
    UnderMaintenance = 3,
    PendingRetirement = 4,
    Retired = 5,
    Voided = 6,
}

/// <summary>جديد، جيد، مقبول، ضعيف، تالف.</summary>
internal enum UnitCondition : byte
{
    New = 1,
    Good = 2,
    Fair = 3,
    Poor = 4,
    Damaged = 5,
}

/// <summary>ERD §3 «سجل الجهاز» event types, plus <see cref="Voided"/> (R4).</summary>
internal enum UnitEventType : byte
{
    Received = 1,
    Registered = 2,
    HandedOver = 3,
    PeriodChanged = 4,
    Returned = 5,
    ReturnedToMaintenance = 6,
    ReportedLost = 7,
    MaintenanceIn = 8,
    MaintenanceOut = 9,
    ConditionChanged = 10,
    RetirementRequested = 11,
    RetirementRejected = 12,
    Retired = 13,
    Moved = 14,
    Voided = 15,
    ReturnedForRetirement = 16,

    /// <summary>LR-FIX-1: a device already with a household when the system started, entered as an opening loan («قرض قائم»).</summary>
    OpeningLoan = 17,

    /// <summary>LR-FIX-1: a device retired as lost was found and came back to a warehouse («عُثر عليه»).</summary>
    Found = 18,
}

internal enum LendingStatus : byte
{
    Draft = 1,
    Active = 2,
    PartiallyReturned = 3,
    Returned = 4,
    Cancelled = 5,
}

/// <summary>D4b: Fixed «لمدة محددة» (an expected return date) or Open «مفتوحة حتى الإرجاع» (none).</summary>
internal enum LendingPeriodType : byte
{
    Fixed = 1,
    Open = 2,
}

/// <summary>How a lending line closed. <see cref="Cancelled"/> = the Draft was cancelled (D-L9).</summary>
internal enum LendingItemOutcome : byte
{
    Returned = 1,
    Lost = 2,
    Retired = 3,
    Cancelled = 4,
}

/// <summary>D9: extend a Fixed date, Fixed → Open, or set an end date on an Open loan.</summary>
internal enum PeriodChangeType : byte
{
    Extend = 1,
    ToOpen = 2,
    SetEndDate = 3,
}

internal enum ReturnLineOutcome : byte
{
    ToStock = 1,
    ToMaintenance = 2,
    ToRetirement = 3,
    Lost = 4,
}

internal enum RetirementReason : byte
{
    Damaged = 1,
    Obsolete = 2,
    Unusable = 3,
    Lost = 4,
    Expired = 5,
    Other = 6,
}

internal enum DisposalMethod : byte
{
    Scrap = 1,
    DonateOut = 2,
    Sell = 3,
    ReturnToDonor = 4,
    Other = 5,
}

internal enum RetirementStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}

internal enum LendingAttachmentOwner : byte
{
    Lending = 1,
    LendingReturn = 2,
    RetirementRequest = 3,
}

internal enum LendingAttachmentKind : byte
{
    Pledge = 1,
    Photo = 2,
    Minutes = 3,
}

/// <summary>The Arabic words for the lending enums - one place, used by the reads, the PDFs and the timeline text. Twins of
/// the web's <c>util/enum-labels.ts</c> (the both-repos rule).</summary>
internal static class LendingLabels
{
    public static string Ar(LendableUnitStatus s) => s switch
    {
        LendableUnitStatus.Available => "متاح",
        LendableUnitStatus.OnLoan => "معار",
        LendableUnitStatus.UnderMaintenance => "في الصيانة",
        LendableUnitStatus.PendingRetirement => "بانتظار التكهين",
        LendableUnitStatus.Retired => "مُكهَّن",
        LendableUnitStatus.Voided => "ملغى",
        _ => "—",
    };

    public static string Ar(UnitCondition c) => c switch
    {
        UnitCondition.New => "جديد",
        UnitCondition.Good => "جيد",
        UnitCondition.Fair => "مقبول",
        UnitCondition.Poor => "ضعيف",
        UnitCondition.Damaged => "تالف",
        _ => "—",
    };

    public static string Ar(UnitEventType e) => e switch
    {
        UnitEventType.Received => "استلام",
        UnitEventType.Registered => "تسجيل من الرصيد",
        UnitEventType.HandedOver => "تسليم للمستفيد",
        UnitEventType.PeriodChanged => "تعديل المدة",
        UnitEventType.Returned => "إرجاع",
        UnitEventType.ReturnedToMaintenance => "إرجاع إلى الصيانة",
        UnitEventType.ReportedLost => "إبلاغ عن فقد",
        UnitEventType.MaintenanceIn => "دخول الصيانة",
        UnitEventType.MaintenanceOut => "خروج من الصيانة",
        UnitEventType.ConditionChanged => "تغيير الحالة الفنية",
        UnitEventType.RetirementRequested => "طلب تكهين",
        UnitEventType.RetirementRejected => "رفض التكهين",
        UnitEventType.Retired => "تكهين",
        UnitEventType.Moved => "نقل",
        UnitEventType.Voided => "إلغاء الاستلام",
        UnitEventType.ReturnedForRetirement => "إرجاع للتكهين",
        UnitEventType.OpeningLoan => "قرض قائم",
        UnitEventType.Found => "عُثر عليه",
        _ => "—",
    };

    public static string Ar(LendingStatus s) => s switch
    {
        LendingStatus.Draft => "مسودة",
        LendingStatus.Active => "لدى المستفيد",
        LendingStatus.PartiallyReturned => "مُعاد جزئيًا",
        LendingStatus.Returned => "مُعاد",
        LendingStatus.Cancelled => "ملغاة",
        _ => "—",
    };

    public static string Ar(LendingPeriodType p) => p switch
    {
        LendingPeriodType.Fixed => "لمدة محددة",
        LendingPeriodType.Open => "مفتوحة حتى الإرجاع",
        _ => "—",
    };

    public static string Ar(LendingItemOutcome o) => o switch
    {
        LendingItemOutcome.Returned => "أُعيد",
        LendingItemOutcome.Lost => "مفقود",
        LendingItemOutcome.Retired => "تالف",
        LendingItemOutcome.Cancelled => "ملغى",
        _ => "—",
    };

    public static string Ar(PeriodChangeType c) => c switch
    {
        PeriodChangeType.Extend => "تمديد",
        PeriodChangeType.ToOpen => "تحويل إلى مفتوحة",
        PeriodChangeType.SetEndDate => "تحديد تاريخ إرجاع",
        _ => "—",
    };

    public static string Ar(ReturnLineOutcome o) => o switch
    {
        ReturnLineOutcome.ToStock => "إلى المخزن",
        ReturnLineOutcome.ToMaintenance => "إلى الصيانة",
        ReturnLineOutcome.ToRetirement => "للتكهين",
        ReturnLineOutcome.Lost => "مفقود",
        _ => "—",
    };

    public static string Ar(RetirementReason r) => r switch
    {
        RetirementReason.Damaged => "تالف",
        RetirementReason.Obsolete => "متقادم",
        RetirementReason.Unusable => "غير صالح للاستخدام",
        RetirementReason.Lost => "مفقود",
        RetirementReason.Expired => "منتهي الصلاحية",
        RetirementReason.Other => "أخرى",
        _ => "—",
    };

    public static string Ar(DisposalMethod d) => d switch
    {
        DisposalMethod.Scrap => "إتلاف",
        DisposalMethod.DonateOut => "تبرع لجهة أخرى",
        DisposalMethod.Sell => "بيع",
        DisposalMethod.ReturnToDonor => "إرجاع للمتبرع",
        DisposalMethod.Other => "أخرى",
        _ => "—",
    };

    public static string Ar(RetirementStatus s) => s switch
    {
        RetirementStatus.Pending => "بانتظار الاعتماد",
        RetirementStatus.Approved => "معتمد",
        RetirementStatus.Rejected => "مرفوض",
        RetirementStatus.Cancelled => "ملغى",
        _ => "—",
    };
}
