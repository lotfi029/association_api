using System.Globalization;
using Beneficiaries.Application.Features.FamilyMoney;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Documents;
using Microsoft.EntityFrameworkCore;
using static BuildingBlocks.Documents.ArabicFormat;

namespace Beneficiaries.Application.Features.Export;

/// <summary>FC A5 (plan §6): what the paper case-study form needs beyond the dossier - the lookup lists it prints whole
/// (income / expense types, the four household roots' items, the case types) and the medical and marriage rows.</summary>
internal sealed record CaseStudyFormData(
    FamilyDossier? Dossier, IReadOnlyList<(string Name, decimal? Amount)> Incomes, IReadOnlyList<(string Name, decimal? Amount)> Expenses,
    IReadOnlyList<(string Root, IReadOnlyList<(string Item, bool On)> Items)> Household, IReadOnlyList<(string Name, bool On)> CaseTypes,
    IReadOnlyList<IReadOnlyList<string>> Medical, IReadOnlyList<IReadOnlyList<string>> Marriage, bool IncludeHealth);

internal static class CaseStudyFormReader
{
    private const string OpenStatus = "Draft";
    private const string CancelledStatus = "Cancelled";

    private static readonly Guid MedicalRoot = NeedRoots.Medical;
    private static readonly Guid MarriageRoot = NeedRoots.Marriage;
    private static readonly string[] HouseholdRoots = ["أجهزة", "نجارة", "أثاث", "صيانة"];

    /// <param name="dossier">Null = the blank form (structure and lookup lists only).</param>
    public static async Task<CaseStudyFormData> ReadAsync(BeneficiariesDbContext db, FamilyDossier? dossier, bool health, CancellationToken ct)
    {
        List<IncomeType> incomeTypes = await db.IncomeTypes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.NameAr).ToListAsync(ct);
        List<ExpenseType> expenseTypes = await db.ExpenseTypes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.NameAr).ToListAsync(ct);
        var caseTypes = await db.CaseTypes.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.NameAr).Select(c => new { c.Id, c.NameAr }).ToListAsync(ct);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);

        HashSet<Guid> openCategories = [];
        List<IReadOnlyList<string>> medical = [];
        List<IReadOnlyList<string>> marriage = [];
        HashSet<Guid> familyCaseTypes = [];
        if (dossier is not null)
        {
            familyCaseTypes = [.. dossier.Family.CaseTypes.Select(c => c.Id)];
            // NWF Q3: "open" = Draft; one need is one item, so the form ticks the need's own node.
            openCategories = [.. dossier.Needs.Where(n => n.Need.Status == OpenStatus).Select(n => n.Need.CategoryId)];
            if (health)
            {
                medical = MedicalRows(dossier, tree);
            }

            marriage = MarriageRows(dossier);
        }

        List<(string Root, IReadOnlyList<(string Item, bool On)> Items)> household =
        [
            .. HouseholdRoots
                .Select(name => tree.All.FirstOrDefault(c => c.Level == 1 && c.NameAr == name))
                .Where(root => root is not null && root.IsActive)
                .Select(root => (root!.NameAr, (IReadOnlyList<(string, bool)>)[.. tree.All.Where(c => c.ParentId == root.Id && c.IsActive).OrderBy(c => c.SortOrder)
                    .Select(c => (c.NameAr, openCategories.Contains(c.Id)))])),
        ];

        decimal Sum(IEnumerable<MoneyLineDto> lines, Guid type) => FamilyMoneyReader.Total(lines.Where(l => l.TypeId == type)); // D28
        return new CaseStudyFormData(
            dossier,
            [.. incomeTypes.Select(t => (t.NameAr, dossier is null ? (decimal?)null : Sum(dossier.Incomes.Lines, t.Id)))],
            [.. expenseTypes.Select(t => (t.NameAr, dossier is null ? (decimal?)null : Sum(dossier.Expenses.Lines, t.Id)))],
            household, [.. caseTypes.Select(c => (c.NameAr, familyCaseTypes.Contains(c.Id)))], medical, marriage, health);
    }

    private static List<IReadOnlyList<string>> MedicalRows(FamilyDossier dossier, NeedTreeIndex tree)
    {
        int m = 0;
        List<IReadOnlyList<string>> rows = [];
        foreach (NeedDetailDto detail in dossier.Needs.Where(n => n.Need.RootId == MedicalRoot && n.Need.Status != CancelledStatus))
        {
            NeedDto need = detail.Need;
            string specialty = tree.ById.TryGetValue(need.CategoryId, out NeedCategory? c) && c.ParentId is Guid p ? tree.Name(p) : Dash;
            bool report = detail.Documents.Any(d => d.DocumentTypeAr == "تقرير طبي");
            var since = DateOnly.FromDateTime(need.CreatedAtUtc);
            rows.Add([(++m).ToString(CultureInfo.InvariantCulture), Text(need.BeneficiaryNameAr), Text(need.Description ?? need.CategoryAr), Date(since), specialty, report ? "نعم" : "لا"]);
        }

        return rows;
    }

    /// <summary>One row per person (the paper form's shape): the latest needed-by date and the person's marriage aids.</summary>
    private static List<IReadOnlyList<string>> MarriageRows(FamilyDossier dossier)
    {
        int k = 0;
        List<IReadOnlyList<string>> rows = [];
        foreach (IGrouping<Guid?, NeedDto> group in dossier.Needs.Select(n => n.Need)
            .Where(n => n.RootId == MarriageRoot && n.Status != CancelledStatus).GroupBy(n => n.BeneficiaryId))
        {
            NeedDto first = group.First();
            BeneficiaryDto? person = dossier.People.FirstOrDefault(p => p.Id == group.Key);
            DateOnly? date = group.Select(n => n.NeededBy).Where(x => x is not null).Max();
            string aids = string.Join("، ", group.Select(n => n.Description ?? n.CategoryAr));
            rows.Add([(++k).ToString(CultureInfo.InvariantCulture), Text(first.BeneficiaryNameAr), Age(person?.AgeYears), Text(person?.SocialStatus?.NameAr), Date(date), Text(aids)]);
        }

        return rows;
    }
}

