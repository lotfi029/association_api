using System.Globalization;
using Beneficiaries.Application.Features.FamilyMoney;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks.Documents;
using static BuildingBlocks.Documents.ArabicFormat;

namespace Beneficiaries.Application.Features.Export;

/// <summary>Who issued the file, when, and its number - printed under the header.</summary>
internal sealed record ExportStamp(string ExportNumber, string IssuedByAr, DateTime IssuedAtUtc);

/// <summary>FC A4/A5 (plan §6): the family dossier, reproducing <c>docs/export-samples/ملف-أسرة-BEN_000101.pdf</c> section by
/// section, as a <see cref="DocumentModel"/> (drawn as PDF and as DOCX from the same blocks): the issue line, the family
/// title with its status and stat cards, then sections 1-10 (any subset). Section 5 exists only with
/// <c>Members.Health</c>; Deceased/Left people are listed and marked (D5); cancelled lines come last (D6).</summary>
internal static class FamilyDossierModel
{
    public const string Title = "ملف المستفيد";
    public const string Confidential = "سري — للاستخدام الداخلي";

    public static DocumentModel Build(FamilyDossier d, OrganizationBranding branding, ExportStamp stamp, IReadOnlySet<int> sections)
    {
        // Design A: the issue time, issuer and export number are in the letterhead's information box (PdfPageInfo.Meta).
        var blocks = new List<DocBlock>();
        FamilySummary f = d.Family;
        FamilyTotals t = f.Totals;
        List<DocBadge> badges = [new(f.StatusAr, f.Status == "Active" ? PdfTheme.Success : PdfTheme.Warning)];
        if (d.IncludeHealth)
        {
            badges.Add(new("يتضمن بيانات صحية", PdfTheme.Danger));
        }

        blocks.Add(new DocTitle(f.NameAr, badges));
        blocks.Add(new DocCards(
        [
            ("الأفراد النشطون / المُعلن", $"{t.MembersCount} / {f.DeclaredHouseholdSize?.ToString(CultureInfo.InvariantCulture) ?? Dash}", false),
            ("إجمالي الدخل", Money(t.TotalIncome), false),
            ("إجمالي المصروفات", Money(t.TotalExpenses), false),
            ("صافي الدخل", Money(t.NetIncome), t.NetIncome < 0),
            ("نصيب الفرد", Money(t.IncomePerCapita), t.IncomePerCapita < 0),
            ("احتياجات مفتوحة", t.OpenNeedsCount.ToString(CultureInfo.InvariantCulture), false),
        ]));
        if (sections.Contains(1))
        {
            FamilyData(blocks, d);
        }

        if (sections.Contains(2))
        {
            People(blocks, d);
        }

        if (sections.Contains(3))
        {
            MoneySection(blocks, d);
        }

        if (sections.Contains(4))
        {
            Needs(blocks, d, sensitive: false, 4);
        }

        if (sections.Contains(5) && d.IncludeHealth)
        {
            Needs(blocks, d, sensitive: true, 5);
        }

        if (sections.Contains(6))
        {
            Housing(blocks, d);
        }

        if (sections.Contains(7))
        {
            Research(blocks, d);
        }

        if (sections.Contains(8))
        {
            Aid(blocks, d);
        }

        if (sections.Contains(9))
        {
            Attachments(blocks, d);
        }

        if (sections.Contains(10))
        {
            History(blocks, d);
        }

        blocks.Add(new DocText(
            $"سري — يحتوي على بيانات شخصية{(d.IncludeHealth ? " وصحية" : "")}. للاستخدام الداخلي في {branding.Name} فقط، ولا يُسلَّم لغير المختصين.", DocTextStyle.Center));
        return new DocumentModel(
            new PdfPageInfo(Title, $"رقم المستفيد {f.FamilyNumber}", stamp.ExportNumber, $"{f.FamilyNumber} · {stamp.ExportNumber}", Confidential,
                stamp.IssuedByAr, stamp.IssuedAtUtc), blocks);
    }

