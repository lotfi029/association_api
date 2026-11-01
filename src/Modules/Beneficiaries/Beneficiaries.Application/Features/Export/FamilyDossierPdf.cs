using Beneficiaries.Contracts;
using BuildingBlocks.Documents;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using static BuildingBlocks.Documents.ArabicFormat;

namespace Beneficiaries.Application.Features.Export;

/// <summary>Who issued the file, when, and its number - printed under the header.</summary>
internal sealed record ExportStamp(string ExportNumber, string IssuedByAr, DateTime IssuedAtUtc);

/// <summary>FC A4 (plan §6): the family dossier as PDF, reproducing <c>docs/export-samples/ملف-أسرة-BEN_000101.pdf</c>
/// section by section: the issue line, the family title with its status and stat cards, then sections 1-10 (any subset).
/// Section 5 exists only with <c>Members.Health</c>; Deceased/Left people are listed and marked (D5); cancelled lines
/// come last (D6).</summary>
internal static class FamilyDossierPdf
{
    public const string Title = "ملف الأسرة";
    public const string Confidential = "سري — للاستخدام الداخلي";

    public static byte[] Render(FamilyDossier d, OrganizationBranding branding, ExportStamp stamp, IReadOnlySet<int> sections)
    {
        DocumentFonts.EnsureRegistered();
        var info = new PdfPageInfo(Title, $"رقم الأسرة {d.Family.FamilyNumber}", stamp.ExportNumber, $"{d.Family.FamilyNumber} · {stamp.ExportNumber}", Confidential);
        return Document.Create(doc => doc.Page(page =>
        {
            PdfLayout.Page(page, branding, info);
            page.Content().Column(col =>
            {
                col.Spacing(2);
                col.Item().Element(c => IssueLine(c, stamp));
                col.Item().Element(c => TitleBlock(c, d));
                if (sections.Contains(1))
                {
                    col.Item().Element(c => FamilyData(c, d));
                }

                if (sections.Contains(2))
                {
                    col.Item().Element(c => People(c, d));
                }

                if (sections.Contains(3))
                {
                    col.Item().Element(c => MoneySection(c, d));
                }

                if (sections.Contains(4))
                {
                    col.Item().Element(c => Needs(c, d, sensitive: false, 4));
                }

                if (sections.Contains(5) && d.IncludeHealth)
                {
                    col.Item().Element(c => Needs(c, d, sensitive: true, 5));
                }

                if (sections.Contains(6))
                {
                    col.Item().Element(c => Housing(c, d));
                }

                if (sections.Contains(7))
                {
                    col.Item().Element(c => Research(c, d));
                }

                if (sections.Contains(8))
                {
                    col.Item().Element(c => Aid(c, d));
                }

                if (sections.Contains(9))
                {
                    col.Item().Element(c => Attachments(c, d));
                }

                if (sections.Contains(10))
                {
                    col.Item().Element(c => History(c, d));
                }

                col.Item().PaddingTop(10).AlignCenter().Text(
                    $"سري — يحتوي على بيانات شخصية{(d.IncludeHealth ? " وصحية" : "")}. للاستخدام الداخلي في {branding.Name} فقط، ولا يُسلَّم لغير المختصين.")
                    .FontSize(7.5f).FontColor(PdfTheme.Muted);
            });
        })).GeneratePdf();
    }

    private static void IssueLine(IContainer c, ExportStamp stamp) => c.PaddingBottom(4).Row(row =>
    {
        row.RelativeItem().Text($"تاريخ الإصدار: {Instant(stamp.IssuedAtUtc)} (بتوقيت القاهرة)").FontSize(7.5f).FontColor(PdfTheme.Muted);
        row.RelativeItem().AlignCenter().Text($"أصدره: {stamp.IssuedByAr}").FontSize(7.5f).FontColor(PdfTheme.Muted);
        row.RelativeItem().AlignLeft().Text($"رقم الإصدار: {stamp.ExportNumber}").FontSize(7.5f).FontColor(PdfTheme.Muted);
    });

