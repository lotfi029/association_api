using System.Globalization;
using Beneficiaries.Contracts;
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
    public const string Title = "ملف الأسرة";
    public const string Confidential = "سري — للاستخدام الداخلي";

    public static DocumentModel Build(FamilyDossier d, OrganizationBranding branding, ExportStamp stamp, IReadOnlySet<int> sections)
    {
        var blocks = new List<DocBlock>
        {
            new DocText($"تاريخ الإصدار: {Instant(stamp.IssuedAtUtc)} (بتوقيت القاهرة) · أصدره: {stamp.IssuedByAr} · رقم الإصدار: {stamp.ExportNumber}", DocTextStyle.Small),
        };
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
            ("احتياجات مفتوحة / بنود انتظار", $"{t.OpenNeedsCount} / {t.WaitingLinesCount}", false),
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
            new PdfPageInfo(Title, $"رقم الأسرة {f.FamilyNumber}", stamp.ExportNumber, $"{f.FamilyNumber} · {stamp.ExportNumber}", Confidential), blocks);
    }

    private static void FamilyData(List<DocBlock> blocks, FamilyDossier d)
    {
        FamilySummary f = d.Family;
        blocks.Add(new DocSection(1, "بيانات الأسرة"));
        blocks.Add(new DocKeyValues(
        [
            ("رقم الأسرة", f.FamilyNumber), ("اسم الأسرة", f.NameAr),
            ("حالة الأسرة", $"{f.StatusAr} — منذ {Date(f.StatusSince)}"), ("هاتف التواصل", Text(f.Phone)),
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
            new("م", 0.4f), new("الاسم", 2), new("الصلة", 0.9f), new("الهوية", 1.6f), new("تاريخ الميلاد / السن", 1.4f),
            new("النوع", 0.6f), new("الحالة الاجتماعية", 1), new("التعليم", 0.9f), new("العمل / المهنة", 1.1f),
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
                string.Join("\n", new[] { p.FullNameAr, p.IsHead ? "رب الأسرة" : null, p.BeneficiaryNumber, p.Nickname is null ? null : $"«{p.Nickname}»" }.Where(x => x is not null)),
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
        blocks.Add(new DocSection(2, "المستفيدون (أفراد الأسرة)"));
        blocks.Add(new DocTable(columns, rows));
    }

    private static void MoneySection(List<DocBlock> blocks, FamilyDossier d)
    {
        IReadOnlyList<string> Row(MoneyLineDto l) =>
        [
            l.BeneficiaryNameAr is null ? "الأسرة" : PersonLabel(d, l.BeneficiaryId, l.BeneficiaryNameAr), l.TypeAr,
            l.IsRestricted ? Dash : Text(l.NeedLineAr), Money(l.Amount), l.IsRestricted ? Dash : Text(l.Note),
        ];
        FamilyTotals t = d.Family.Totals;
        blocks.Add(new DocSection(3, "الدخل والمصروفات الشهرية"));
        blocks.Add(new DocTable(
            [new("لمن", 2), new("نوع الدخل", 2), new("مرتبط ببند احتياج", 1.8f), new("المبلغ", 1), new("ملاحظة", 1.4f)],
            [.. d.Incomes.Lines.Select(Row)], ["إجمالي الدخل", "", "", Money(d.Incomes.Total), ""]));
        blocks.Add(new DocTable(
            [new("لمن", 2), new("نوع المصروف", 2), new("مرتبط ببند احتياج", 1.8f), new("المبلغ", 1), new("ملاحظة", 1.4f)],
            [.. d.Expenses.Lines.Select(Row)], ["إجمالي المصروفات", "", "", Money(d.Expenses.Total), ""]));
        blocks.Add(new DocText($"صافي الدخل / نصيب الفرد (÷ {t.MembersCount}): {Money(t.NetIncome)} / {Money(t.IncomePerCapita)}", DocTextStyle.Bold));
        blocks.Add(new DocText("بنود المتوفين ومن تركوا الأسرة لا تدخل في الإجماليات.", DocTextStyle.Note));
    }

    private static void Needs(List<DocBlock> blocks, FamilyDossier d, bool sensitive, int number)
    {
        List<NeedDto> needs = [.. d.Needs.Where(n => n.IsSensitive == sensitive)];
        blocks.Add(new DocSection(number, sensitive ? "الاحتياجات الطبية" : "الاحتياجات", sensitive ? "بيانات صحية — صلاحية صحية" : null));
        if (needs.Count == 0)
        {
            blocks.Add(new DocText(PdfBlocks.Empty, DocTextStyle.Center));
        }

        foreach (NeedDto n in needs)
        {
            var inner = new List<DocBlock>
            {
                new DocText($"{n.RootAr} — {n.BeneficiaryNameAr ?? "الأسرة"} {n.NeedNumber} · {n.StatusAr} · مرة واحدة {Money(n.OneTimeCost)} · شهريًا {Money(n.MonthlyCost)}", DocTextStyle.Bold),
                new DocTable(
                    [new("البند", 1.6f), new("الوصف", 1.8f), new("الكمية × السعر", 1.3f), new("الإجمالي", 0.9f), new("التكرار", 0.7f), new("منذ / مطلوب قبل", 1), new("الجهة", 1), new("الحالة", 1.4f)],
                    [.. n.Lines.Select(l => (IReadOnlyList<string>)
                    [
                        LinePath(l.CategoryPathAr), Text(l.Description), $"{Number(l.Quantity)} {l.Unit ?? ""} × {Money(l.UnitCost)}".Replace("  ", " ", StringComparison.Ordinal),
                        Money(l.TotalCost), l.FrequencyAr, $"{Date(l.StartDate)}\n{Date(l.NeededBy)}", Text(l.ProviderOrPlace),
                        l.Status is "Waiting" or "Cancelled" ? $"{l.StatusAr}\nمنذ {Date(l.StatusDate)}{(l.StatusNote is null ? "" : $" — {l.StatusNote}")}" : l.StatusAr,
                    ])]),
            };
            if (n.Documents.Count > 0)
            {
                inner.Add(new DocText("المستندات: " + string.Join(" · ", n.Documents.Select(x => $"{x.DocumentTypeAr}: {x.Title} ({Date(x.DocumentDate)})")), DocTextStyle.Small));
            }

            blocks.Add(new DocBox(inner));
        }

        if (!sensitive)
        {
            FamilyTotals t = d.Family.Totals;
            blocks.Add(new DocText(
                $"الاحتياجات (عدا الملغاة): {t.TotalNeedsCount} — المفتوحة: {t.OpenNeedsCount} — بنود في الانتظار: {t.WaitingLinesCount} — تكلفة البنود المفتوحة: مرة واحدة {Money(t.OpenNeedsOneTimeCost)}، شهريًا {Money(t.OpenNeedsMonthlyCost)}."
                + (d.IncludeHealth ? " الاحتياجات الطبية في القسم التالي." : ""), DocTextStyle.Note));
        }
    }

    /// <summary>The line's item without its root («باطنة › متابعة مرض مزمن» under طبي).</summary>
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
        blocks.Add(new DocSection(10, "سجل الأسرة"));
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
            "Family" => "بيانات الأسرة",
            "Beneficiary" => "مستفيد",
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