    private static void FamilyData(List<DocBlock> blocks, FamilyDossier d)
    {
        FamilySummary f = d.Family;
        blocks.Add(new DocSection(1, "بيانات المستفيد"));
        blocks.Add(new DocKeyValues(
        [
            ("رقم المستفيد", f.FamilyNumber), ("اسم المستفيد", f.NameAr),
            ("حالة المستفيد", $"{f.StatusAr} — منذ {Date(f.StatusSince)}"), ("هاتف التواصل", Text(f.Phone)),
            ("المحافظة", Text(f.StandardAddress.GovernorateAr)), ("المركز / القسم", Text(f.StandardAddress.CenterAr)),
            ("القرية / الشياخة", Text(f.StandardAddress.VillageAr)), ("العنوان التفصيلي", Text(f.StandardAddress.Detail)),
            ("الأولوية", Text(f.Priority?.NameAr)), ("حالة الدخل", Text(f.IncomeStatus?.NameAr)),
            ("تصنيف الخدمة", f.CaseTypes.Count == 0 ? Dash : string.Join("، ", f.CaseTypes.Select(x => x.NameAr))), ("تاريخ التسجيل", Date(f.RegisteredOn)),
            ("بنك الطعام", YesNo(f.BenefitsFromFoodBank, "تستفيد", "لا تستفيد")), ("بطاقة التموين", YesNo(f.HasRationCard, "لديها", "ليس لديها")),
            ("عدد الأفراد المُعلن", f.DeclaredHouseholdSize?.ToString(CultureInfo.InvariantCulture) ?? Dash), ("ملاحظات", Text(f.Notes)),
        ]));
    }

    private static void People(List<DocBlock> blocks, FamilyDossier d)
    {
        List<PdfColumn> columns =
        [
            // «الاسم» holds a person's number and «الهوية» a national number of 14 digits, each on one line in Word too.
            new("م", 0.35f), new("الاسم", 2.2f), new("الصلة", 0.8f), new("الهوية", 2), new("تاريخ الميلاد / السن", 1.4f),
            new("النوع", 0.7f), new("الحالة الاجتماعية", 1.2f), new("التعليم", 0.9f), new("العمل / المهنة", 1.1f),
        ];
        if (d.IncludeHealth)
        {
            columns.Add(new("الصحة", 0.9f));
        }

        columns.Add(new("الحالة", 1));
        int i = 0;
        List<IReadOnlyList<string>> rows = [.. d.People.Select(p =>
        {
            List<string> cells =
            [
                (++i).ToString(CultureInfo.InvariantCulture),
                string.Join("\n", new[] { p.FullNameAr, p.IsHead ? "العائل" : null, p.BeneficiaryNumber, p.Nickname is null ? null : $"«{p.Nickname}»" }.Where(x => x is not null)),
                Relation(p),
                $"{p.IdTypeAr}\n{Text(p.NationalId)}{(p.IdentityComplete ? "" : "\n(هوية ناقصة)")}",
                $"{Date(p.DateOfBirth)}\n{Age(p.AgeYears)}",
                Gender(p.Gender),
                Text(p.SocialStatus?.NameAr),
                Join(" / ", p.EducationStatus?.NameAr, p.EducationDetail),
                Join("\n", p.WorkStatus?.NameAr, p.Occupation),
            ];
            if (d.IncludeHealth)
            {
                cells.Add(Join("\n", p.HealthStatus?.NameAr, p.HasDisability == true ? "إعاقة" : null));
            }

            cells.Add(p.Status == "Active"
                ? (p.IsWaiting ? $"{p.StatusAr}\nقائمة انتظار" : p.StatusAr)
                : $"{p.StatusAr} — {Date(p.StatusDate)}");
            return (IReadOnlyList<string>)cells;
        })];
        blocks.Add(new DocSection(2, "أفراد الأسرة"));
        blocks.Add(new DocTable(columns, rows));
    }

