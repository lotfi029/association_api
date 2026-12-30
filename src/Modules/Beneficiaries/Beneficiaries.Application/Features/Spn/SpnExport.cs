using System.Globalization;
using System.Text;
using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Csv;
using Hr.Contracts;
using SharedKernel;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>The Arabic words the sponsorship exports print for the engine's enum names (twin of the web's spn labels).</summary>
internal static class SpnLabels
{
    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["Direct"] = "مباشرة",
        ["Batch"] = "دفعة",
        ["Draft"] = "مسودة",
        ["Active"] = "نشطة",
        ["Suspended"] = "موقوفة",
        ["Closed"] = "مغلقة",
        ["Full"] = "كامل",
        ["Fixed"] = "مبلغ ثابت",
        ["Responsible"] = "مسؤول",
        ["Ended"] = "منتهية",
        ["Cash"] = "نقدي",
        ["Goods"] = "عيني",
        ["PendingApproval"] = "بانتظار الاعتماد",
        ["Approved"] = "معتمد",
        ["Sponsored"] = "مكفول",
        ["Cancelled"] = "ملغى",
        ["Pending"] = "معلق",
        ["Rejected"] = "مرفوض",
        ["Added"] = "إضافة",
        ["CostChanged"] = "تغيّر التكلفة",
        ["AmountChanged"] = "تغيّر المبلغ",
    };

    public static string Of(string? name) => name is null ? ArabicFormat.Dash : Words.GetValueOrDefault(name, name);
}

internal enum SpnCell
{
    Text,
    Money,
    Number,
    Date,
}

internal sealed record SpnDocColumn(string Header, float Width, SpnCell Kind = SpnCell.Text);

internal sealed record SpnDocTable(string Title, IReadOnlyList<SpnDocColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Footer = null);

/// <summary>One report, format-neutral: CSV gets the raw values (dates and numbers through <see cref="CsvFormat"/>), PDF and
/// Word get them through <see cref="ArabicFormat"/>.</summary>
internal sealed record SpnDoc(
    string Title, string Stem, string? Reference, IReadOnlyList<(string Key, object? Value)> Meta,
    IReadOnlyList<(string Label, decimal Value, bool Negative)> Cards, IReadOnlyList<SpnDocTable> Tables);

