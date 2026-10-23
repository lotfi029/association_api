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
internal enum MemberStatus : byte
{
    Active = 1,
    Deceased = 2,
    Left = 3,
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
        FamilyRelation.Head => "رب الأسرة",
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

    public static string StatusAr(MemberStatus status) => status switch
    {
        MemberStatus.Active => "نشط",
        MemberStatus.Deceased => "متوفى",
        _ => "ترك الأسرة",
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
        FamilyEventKind.HeadChanged => "تغيير رب الأسرة",
        FamilyEventKind.MembersMovedOut => "نقل أفراد إلى أسرة أخرى",
        FamilyEventKind.MembersMovedIn => "انضمام أفراد من أسرة أخرى",
        FamilyEventKind.Split => "فصل أفراد في أسرة جديدة",
        FamilyEventKind.MergedInto => "دمج في أسرة أخرى",
        FamilyEventKind.MergedFrom => "دمج أسرة فيها",
        _ => "تغيير حالة فرد",
    };
}
