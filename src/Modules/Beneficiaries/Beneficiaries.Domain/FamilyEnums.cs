namespace Beneficiaries.Domain;

/// <summary>FAM-A1 (plan §2.2): a member's relation to the family's CURRENT head. Changing the head or moving members asks
/// for every affected member's relation again (plan §3.3). <see cref="Other"/> needs <c>RelationOther</c>.</summary>
internal enum FamilyRelation : byte
{
    Head = 1,
    Husband = 2,
    Wife = 3,
    Son = 4,
    Daughter = 5,
    Father = 6,
    Mother = 7,
    Brother = 8,
    Sister = 9,
    Grandson = 10,
    Granddaughter = 11,
    Other = 12,
}

/// <summary>FAM-A1: a member is never deleted in normal use (plan §4.6); death or leaving is a status with a date and a
/// reason. The family's own <c>IsActive</c> carries the family's state.</summary>
internal enum BeneficiaryStatus : byte
{
    Active = 1,
    Deceased = 2,
    Left = 3,
}

/// <summary>FC A1 (schema v5 §6): the family's state. Waiting doesn't block aid (W2); Suspended warns in the aid pickers;
/// Inactive refuses new links. Append only.</summary>
internal enum FamilyStatus : byte
{
    Active = 1,
    Waiting = 2,
    Suspended = 3,
    Inactive = 4,
}

/// <summary>FC A1 (decision E1, schema v5 §6): how a person is identified. <see cref="NationalId"/> (Egyptian, 14 digits)
/// derives the date of birth and gender; the other two need them typed. Append only.</summary>
internal enum IdType : byte
{
    NationalId = 1,
    Passport = 2,
    RefugeeCard = 3,
}

/// <summary>FAM-A1 (plan §2.4): what a <see cref="FamilyEvent"/> records.</summary>
internal enum FamilyEventKind : byte
{
    HeadChanged = 1,
    MembersMovedOut = 2,
    MembersMovedIn = 3,
    Split = 4,
    MergedInto = 5,
    MergedFrom = 6,
    MemberStatusChanged = 7,

    // LR (plan §7.1, D-L5): the «الإعارة» category - written by the lending integration handlers (one row each). The
    // sentence is the ReasonText; never the purpose text or a need category (D15).
    LendingHandedOver = 8,
    LendingPeriodChanged = 9,
    LendingItemsReturned = 10,
    LentUnitRetired = 11,
    MemberDiedWithLending = 12,
    LendingMovedByMerge = 13,

    /// <summary>LR-FIX-1: a device lost on this family's loan (and retired) was found.</summary>
    LentUnitFound = 14,
}

/// <summary>FAM-A1 (plan §2.4): why the family's structure changed - وفاة · طلاق / انفصال · زواج · سفر · عجز · تصحيح بيانات ·
/// أخرى. Every structural change needs one, plus a 3..500 character text.</summary>
internal enum FamilyReasonKind : byte
{
    Death = 1,
    Divorce = 2,
    Marriage = 3,
    Travel = 4,
    Disability = 5,
    DataCorrection = 6,
    Other = 7,
}

/// <summary>FAM-A1: the Arabic words shown for the family enums - one place, used by the reads, the national-id conflict
/// message (plan §3.1) and the event history.</summary>
internal static class FamilyLabels
{
    public static string RelationAr(FamilyRelation relation, string? other) => relation switch
    {
        FamilyRelation.Head => "العائل",
        FamilyRelation.Husband => "زوج",
        FamilyRelation.Wife => "زوجة",
        FamilyRelation.Son => "ابن",
        FamilyRelation.Daughter => "ابنة",
        FamilyRelation.Father => "أب",
        FamilyRelation.Mother => "أم",
        FamilyRelation.Brother => "أخ",
        FamilyRelation.Sister => "أخت",
        FamilyRelation.Grandson => "حفيد",
        FamilyRelation.Granddaughter => "حفيدة",
        _ => string.IsNullOrWhiteSpace(other) ? "أخرى" : other!,
    };

    public static string StatusAr(BeneficiaryStatus status) => status switch
    {
        BeneficiaryStatus.Active => "نشط",
        BeneficiaryStatus.Deceased => "متوفى",
        _ => "ترك الأسرة",
    };

    public static string FamilyStatusAr(FamilyStatus status) => status switch
    {
        FamilyStatus.Active => "نشط",
        FamilyStatus.Waiting => "قائمة انتظار",
        FamilyStatus.Suspended => "موقوف",
        _ => "غير نشط",
    };

    public static string IdTypeAr(IdType type) => type switch
    {
        IdType.NationalId => "رقم قومي",
        IdType.Passport => "جواز سفر",
        _ => "بطاقة لاجئ",
    };

    public static string ReasonAr(FamilyReasonKind reason) => reason switch
    {
        FamilyReasonKind.Death => "وفاة",
        FamilyReasonKind.Divorce => "طلاق / انفصال",
        FamilyReasonKind.Marriage => "زواج",
        FamilyReasonKind.Travel => "سفر",
        FamilyReasonKind.Disability => "عجز",
        FamilyReasonKind.DataCorrection => "تصحيح بيانات",
        _ => "أخرى",
    };

    public static string KindAr(FamilyEventKind kind) => kind switch
    {
        FamilyEventKind.HeadChanged => "تغيير العائل",
        FamilyEventKind.MembersMovedOut => "نقل أفراد إلى مستفيد آخر",
        FamilyEventKind.MembersMovedIn => "انضمام أفراد من مستفيد آخر",
        FamilyEventKind.Split => "فصل أفراد في مستفيد جديد",
        FamilyEventKind.MergedInto => "دمج في مستفيد آخر",
        FamilyEventKind.MergedFrom => "دمج مستفيد فيه",
        FamilyEventKind.LendingHandedOver => "تسليم عهدة معارة",
        FamilyEventKind.LendingPeriodChanged => "تعديل مدة إعارة",
        FamilyEventKind.LendingItemsReturned => "إرجاع عهدة معارة",
        FamilyEventKind.LentUnitRetired => "تكهين جهاز معار",
        FamilyEventKind.MemberDiedWithLending => "وفاة أو مغادرة فرد لديه عهدة",
        FamilyEventKind.LendingMovedByMerge => "انتقال إعارة بالدمج",
        FamilyEventKind.LentUnitFound => "العثور على جهاز مفقود",
        _ => "تغيير حالة فرد",
    };

    /// <summary>LR: the history tab's category - «الإعارة» for the lending kinds, else the structural one.</summary>
    public static bool IsLending(FamilyEventKind kind) => kind >= FamilyEventKind.LendingHandedOver;
}