    private static void MoneySection(List<DocBlock> blocks, FamilyDossier d)
    {
        string Person(MoneyLineDto l) => l.BeneficiaryNameAr is null ? "الأسرة" : PersonLabel(d, l.BeneficiaryId, l.BeneficiaryNameAr);
        string Note(MoneyLineDto l) => l.IsRestricted ? Dash : Text(l.Note);
        FamilyTotals t = d.Family.Totals;
        blocks.Add(new DocSection(3, "الدخل والمصروفات الشهرية"));
        // D26: income has no need link.
        blocks.Add(new DocTable(
            [new("لمن", 2), new("نوع الدخل", 2), new("المبلغ", 1), new("ملاحظة", 1.4f)],
            [.. d.Incomes.Lines.Select(l => (IReadOnlyList<string>)[Person(l), l.TypeAr, Money(l.Amount), Note(l)])],
            ["إجمالي الدخل", "", Money(d.Incomes.Total), ""]));
        // D28: a completed expense line is shown «لا يُحتسب» and left out of the total.
        blocks.Add(new DocTable(
            [new("لمن", 2), new("نوع المصروف", 2), new("الحالة", 1.8f), new("المبلغ", 1), new("ملاحظة", 1.4f)],
            [.. d.Expenses.Lines.Select(l => (IReadOnlyList<string>)[Person(l), l.TypeAr, FamilyMoneyReader.StatusAr(l.Status), Money(l.Amount), Note(l)])],
            ["إجمالي المصروفات", "", "", Money(d.Expenses.Total), ""]));
        blocks.Add(new DocText($"صافي الدخل / نصيب الفرد (÷ {t.MembersCount}): {Money(t.NetIncome)} / {Money(t.IncomePerCapita)}", DocTextStyle.Bold));
        blocks.Add(new DocText("بنود المتوفين ومن تركوا الأسرة لا تدخل في الإجماليات.", DocTextStyle.Note));
    }

    private static void Needs(List<DocBlock> blocks, FamilyDossier d, bool sensitive, int number)
    {
        List<NeedDetailDto> needs = [.. d.Needs.Where(n => n.Need.IsSensitive == sensitive)];
        blocks.Add(new DocSection(number, sensitive ? "الاحتياجات الطبية" : "الاحتياجات", sensitive ? "بيانات صحية — صلاحية صحية" : null));
        if (needs.Count == 0)
        {
            blocks.Add(new DocText(PdfBlocks.Empty, DocTextStyle.Center));
        }
        else
        {
            blocks.Add(new DocTable(
                // The number column fits NED-yyyy-nnnnnn on one line.
                [new("الرقم", 1.6f), new("لمن", 1.4f), new("الاحتياج", 1.6f), new("النوع", 0.8f), new("الكمية / المبلغ", 1.1f), new("الأولوية", 0.8f), new("مطلوب قبل", 0.9f), new("الحالة", 1.2f)],
                [.. needs.Select(n => NeedRow(n.Need))]));
        }

        foreach (NeedDetailDto n in needs.Where(n => n.Documents.Count > 0))
        {
            blocks.Add(new DocText($"مستندات {n.Need.Number}: " + string.Join(" · ", n.Documents.Select(x => $"{x.DocumentTypeAr}: {x.Title} ({Date(x.DocumentDate)})")), DocTextStyle.Small));
        }

        if (!sensitive)
        {
            // NWF Q3: the open count and the open finance amount replace the old line figures.
            FamilyTotals t = d.Family.Totals;
            blocks.Add(new DocText(
                $"الاحتياجات (عدا الملغاة): {t.TotalNeedsCount} — المفتوحة: {t.OpenNeedsCount} — مبلغ الاحتياجات المالية المفتوحة: {Money(t.OpenFinanceAmount)}."
                + (d.IncludeHealth ? " الاحتياجات الطبية في القسم التالي." : ""), DocTextStyle.Note));
        }
    }