    private static void TitleBlock(IContainer c, FamilyDossier d)
    {
        FamilySummary f = d.Family;
        FamilyTotals t = f.Totals;
        c.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.AutoItem().Text(f.NameAr).FontSize(16).Bold().FontColor(PdfTheme.Navy);
                row.ConstantItem(8);
                row.AutoItem().AlignMiddle().Element(x => x.Badge(f.StatusAr, f.Status == "Active" ? PdfTheme.Success : PdfTheme.Warning));
                if (d.IncludeHealth)
                {
                    row.ConstantItem(5);
                    row.AutoItem().AlignMiddle().Element(x => x.Badge("يتضمن بيانات صحية", PdfTheme.Danger));
                }
            });
            col.Item().PaddingTop(4).Element(x => x.StatCards(
            [
                ("الأفراد النشطون / المُعلن", $"{t.MembersCount} / {f.DeclaredHouseholdSize?.ToString() ?? Dash}", false),
                ("إجمالي الدخل", Money(t.TotalIncome), false),
                ("إجمالي المصروفات", Money(t.TotalExpenses), false),
                ("صافي الدخل", Money(t.NetIncome), t.NetIncome < 0),
                ("نصيب الفرد", Money(t.IncomePerCapita), t.IncomePerCapita < 0),
                ("احتياجات مفتوحة / بنود انتظار", $"{t.OpenNeedsCount} / {t.WaitingLinesCount}", false),
            ]));
        });
    }

    private static void FamilyData(IContainer c, FamilyDossier d)
    {
        FamilySummary f = d.Family;
        c.Column(col =>
        {
            col.Item().SectionTitle(1, "بيانات الأسرة");
            col.Item().KeyValueGrid(
            [
                ("رقم الأسرة", f.FamilyNumber), ("اسم الأسرة", f.NameAr),
                ("حالة الأسرة", $"{f.StatusAr} — منذ {Date(f.StatusSince)}"), ("هاتف التواصل", Text(f.Phone)),
                ("المحافظة", Text(f.StandardAddress.GovernorateAr)), ("المركز / القسم", Text(f.StandardAddress.CenterAr)),
                ("القرية / الشياخة", Text(f.StandardAddress.VillageAr)), ("العنوان التفصيلي", Text(f.StandardAddress.Detail)),
                ("الأولوية", Text(f.Priority?.NameAr)), ("حالة الدخل", Text(f.IncomeStatus?.NameAr)),
                ("تصنيف الخدمة", f.CaseTypes.Count == 0 ? Dash : string.Join("، ", f.CaseTypes.Select(x => x.NameAr))), ("تاريخ التسجيل", Date(f.RegisteredOn)),
                ("بنك الطعام", YesNo(f.BenefitsFromFoodBank, "تستفيد", "لا تستفيد")), ("بطاقة التموين", YesNo(f.HasRationCard, "لديها", "ليس لديها")),
                ("عدد الأفراد المُعلن", f.DeclaredHouseholdSize?.ToString() ?? Dash), ("ملاحظات", Text(f.Notes)),
            ]);
        });
    }

    private static void People(IContainer c, FamilyDossier d)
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
        IEnumerable<IReadOnlyList<string>> rows = d.People.Select(p =>
        {
            List<string> cells =
            [
                (++i).ToString(System.Globalization.CultureInfo.InvariantCulture),
                string.Join("\n", new[] { p.FullNameAr, p.IsHead ? "رب الأسرة" : null, p.BeneficiaryNumber, p.Nickname is null ? null : $"«{p.Nickname}»" }.Where(x => x is not null)),
                p.Relation == "Other" ? Text(p.RelationOther) : p.RelationAr,
                $"{p.IdTypeAr}\n{Text(p.NationalId)}{(p.IdentityComplete ? "" : "\n(هوية ناقصة)")}",
                $"{Date(p.DateOfBirth)}\n{Age(p.AgeYears)}",
                p.Gender == "Female" ? "أنثى" : p.Gender == "Male" ? "ذكر" : Dash,
                Text(p.SocialStatus?.NameAr),
                string.Join(" / ", new[] { p.EducationStatus?.NameAr, p.EducationDetail }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } e ? e : Dash,
                string.Join("\n", new[] { p.WorkStatus?.NameAr, p.Occupation }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } w ? w : Dash,
            ];
            if (d.IncludeHealth)
            {
                cells.Add(string.Join("\n", new[] { p.HealthStatus?.NameAr, p.HasDisability == true ? "إعاقة" : null }.Where(x => x is not null)) is { Length: > 0 } h ? h : Dash);
            }

            cells.Add(p.Status == "Active"
                ? (p.IsWaiting ? $"{p.StatusAr}\nقائمة انتظار" : p.StatusAr)
                : $"{p.StatusAr} — {Date(p.StatusDate)}");
            return (IReadOnlyList<string>)cells;
        });
        c.Column(col =>
        {
            col.Item().SectionTitle(2, "المستفيدون (أفراد الأسرة)");
            col.Item().DataTable(columns, rows);
        });
    }

    private static void MoneySection(IContainer c, FamilyDossier d)
    {
        IReadOnlyList<string> Row(MoneyLineDto l) =>
        [
            l.BeneficiaryNameAr is null ? "الأسرة" : PersonLabel(d, l.BeneficiaryId, l.BeneficiaryNameAr), l.TypeAr,
            l.IsRestricted ? Dash : Text(l.NeedLineAr), ArabicFormat.Money(l.Amount), l.IsRestricted ? Dash : Text(l.Note),
        ];
        FamilyTotals t = d.Family.Totals;
        c.Column(col =>
        {
            col.Item().SectionTitle(3, "الدخل والمصروفات الشهرية");
            col.Item().DataTable(
                [new("لمن", 2), new("نوع الدخل", 2), new("مرتبط ببند احتياج", 1.8f), new("المبلغ", 1), new("ملاحظة", 1.4f)],
                d.Incomes.Lines.Select(Row), ["إجمالي الدخل", "", "", ArabicFormat.Money(d.Incomes.Total), ""]);
            col.Item().PaddingTop(6).DataTable(
                [new("لمن", 2), new("نوع المصروف", 2), new("مرتبط ببند احتياج", 1.8f), new("المبلغ", 1), new("ملاحظة", 1.4f)],
                d.Expenses.Lines.Select(Row), ["إجمالي المصروفات", "", "", ArabicFormat.Money(d.Expenses.Total), ""]);
            col.Item().PaddingTop(4).Text($"صافي الدخل / نصيب الفرد (÷ {t.MembersCount}): {ArabicFormat.Money(t.NetIncome)} / {ArabicFormat.Money(t.IncomePerCapita)}").Bold();
            col.Item().Note("بنود المتوفين ومن تركوا الأسرة لا تدخل في الإجماليات.");
        });
    }

    private static void Needs(IContainer c, FamilyDossier d, bool sensitive, int number)
    {
        List<NeedDto> needs = [.. d.Needs.Where(n => n.IsSensitive == sensitive)];
        c.Column(col =>
        {
            col.Item().SectionTitle(number, sensitive ? "الاحتياجات الطبية" : "الاحتياجات", sensitive ? "بيانات صحية — صلاحية صحية" : null);
            if (needs.Count == 0)
            {
                col.Item().Border(0.5f).BorderColor(PdfTheme.Line).Padding(6).AlignCenter().Text(PdfBlocks.Empty).FontColor(PdfTheme.Muted);
            }

            foreach (NeedDto n in needs)
            {
                col.Item().PaddingTop(6).Element(x => Need(x, n));
            }

            if (!sensitive)
            {
                FamilyTotals t = d.Family.Totals;
                col.Item().Note(
                    $"الاحتياجات (عدا الملغاة): {t.TotalNeedsCount} — المفتوحة: {t.OpenNeedsCount} — بنود في الانتظار: {t.WaitingLinesCount} — تكلفة البنود المفتوحة: مرة واحدة {ArabicFormat.Money(t.OpenNeedsOneTimeCost)}، شهريًا {ArabicFormat.Money(t.OpenNeedsMonthlyCost)}."
                    + (d.IncludeHealth ? " الاحتياجات الطبية في القسم التالي." : ""));
            }
        });
    }

    private static void Need(IContainer c, NeedDto n) => c.Border(0.5f).BorderColor(PdfTheme.Line).Padding(5).Column(col =>
    {
        col.Item().Row(row =>
        {
            row.AutoItem().Text($"{n.RootAr} — {n.BeneficiaryNameAr ?? "الأسرة"} {n.NeedNumber}").Bold().FontColor(PdfTheme.Navy);
            row.ConstantItem(6);
            row.AutoItem().Element(x => x.Badge(n.StatusAr, n.Status is "Cancelled" ? PdfTheme.Muted : n.Status is "Fulfilled" ? PdfTheme.Success : PdfTheme.Teal));
            row.RelativeItem().AlignLeft().Text($"مرة واحدة {ArabicFormat.Money(n.OneTimeCost)} · شهريًا {ArabicFormat.Money(n.MonthlyCost)}").FontSize(8);
        });
        col.Item().PaddingTop(3).DataTable(
            [new("البند", 1.6f), new("الوصف", 1.8f), new("الكمية × السعر", 1.3f), new("الإجمالي", 0.9f), new("التكرار", 0.7f), new("منذ / مطلوب قبل", 1), new("الجهة", 1), new("الحالة", 1.4f)],
            n.Lines.Select(l => (IReadOnlyList<string>)
            [
                LinePath(l.CategoryPathAr), Text(l.Description), $"{Number(l.Quantity)} {l.Unit ?? ""} × {ArabicFormat.Money(l.UnitCost)}".Replace("  ", " "),
                ArabicFormat.Money(l.TotalCost), l.FrequencyAr, $"{Date(l.StartDate)}\n{Date(l.NeededBy)}", Text(l.ProviderOrPlace),
                l.Status is "Waiting" or "Cancelled" ? $"{l.StatusAr}\nمنذ {Date(l.StatusDate)}{(l.StatusNote is null ? "" : $" — {l.StatusNote}")}" : l.StatusAr,
            ]));
        if (n.Documents.Count > 0)
        {
            col.Item().PaddingTop(3).Text("المستندات: " + string.Join(" · ", n.Documents.Select(x => $"{x.DocumentTypeAr}: {x.Title} ({Date(x.DocumentDate)})"))).FontSize(7.5f);
        }
    });

    /// <summary>The line's item without its root («باطنة › متابعة مرض مزمن» under طبي).</summary>
    private static string LinePath(string path)
    {
        int i = path.IndexOf(" › ", StringComparison.Ordinal);
        return i < 0 ? path : path[(i + 3)..];
    }

    private static void Housing(IContainer c, FamilyDossier d)
    {
        HousingDto h = d.Housing;
        c.Column(col =>
        {
            col.Item().SectionTitle(6, "وصف السكن");
            col.Item().KeyValueGrid(
            [
                ("نوع المسكن", Text(h.DwellingTypeAr)), ("الحيازة", Text(h.TenureAr)), ("عدد الطوابق", h.FloorsCount?.ToString() ?? Dash),
                ("عدد الحجرات", h.RoomsCount?.ToString() ?? Dash), ("دورة المياه", Text(h.BathroomAr)), ("السقف", Text(h.RoofAr)),
                ("الحوائط", Text(h.WallsAr)), ("الأرضية", Text(h.FlooringAr)), ("الدهان", Text(h.PaintAr)),
                ("الوصف العام", Text(h.OverallConditionAr)), ("ملاحظات", Text(h.Notes)),
            ], columns: 3);
        });
    }

    private static void Research(IContainer c, FamilyDossier d)
    {
        ResearchDto r = d.Research;
        string aid = string.Join("، ", new[] { r.AidInKind ? "مساعدة عينية" : null, r.AidCash ? "قيمة مالية / نقدي" : null }.Where(x => x is not null));
        c.Column(col =>
        {
            col.Item().SectionTitle(7, "رأي الباحث الاجتماعي والمراجع");
            col.Item().KeyValueGrid(
            [
                ("الباحث", Text(r.ResearcherName)), ("تاريخ البحث", Date(r.ResearchDate)),
                ("رأي الباحث", Text(r.ResearcherOpinionAr)), ("نوع المساعدة", aid.Length == 0 ? Dash : aid),
                ("المراجع", Text(r.ReviewerName)), ("تاريخ المراجعة", Date(r.ReviewDate)),
            ]);
            col.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem().Column(x =>
                {
                    x.Item().Text("ملاحظات الباحث:").Bold();
                    x.Item().Text(Text(r.ResearcherNotes));
                    x.Item().PaddingTop(10).Text("التوقيع: ........................");
                });
                row.ConstantItem(12);
                row.RelativeItem().Column(x =>
                {
                    x.Item().Text("ملاحظات المراجع / اللجنة:").Bold();
                    x.Item().Text(Text(r.ReviewerNotes));
                    x.Item().PaddingTop(10).Text("التوقيع: ........................");
                });
            });
        });
    }

    private static void Aid(IContainer c, FamilyDossier d) => c.Column(col =>
    {
        col.Item().SectionTitle(8, "ملخص المساعدات المسجلة");
        col.Item().DataTable(
            [new("الوحدة", 1), new("النوع", 2), new("العدد", 0.7f), new("منها ملغاة", 0.7f)],
            d.Aid.Select(a => (IReadOnlyList<string>)[a.ModuleAr, a.KindAr, a.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), a.Cancelled.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
        col.Item().Note("أعداد من وحدات الحسابات والمخزون والمطبخ؛ التفاصيل في كل وحدة.");
    });

    private static void Attachments(IContainer c, FamilyDossier d) => c.Column(col =>
    {
        col.Item().SectionTitle(9, "المرفقات");
        col.Item().DataTable(
            [new("المرفق", 3), new("يخص", 1.6f), new("النوع", 0.7f), new("تاريخ الرفع", 0.9f)],
            d.Attachments.Select(a => (IReadOnlyList<string>)[a.Title, a.OwnerAr, a.KindAr, Date(DateOnly.FromDateTime(BuildingBlocks.OrganizationCalendar.ToLocalTime(new DateTimeOffset(DateTime.SpecifyKind(a.UploadedAtUtc, DateTimeKind.Utc)))))]));
        col.Item().Note("تُسرد المرفقات بأسمائها فقط ولا تُضمَّن ملفاتها.");
    });

    private static void History(IContainer c, FamilyDossier d) => c.Column(col =>
    {
        col.Item().SectionTitle(10, "سجل الأسرة");
        col.Item().DataTable(
            [new("التاريخ", 1), new("الحدث", 1.5f), new("التفاصيل", 3), new("بواسطة", 1.3f)],
            d.History.Select(h => (IReadOnlyList<string>)[Instant(h.AtUtc), HistoryWords.Event(h), HistoryWords.Details(h), Text(h.UserNameAr)]));
    });

    public static string PersonLabel(FamilyDossier d, Guid? id, string name)
    {
        BeneficiaryDto? p = d.People.FirstOrDefault(x => x.Id == id);
        return p is null ? name : $"{name} ({(p.Relation == "Other" ? p.RelationOther ?? p.RelationAr : p.RelationAr)})";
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