internal sealed class ExportSpnReportHandler(
    IQueryHandler<GetSpnDashboardQuery, SpnDashboard> dashboard,
    IQueryHandler<GetSpnSponsorshipReportQuery, SpnSponsorshipReport> sponsorship,
    IQueryHandler<GetSpnSponsorReportQuery, SpnSponsorReport> sponsor,
    IQueryHandler<GetSpnFamilyReportQuery, SpnFamilyReport> family,
    IQueryHandler<GetSpnOverallReportQuery, SpnOverallReport> overall,
    IQueryHandler<GetSpnSponsorStatementQuery, SpnSponsorStatement> statement,
    IOrganizationBrandingSource brandingSource, IEmployeeDirectory employees, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<ExportSpnReportQuery, SpnExportFile>
{
    public async Task<Result<SpnExportFile>> HandleAsync(ExportSpnReportQuery query, CancellationToken ct = default)
    {
        string format = (query.Format ?? "").Trim().ToLowerInvariant();
        if (format is not ("csv" or "pdf" or "docx"))
        {
            return Result.Failure<SpnExportFile>(SponsorErrors.FormatInvalid);
        }

        if (!currentUser.HasPermission(BeneficiariesPermissions.Sponsorships.Export))
        {
            return Result.Failure<SpnExportFile>(SponsorErrors.ExportNotPermitted);
        }

        Result<SpnDoc> doc = query.Report switch
        {
            GetSpnDashboardQuery q => Map(await dashboard.HandleAsync(q, ct), SpnDocs.Dashboard),
            GetSpnSponsorshipReportQuery q => Map(await sponsorship.HandleAsync(q, ct), SpnDocs.Sponsorship),
            GetSpnSponsorReportQuery q => Map(await sponsor.HandleAsync(q, ct), SpnDocs.Sponsor),
            GetSpnFamilyReportQuery q => Map(await family.HandleAsync(q, ct), SpnDocs.Family),
            GetSpnOverallReportQuery q => Map(await overall.HandleAsync(q, ct), SpnDocs.Overall),
            GetSpnSponsorStatementQuery q => Map(await statement.HandleAsync(q, ct), SpnDocs.Statement),
            _ => Result.Failure<SpnDoc>(SponsorErrors.FormatInvalid),
        };
        if (doc.IsFailure)
        {
            return Result.Failure<SpnExportFile>(doc.Error);
        }

        SpnDoc d = doc.Value!;
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        string stamp = OrganizationCalendar.ToLocalTime(now).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string fileName = $"{d.Stem}-{stamp}.{format}";
        if (format == "csv")
        {
            byte[] csv = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(SpnDocs.Csv(d))];
            return new SpnExportFile(csv, "text/csv; charset=utf-8", fileName);
        }

        string? exportedBy = Guid.TryParse(currentUser.UserId, out Guid me)
            ? (await employees.GetAsync([me], ct)).FirstOrDefault()?.FullNameAr
            : null;
        string number = "SPN-RPT-" + OrganizationCalendar.ToLocalTime(now).ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        DocumentModel model = SpnDocs.Model(d, number, exportedBy, now);
        OrganizationBranding branding = await brandingSource.GetAsync(ct);
        return format == "pdf"
            ? new SpnExportFile(PdfDocumentRenderer.Render(model, branding), "application/pdf", fileName)
            : new SpnExportFile(
                DocxDocumentRenderer.Render(model, branding),
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document", fileName);
    }

    private static Result<SpnDoc> Map<T>(Result<T> result, Func<T, SpnDoc> build) =>
        result.IsFailure ? Result.Failure<SpnDoc>(result.Error) : build(result.Value!);
}

internal static class SpnDocs
{
    private static readonly SpnDocColumn[] DueColumns =
    [
        new("التاريخ", 1.2f, SpnCell.Date), new("الاحتياج", 1.2f), new("البيان", 2.4f), new("المبلغ", 1.2f, SpnCell.Money),
        new("المغطى", 1.2f, SpnCell.Money), new("متأخر", 0.8f),
    ];

    private static readonly SpnDocColumn[] PaymentColumns =
    [
        new("الرقم", 1.2f), new("التاريخ", 1.2f, SpnCell.Date), new("المبلغ", 1.2f, SpnCell.Money), new("الحالة", 1.2f),
        new("المرجع", 1.6f),
    ];

    public static SpnDoc Dashboard(SpnDashboard r) => new(
        "لوحة الكفالات", "لوحة-الكفالات", null,
        [("تاريخ اليوم", r.Today), ("العرض", r.Filter switch { "late" => "المتأخرة", "upcoming" => "القادمة", _ => "الحالية" }),
         ("أيام القادم", r.Days), ("عدد الكفالات", r.Sponsorships)],
        [("المطلوب", r.Required, false), ("المحصّل", r.Collected, false), ("المتأخر", r.Late, r.Late > 0), ("القادم", r.Upcoming, false)],
        [new("الكفالات",
            [new("الرقم", 1.1f), new("الكفالة", 2.2f), new("النوع", 0.9f), new("الحالة", 0.9f), new("الصندوق", 1.4f),
             new("الأسر", 0.7f, SpnCell.Number), new("المطلوب", 1.1f, SpnCell.Money), new("المحصّل", 1.1f, SpnCell.Money),
             new("المتأخر", 1.1f, SpnCell.Money), new("الاستحقاق التالي", 1.1f, SpnCell.Date)],
            [.. r.Rows.Select(x => new object?[]
            {
                x.Number, x.NameAr, SpnLabels.Of(x.Type), SpnLabels.Of(x.Status), x.FundNameAr, x.Families, x.Required, x.Collected,
                x.Late, x.NextDueOn,
            })],
            [null, "الإجمالي", null, null, null, null, r.Rows.Sum(x => x.Required), r.Rows.Sum(x => x.Collected), r.Rows.Sum(x => x.Late), null])]);

    public static SpnDoc Sponsorship(SpnSponsorshipReport r) => new(
        $"تقرير كفالة {r.NameAr}", $"تقرير-كفالة-{r.Number}", r.Number,
        [("الكفالة", $"{r.Number} — {r.NameAr}"), ("النوع", SpnLabels.Of(r.Type)), ("الحالة", SpnLabels.Of(r.Status)),
         ("الصندوق", r.FundNameAr), ("من", r.From), ("إلى", r.To)],
        [("المطلوب", r.Required, false), ("المحصّل", r.Collected, false), ("المصروف نقدًا", r.SpentCash, false),
         ("قيمة المصروف عينًا", r.SpentGoodsValue, false), ("المتبقي من المحصّل", r.FundBalance, r.FundBalance < 0),
         .. r.RealBalance is decimal real ? [("رصيد الصندوق", real, real < 0)] : Array.Empty<(string, decimal, bool)>(),
         ("العجز", r.Deficit, r.Deficit > 0)],
        [
            new("الكفلاء",
                [new("الكفيل", 2.2f), new("المساهمة", 1f), new("الحالة", 0.9f), new("المطلوب", 1.1f, SpnCell.Money),
                 new("المدفوع", 1.1f, SpnCell.Money), new("المتأخر", 1.1f, SpnCell.Money), new("مقدمًا", 1.1f, SpnCell.Money),
                 new("الرصيد", 1.1f, SpnCell.Money)],
                [.. r.Members.Select(m => new object?[]
                {
                    m.SponsorNameAr, SpnLabels.Of(m.Share), SpnLabels.Of(m.Status), m.Required, m.Paid, m.Late, m.Advance, m.Balance,
                })]),
            new("الاحتياجات",
                [new("المستفيد", 2f), new("الاحتياج", 1.1f), new("البيان", 2f), new("النوع", 0.8f), new("المستحق", 1.1f, SpnCell.Money),
                 new("المصروف نقدًا", 1.1f, SpnCell.Money), new("الكمية", 0.9f, SpnCell.Number), new("قيمة العيني", 1.1f, SpnCell.Money)],
                [.. r.Needs.Select(n => new object?[]
                {
                    SpnDocs.Who(n.Recipient), n.NeedNumber, n.TitleAr, SpnLabels.Of(n.Nature), n.Due, n.SpentCash,
                    n.GoodsQuantity, n.GoodsValue,
                })],
                [null, null, "الإجمالي", null, r.Needs.Sum(n => n.Due), r.Needs.Sum(n => n.SpentCash), null, r.Needs.Sum(n => n.GoodsValue)]),
        ]);

    /// <summary>SPN-R: who a need is for, as one cell - «BEN_… — الاسم» for a family, «كفيل: الاسم» for a sponsor.</summary>
    public static string Who(SpnRecipient r) =>
        r.Kind == "Sponsor" ? $"كفيل: {r.NameAr ?? "—"}" : $"{r.Number ?? "—"} — {r.NameAr ?? "—"}";

    public static SpnDoc Sponsor(SpnSponsorReport r) => new(
        $"تقرير الكفيل {r.SponsorNameAr}", "تقرير-كفيل", null,
        [("الكفيل", r.SponsorNameAr), ("من", r.From), ("إلى", r.To)],
        [("المطلوب", r.Required, false), ("المدفوع", r.Paid, false), ("المتأخر", r.Late, r.Late > 0), ("مقدمًا", r.Advance, false)],
        [
            new("الأشهر",
                [new("الشهر", 1.2f), new("المطلوب", 1.2f, SpnCell.Money), new("المدفوع", 1.2f, SpnCell.Money), new("المتأخر", 1.2f, SpnCell.Money)],
                [.. r.Months.Select(m => new object?[] { m.Month, m.Required, m.Paid, m.Late })]),
            new("الأسر المكفولة",
                [new("الأسرة", 2.4f), new("الكفالة", 1.2f), new("الاحتياجات", 0.9f, SpnCell.Number), new("المستحق", 1.2f, SpnCell.Money)],
                [.. r.Families.Select(f => new object?[] { f.Label, f.SponsorshipNumber, f.Needs, f.Due })]),
            new("المستحقات", DueColumns, [.. r.Dues.Select(DueRow)]),
            new("المدفوعات", PaymentColumns, [.. r.Payments.Select(PaymentRow)]),
        ]);

    public static SpnDoc Family(SpnFamilyReport r) => new(
        $"تقرير كفالات المستفيد {r.FamilyNameAr}", $"تقرير-كفالات-مستفيد-{r.FamilyNumber}", r.FamilyNumber,
        [("المستفيد", $"{r.FamilyNumber} — {r.FamilyNameAr}"), ("من", r.From), ("إلى", r.To)],
        [("المستحق", r.Due, false), ("الواصل", r.Received, false), ("غير المغطى", r.Uncovered, r.Uncovered > 0)],
        [new("الاحتياجات",
            [new("الاحتياج", 1.1f), new("البيان", 2f), new("الفرد", 1.4f), new("الحالة", 1f), new("الكفالة", 1.1f), new("الكفيل", 1.5f),
             new("المستحق", 1.1f, SpnCell.Money), new("الواصل نقدًا", 1.1f, SpnCell.Money), new("قيمة الواصل عينًا", 1.1f, SpnCell.Money),
             new("غير المغطى", 1.1f, SpnCell.Money)],
            [.. r.Needs.Select(n => new object?[]
            {
                n.NeedNumber, n.TitleAr, n.BeneficiaryNameAr, SpnLabels.Of(n.Status), n.SponsorshipNumber, n.SponsorNameAr, n.Due,
                n.ReceivedCash, n.ReceivedGoodsValue, n.Uncovered,
            })])]);

    public static SpnDoc Overall(SpnOverallReport r) => new(
        "التقرير العام للكفالات", "التقرير-العام-للكفالات", null,
        [("من", r.From), ("إلى", r.To), ("الكفالات النشطة", r.ActiveSponsorships), ("الأسر المكفولة", r.SponsoredFamilies),
         ("احتياجات بلا كفالة", r.UnsponsoredNeeds), ("نسبة التحصيل", $"{r.CollectionRate.ToString("0.#", CultureInfo.InvariantCulture)}٪")],
        [("المطلوب", r.Required, false), ("المحصّل", r.Collected, false), ("المتأخر", r.Late, r.Late > 0),
         ("المصروف نقدًا", r.SpentCash, false), ("قيمة المصروف عينًا", r.SpentGoodsValue, false)],
        [
            new("الصناديق",
                [new("الصندوق", 2f), new("الكفالات", 0.8f, SpnCell.Number), new("المطلوب", 1.1f, SpnCell.Money),
                 new("المحصّل", 1.1f, SpnCell.Money), new("المتأخر", 1.1f, SpnCell.Money), new("المصروف نقدًا", 1.1f, SpnCell.Money),
                 new("الرصيد", 1.1f, SpnCell.Money)],
                [.. r.Funds.Select(f => new object?[] { f.FundNameAr, f.Sponsorships, f.Required, f.Collected, f.Late, f.SpentCash, f.Balance })]),
            new("أعلى الكفلاء",
                [new("الكفيل", 2.4f), new("المدفوع", 1.2f, SpnCell.Money), new("المتأخر", 1.2f, SpnCell.Money)],
                [.. r.TopSponsors.Select(s => new object?[] { s.NameAr, s.Paid, s.Late })]),
            new("المتوقع في الأشهر القادمة",
                [new("الشهر", 1.2f), new("المستحق", 1.2f, SpnCell.Money)],
                [.. r.Forecast.Select(f => new object?[] { f.Month, f.Due })]),
            new("احتياجات معتمدة بلا كفالة",
                [new("الاحتياج", 1.1f), new("المستفيد", 2f), new("البيان", 2f), new("النوع", 0.8f), new("الاستحقاق", 1.1f, SpnCell.Date),
                 new("المبلغ", 1.1f, SpnCell.Money)],
                [.. r.Unsponsored.Select(n => new object?[]
                {
                    n.Number, SpnDocs.Who(n.Recipient), n.TitleAr, SpnLabels.Of(n.Nature), n.DueDate, n.CurrentAmount,
                })]),
        ]);

    public static SpnDoc Statement(SpnSponsorStatement r) => new(
        "كشف الكفيل", "كشف-كفيل", null,
        [("من", r.From), ("إلى", r.To)],
        [("الإجمالي", r.Total, false)],
        [
            .. r.Members.Select(m => new SpnDocTable(
                $"{m.SponsorNameAr ?? ArabicFormat.Dash} — {m.SponsorshipNumber} {m.SponsorshipNameAr}",
                [new("الأسرة", 1.8f), new("الاحتياج", 1.1f), new("البيان", 2f), new("الكمية", 0.8f, SpnCell.Number),
                 new("سعر الوحدة", 1f, SpnCell.Money), new("المرات", 0.7f, SpnCell.Number), new("المبلغ", 1.1f, SpnCell.Money)],
                [.. m.Lines.Select(l => new object?[] { l.FamilyLabel, l.NeedNumber, l.TitleAr, l.Quantity, l.UnitPrice, l.Occurrences, l.Amount })],
                [null, null, "الإجمالي", null, null, null, m.Total])),
            new("التغييرات منذ الكشف السابق",
                [new("التاريخ", 1.1f, SpnCell.Date), new("النوع", 1.1f), new("البيان", 3f), new("قبل", 1f, SpnCell.Money),
                 new("بعد", 1f, SpnCell.Money), new("السبب", 1.6f)],
                [.. r.Changes.Select(c => new object?[] { c.On, SpnLabels.Of(c.Kind), c.TextAr, c.Old, c.New, c.Reason })]),
        ]);

    private static object?[] DueRow(SpnStatementDue d) =>
        [d.Day, d.NeedNumber, d.TitleAr, d.Amount, d.Covered, d.IsLate ? "نعم" : "لا"];

    private static object?[] PaymentRow(SpnStatementPayment p) =>
        [p.Number, p.PaidOn, p.Amount, SpnLabels.Of(p.Status), p.Reference];

    public static string Csv(SpnDoc d)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CsvFormat.Row(d.Title));
        foreach ((string key, object? value) in d.Meta)
        {
            sb.AppendLine(CsvFormat.Row(key, value));
        }

        foreach ((string label, decimal value, _) in d.Cards)
        {
            sb.AppendLine(CsvFormat.Row(label, value));
        }

        foreach (SpnDocTable t in d.Tables)
        {
            sb.AppendLine();
            sb.AppendLine(CsvFormat.Row(t.Title));
            sb.AppendLine(CsvFormat.Row([.. t.Columns.Select(c => (object?)c.Header)]));
            foreach (object?[] row in t.Rows)
            {
                sb.AppendLine(CsvFormat.Row(row));
            }

            if (t.Footer is not null)
            {
                sb.AppendLine(CsvFormat.Row(t.Footer));
            }
        }

        return sb.ToString();
    }

    public static DocumentModel Model(SpnDoc d, string number, string? exportedBy, DateTime now)
    {
        List<DocBlock> blocks =
        [
            new DocSection(null, d.Title),
            new DocKeyValues([.. d.Meta.Select(m => (m.Key, Format(m.Value, SpnCell.Text)))], 3),
            new DocCards([.. d.Cards.Select(c => (c.Label, ArabicFormat.Money(c.Value), c.Negative))]),
        ];
        int n = 1;
        foreach (SpnDocTable t in d.Tables)
        {
            blocks.Add(new DocSection(n++, t.Title));
            blocks.Add(new DocTable(
                [.. t.Columns.Select(c => new PdfColumn(c.Header, c.Width))],
                [.. t.Rows.Select(r => (IReadOnlyList<string>)[.. r.Select((v, i) => Format(v, t.Columns[i].Kind))])],
                t.Footer is null ? null : [.. t.Footer.Select((v, i) => v is null ? "" : Format(v, t.Columns[i].Kind))]));
        }

        var page = new PdfPageInfo(d.Title, d.Reference, number, "SPN", "سري — للاستخدام الداخلي", exportedBy, now, IsReport: true);
        return new DocumentModel(page, blocks);
    }

    private static string Format(object? value, SpnCell kind) => value switch
    {
        null => ArabicFormat.Dash,
        DateOnly date => ArabicFormat.Date(date),
        decimal m when kind == SpnCell.Money => ArabicFormat.Money(m),
        decimal m => ArabicFormat.Number(m),
        int i => i.ToString(CultureInfo.InvariantCulture),
        string s => ArabicFormat.Text(s),
        _ => ArabicFormat.Text(Convert.ToString(value, CultureInfo.InvariantCulture)),
    };
}