    private static IReadOnlyList<string> NeedRow(NeedDto n) =>
    [
        n.Number, Text(n.BeneficiaryNameAr ?? "الأسرة"), Text(n.Description is null ? LinePath(n.CategoryPathAr) : $"{LinePath(n.CategoryPathAr)}\n{n.Description}"),
        n.KindAr, n.Amount is null && n.Quantity is null ? Dash : n.Quantity is decimal q ? $"{Number(q)} {n.UnitNameAr ?? ""}".TrimEnd() : Money(n.Amount),
        n.PriorityAr, Date(n.NeededBy),
        n.Status == "Draft" ? n.StatusAr : $"{n.StatusAr}\nمنذ {Date(n.StatusDate)}{(n.StatusReason is null ? "" : $" — {n.StatusReason}")}",
    ];

    /// <summary>The need's node without its root («باطنة › متابعة مرض مزمن» under طبي).</summary>
    public static string LinePath(string path)
    {
        int i = path.IndexOf(" › ", StringComparison.Ordinal);
        return i < 0 ? path : path[(i + 3)..];
    }

    private static void Housing(List<DocBlock> blocks, FamilyDossier d)
    {
        HousingDto h = d.Housing;
        blocks.Add(new DocSection(6, "وصف السكن"));
        blocks.Add(new DocKeyValues(
        [
            ("نوع المسكن", Text(h.DwellingTypeAr)), ("الحيازة", Text(h.TenureAr)), ("عدد الطوابق", h.FloorsCount?.ToString(CultureInfo.InvariantCulture) ?? Dash),
            ("عدد الحجرات", h.RoomsCount?.ToString(CultureInfo.InvariantCulture) ?? Dash), ("دورة المياه", Text(h.BathroomAr)), ("السقف", Text(h.RoofAr)),
            ("الحوائط", Text(h.WallsAr)), ("الأرضية", Text(h.FlooringAr)), ("الدهان", Text(h.PaintAr)),
            ("الوصف العام", Text(h.OverallConditionAr)), ("ملاحظات", Text(h.Notes)),
        ], Columns: 3));
    }

    private static void Research(List<DocBlock> blocks, FamilyDossier d)
    {
        ResearchDto r = d.Research;
        string aid = string.Join("، ", new[] { r.AidInKind ? "مساعدة عينية" : null, r.AidCash ? "قيمة مالية / نقدي" : null }.Where(x => x is not null));
        blocks.Add(new DocSection(7, "رأي الباحث الاجتماعي والمراجع"));
        blocks.Add(new DocKeyValues(
        [
            ("الباحث", Text(r.ResearcherName)), ("تاريخ البحث", Date(r.ResearchDate)),
            ("رأي الباحث", Text(r.ResearcherOpinionAr)), ("نوع المساعدة", aid.Length == 0 ? Dash : aid),
            ("المراجع", Text(r.ReviewerName)), ("تاريخ المراجعة", Date(r.ReviewDate)),
        ]));
        blocks.Add(new DocColumns(
        [
            [new DocText("ملاحظات الباحث:", DocTextStyle.Bold), new DocText(Text(r.ResearcherNotes)), new DocText("التوقيع: ........................")],
            [new DocText("ملاحظات المراجع / اللجنة:", DocTextStyle.Bold), new DocText(Text(r.ReviewerNotes)), new DocText("التوقيع: ........................")],
        ]));
    }

    private static void Aid(List<DocBlock> blocks, FamilyDossier d)
    {
        blocks.Add(new DocSection(8, "ملخص المساعدات المسجلة"));
        blocks.Add(new DocTable(
            [new("الوحدة", 1), new("النوع", 2), new("العدد", 0.7f), new("منها ملغاة", 0.7f)],
            [.. d.Aid.Select(a => (IReadOnlyList<string>)[a.ModuleAr, a.KindAr, a.Count.ToString(CultureInfo.InvariantCulture), a.Cancelled.ToString(CultureInfo.InvariantCulture)])]));
        blocks.Add(new DocText("أعداد من وحدات الحسابات والمخزون والمطبخ؛ التفاصيل في كل وحدة.", DocTextStyle.Note));
    }