/// <summary>FC A5 (plan §6, D-2): the paper case-study form - its 7 sections in the paper order and wording (the layout
/// reference is the prototype's «طباعة الاستمارة» tab, since the original docx was not provided), with the logo header.
/// Filled from the family, or blank (no family: empty rows and dotted lines). The medical table only with Health.</summary>
internal static class CaseStudyFormModel
{
    public const string Title = "استمارة بحث حالة";
    private const string Dots = "....................";

    public static DocumentModel Build(CaseStudyFormData data, ExportStamp stamp)
    {
        FamilyDossier? d = data.Dossier;
        bool blank = d is null;
        FamilySummary? f = d?.Family;
        BeneficiaryDto? head = d?.People.FirstOrDefault(p => p.IsHead && p.Status == "Active");
        string V(string? value) => blank ? "" : Text(value);
        var blocks = new List<DocBlock>
        {
            new DocText(blank ? "رقم المستفيد: ............" : $"رقم المستفيد: {f!.FamilyNumber} · رقم الإصدار: {stamp.ExportNumber}", DocTextStyle.Center),
            new DocSection(null, "البيانات الأولية للحالة والمستفيد"),
            new DocKeyValues(
            [
                ("اسم الحالة", V(head?.FullNameAr)), ("اسم الشهرة", V(head?.Nickname)), ("رقم الهاتف", V(f?.Phone)),
                ("المحافظة", V(f?.StandardAddress.GovernorateAr)), ("المركز", V(f?.StandardAddress.CenterAr)),
                ("القرية / العنوان", blank ? "" : FamilyDossierModel.Join(" — ", f!.StandardAddress.VillageAr, f.StandardAddress.Detail)),
            ], Columns: 3),
            new DocSection(null, "بيانات أفراد الأسرة"),
            new DocTable(
                [new("م", 0.4f), new("الاسم", 2.2f), new("الصلة", 0.9f), new("الحالة الاجتماعية", 1.1f), new("التعليم", 1), new("المهنة", 1.1f), new("الرقم القومي", 1.5f)],
                blank
                    ? [.. Enumerable.Range(1, 6).Select(i => (IReadOnlyList<string>)[i.ToString(CultureInfo.InvariantCulture), " ", " ", " ", " ", " ", " "])]
                    : [.. d!.People.Where(p => p.Status == "Active").Select((p, i) => (IReadOnlyList<string>)
                        [(i + 1).ToString(CultureInfo.InvariantCulture), p.FullNameAr, FamilyDossierModel.Relation(p), Text(p.SocialStatus?.NameAr),
                         Text(p.EducationStatus?.NameAr), FamilyDossierModel.Join(" / ", p.Occupation, p.WorkStatus?.NameAr), Text(p.NationalId)])]),
            new DocSection(null, "بيانات الدخل والمصروفات الشهرية"),
        };

        int rows = Math.Max(data.Incomes.Count, data.Expenses.Count);
        blocks.Add(new DocTable(
            [new("بيان الدخل", 2), new("القيمة (جنيه)", 1), new("بيان المصروفات", 2), new("القيمة (جنيه)", 1)],
            [.. Enumerable.Range(0, rows).Select(i => (IReadOnlyList<string>)
            [
                i < data.Incomes.Count ? data.Incomes[i].Name : " ", i < data.Incomes.Count && !blank ? Money(data.Incomes[i].Amount) : " ",
                i < data.Expenses.Count ? data.Expenses[i].Name : " ", i < data.Expenses.Count && !blank ? Money(data.Expenses[i].Amount) : " ",
            ])],
            ["إجمالي دخل الأسرة", blank ? "" : Money(f!.Totals.TotalIncome), "إجمالي مصروفات الأسرة", blank ? "" : Money(f!.Totals.TotalExpenses)]));
        blocks.Add(new DocText(
            $"• تستفيد من بنك الطعام: {DocMarks.Choices([("نعم", !blank && f!.BenefitsFromFoodBank == true), ("لا", !blank && f!.BenefitsFromFoodBank == false)])}"
            + $"  |  • تستفيد من التموين الوزاري: {DocMarks.Choices([("نعم", !blank && f!.HasRationCard == true), ("لا", !blank && f!.HasRationCard == false)])}"
            + $"  |  • عدد الأفراد: {(blank ? "......." : f!.Totals.MembersCount.ToString(CultureInfo.InvariantCulture))}"
            + $"  |  • صافي الدخل: {(blank ? "........." : Money(f!.Totals.NetIncome))}"));

        blocks.Add(new DocSection(null, "الاحتياج الطبي وحالات الزواج بالأسرة"));
        if (data.IncludeHealth)
        {
            blocks.Add(new DocTable(
                [new("م", 0.4f), new("الاسم", 2), new("نوع المرض", 2), new("تاريخ المرض", 1), new("التخصص", 1.2f), new("تقرير طبي؟", 0.9f)],
                blank ? [["1", " ", " ", " ", " ", " "], ["2", " ", " ", " ", " ", " "]] : data.Medical));
        }
        else
        {
            blocks.Add(new DocText("(الجدول الطبي يتطلب صلاحية البيانات الصحية)", DocTextStyle.Note));
        }

        blocks.Add(new DocTable(
            [new("م", 0.4f), new("الاسم", 2), new("السن", 0.7f), new("الحالة الاجتماعية", 1.1f), new("ميعاد الزواج", 1), new("المساعدات المطلوبة", 2.2f)],
            blank ? [["1", " ", " ", " ", " ", " "]] : data.Marriage));

        HousingDto? h = d?.Housing;
        string Pick<TEnum>(string? chosen)
            where TEnum : struct, Enum =>
            DocMarks.Choices(Enum.GetValues<TEnum>().Select(v => (CaseDataLabels.Ar(v), !blank && chosen == v.ToString())));
        blocks.Add(new DocSection(null, "وصف السكن والبيئة المحيطة"));
        blocks.Add(new DocKeyValues(
        [
            ("نوع المسكن والإقامة", $"{Pick<DwellingType>(h?.DwellingType)}  |  {Pick<HousingTenure>(h?.Tenure)}"),
            ("المرافق والطوابق", $"عدد الطوابق: {(blank ? "....." : Text(h!.FloorsCount?.ToString(CultureInfo.InvariantCulture)))}  |  عدد الحجرات: {(blank ? "....." : Text(h!.RoomsCount?.ToString(CultureInfo.InvariantCulture)))}  |  دورة المياه: {Pick<BathroomKind>(h?.Bathroom)}"),
            ("السقف والحوائط", $"السقف: {Pick<RoofKind>(h?.Roof)}  |  الحوائط: {Pick<WallsKind>(h?.Walls)}"),
            ("الأرضية والدهان", $"الأرضية: {Pick<FlooringKind>(h?.Flooring)}  |  الدهان: {Pick<PaintKind>(h?.Paint)}"),
            ("الوصف العام للمسكن", Pick<HousingCondition>(h?.OverallCondition)),
        ], Columns: 1));

        blocks.Add(new DocSection(null, "احتياجات الحالة والتصنيف الموصى به"));
        List<(string Key, string Value)> needRows = [.. data.Household.Select(g => (g.Root, DocMarks.Choices(g.Items.Select(i => (i.Item, !blank && i.On)))))];
        needRows.Add(("تصنيف الخدمة", DocMarks.Choices(data.CaseTypes.Select(c => (c.Name, !blank && c.On)))));
        blocks.Add(new DocKeyValues(needRows, Columns: 1));

        ResearchDto? r = d?.Research;
        string year = OrganizationCalendar.ToLocalDate(stamp.IssuedAtUtc).Year.ToString(CultureInfo.InvariantCulture); // FC-FIX-1: the organisation's year, not UTC's
        blocks.Add(new DocSection(null, "توصية المراجع ورأي الباحث الاجتماعي"));
        blocks.Add(new DocColumns(
        [
            [
                new DocText("رأي الباحث في استحقاق الحالة:", DocTextStyle.Bold),
                new DocText(Pick<ResearcherOpinion>(r?.ResearcherOpinion)),
                new DocText("ملاحظات الباحث الاجتماعي:", DocTextStyle.Bold),
                new DocText(blank ? Dots + Dots : Text(r!.ResearcherNotes)),
                new DocText($"الباحث: {(blank || r!.ResearcherName is null ? Dots : r.ResearcherName)}"),
                new DocText($"التوقيع: {Dots}"),
                new DocText($"تحريرًا في: {(blank || r!.ResearchDate is null ? $"   /   / {year}م" : Date(r.ResearchDate))}"),
            ],
            [
                new DocText("نوع المساعدة المطلوبة:", DocTextStyle.Bold),
                new DocText(DocMarks.Choices([("مساعدة عينية", !blank && r!.AidInKind), ("قيمة مالية / نقدي", !blank && r!.AidCash)])),
                new DocText("ملاحظات المراجع / اللجنة:", DocTextStyle.Bold),
                new DocText(blank ? Dots + Dots : Text(r!.ReviewerNotes)),
                new DocText($"المراجع / رئيس اللجنة: {(blank || r!.ReviewerName is null ? Dots : r.ReviewerName)}"),
                new DocText($"التوقيع: {Dots}"),
                new DocText($"تحريرًا في: {(blank || r!.ReviewDate is null ? $"   /   / {year}م" : Date(r.ReviewDate))}"),
            ],
        ]));

        string reference = blank ? "استمارة فارغة" : $"رقم المستفيد {f!.FamilyNumber}";
        string codes = blank ? stamp.ExportNumber : $"{f!.FamilyNumber} · {stamp.ExportNumber}";
        return new DocumentModel(new PdfPageInfo(Title, reference, stamp.ExportNumber, codes, FamilyDossierModel.Confidential,
            stamp.IssuedByAr, stamp.IssuedAtUtc), blocks);
    }
}