    private static void Attachments(List<DocBlock> blocks, FamilyDossier d)
    {
        blocks.Add(new DocSection(9, "المرفقات"));
        blocks.Add(new DocTable(
            [new("المرفق", 3), new("يخص", 1.6f), new("النوع", 0.7f), new("تاريخ الرفع", 0.9f)],
            [.. d.Attachments.Select(a => (IReadOnlyList<string>)[a.Title, a.OwnerAr, a.KindAr, Date(LocalDate(a.UploadedAtUtc))])]));
        blocks.Add(new DocText("تُسرد المرفقات بأسمائها فقط ولا تُضمَّن ملفاتها.", DocTextStyle.Note));
    }

    private static void History(List<DocBlock> blocks, FamilyDossier d)
    {
        blocks.Add(new DocSection(10, "سجل المستفيد"));
        blocks.Add(new DocTable(
            [new("التاريخ", 1), new("الحدث", 1.5f), new("التفاصيل", 3), new("بواسطة", 1.3f)],
            [.. d.History.Select(h => (IReadOnlyList<string>)[Instant(h.AtUtc), HistoryWords.Event(h), HistoryWords.Details(h), Text(h.UserNameAr)])]));
    }

    public static DateOnly LocalDate(DateTime utc) =>
        DateOnly.FromDateTime(BuildingBlocks.OrganizationCalendar.ToLocalTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc))));

    public static string Relation(BeneficiaryDto p) => p.Relation == "Other" ? Text(p.RelationOther) : p.RelationAr;

    public static string Gender(string? gender) => gender == "Female" ? "أنثى" : gender == "Male" ? "ذكر" : Dash;

    public static string Join(string separator, params string?[] parts) =>
        string.Join(separator, parts.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } j ? j : Dash;

    public static string PersonLabel(FamilyDossier d, Guid? id, string name)
    {
        BeneficiaryDto? p = d.People.FirstOrDefault(x => x.Id == id);
        return p is null ? name : $"{name} ({Relation(p)})";
    }
}

/// <summary>The history rows in Arabic: what changed (entity + action) and a short detail.</summary>
internal static class HistoryWords
{
    public static string Event(FamilyHistoryItem h)
    {
        string action = h.Action switch { "Create" => "إضافة", "Delete" => "حذف", _ => "تعديل" };
        string entity = h.Entity switch
        {
            "Family" => "بيانات المستفيد",
            "Beneficiary" => "فرد",
            "FamilyCaseType" => "تصنيف الخدمة",
            "Attachment" => "مرفق",
            "FamilyHousing" => "بيانات السكن",
            "FamilyResearch" => "بيانات البحث",
            "FamilyIncome" => "بند دخل",
            "FamilyExpense" => "بند مصروف",
            "Need" => "احتياج",
            "NeedLine" => "بند احتياج",
            "NeedDocument" => "مستند احتياج",
            _ => "سجل",
        };
        return $"{action} {entity}";
    }

    public static string Details(FamilyHistoryItem h)
    {
        if (h.NewValues is { } nv && nv.ValueKind == System.Text.Json.JsonValueKind.Object && nv.TryGetProperty("redacted", out System.Text.Json.JsonElement r))
        {
            return r.GetString() ?? ArabicFormat.Dash;
        }

        string number = h.EntityNumber ?? "";
        string cols = h.ChangedColumns.Count == 0 ? "" : $"{h.ChangedColumns.Count} حقل";
        string text = string.Join(" — ", new[] { number, cols }.Where(x => x.Length > 0));
        return text.Length == 0 ? ArabicFormat.Dash : text;
    }
}
