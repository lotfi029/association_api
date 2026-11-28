using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Reports;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetSponsorLetterValidator : AbstractValidator<GetSponsorLetterQuery>
{
    public GetSponsorLetterValidator() =>
        RuleFor(q => q.Format).Must(f => f is null || f.Equals("pdf", StringComparison.OrdinalIgnoreCase) || f.Equals("docx", StringComparison.OrdinalIgnoreCase))
            .WithMessage("صيغة الخطاب بي دي إف أو وورد.");
}

/// <summary>
/// FIX-K1 «خطاب الكافل» - Kitchen.Reports.View. One letter per season sponsor, built ONLY from the season report the season
/// report route answers (<see cref="GetSeasonReportHandler"/>: the frozen snapshot after close, live before; kitchen scope 404;
/// money redacted on read) - so the letter can never show a figure the report does not. Money (the pledge, the season cost and
/// the cost per serving) follows <c>CostVisibility</c>: without Kitchen.Costing.View those lines are left out, never printed as
/// 0. PDF and Word through <c>BuildingBlocks.Documents</c> with the official letterhead (<see cref="IOrganizationBrandingSource"/>,
/// read per request). A sponsor that is not on the season is 404 <c>Season.SponsorNotFound</c>.
/// </summary>
internal sealed class GetSponsorLetterHandler(
    IQueryHandler<GetSeasonReportQuery, SeasonReport> seasonReport, IOrganizationBrandingSource brandingSource, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSponsorLetterQuery, SponsorLetterFile>
{
    /// <summary>Twin of web <c>util/enum-labels.ts</c> <c>seasonSponsorRole</c>.</summary>
    private static readonly Dictionary<string, string> RoleAr = new()
    {
        ["Main"] = "راعٍ رئيسي",
        ["Meals"] = "راعي وجبات",
        ["InKind"] = "دعم عيني",
        ["Cash"] = "دعم نقدي",
        ["Other"] = "أخرى",
    };

    public async Task<Result<SponsorLetterFile>> HandleAsync(GetSponsorLetterQuery query, CancellationToken ct = default)
    {
        Result<SeasonReport> report = await seasonReport.HandleAsync(new GetSeasonReportQuery(query.SeasonId), ct);
        if (report.IsFailure)
        {
            return report.Error;
        }

        SeasonReport r = report.Value!;
        List<SeasonSponsorItem> mine = [.. r.Sponsors.Where(s => s.SupplierId == query.SupplierId)];
        if (mine.Count == 0)
        {
            return SeasonErrors.SponsorNotFound;
        }

        string sponsorName = mine[0].SupplierNameAr ?? "—";
        string today = ArabicFormat.Date(OrganizationCalendar.Today(timeProvider));
        decimal? pledged = mine.Any(s => s.PledgedAmount is not null) ? mine.Sum(s => s.PledgedAmount ?? 0m) : null;
        string roles = string.Join("، ", mine.Select(s => RoleAr.GetValueOrDefault(s.Role, s.Role)).Distinct());
        string contributions = string.Join("، ", mine.Select(s => s.ContributionAr).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct());

        List<(string, string)> about =
        [
            ("الكافل", sponsorName), ("الموسم", $"{r.SeasonNameAr} ({ArabicFormat.Ltr(r.SeasonCode)})"), ("المطبخ", ArabicFormat.Text(r.KitchenNameAr)),
            ("فترة الموسم", $"{ArabicFormat.Date(r.StartDate)} - {ArabicFormat.Date(r.EndDate)}"), ("صفة المشاركة", roles),
        ];
        if (contributions.Length > 0)
        {
            about.Add(("المساهمة", contributions));
        }

        if (pledged is decimal p)
        {
            about.Add(("المبلغ المتعهد به", ArabicFormat.Money(p)));
        }

        List<IReadOnlyList<string>> figures =
        [
            ["الحصص المخططة", ArabicFormat.Number(r.Planning.PlannedTotal)],
            ["الحصص المنتجة", ArabicFormat.Number(r.Production.Produced)],
            ["الحصص المصروفة للمستفيدين", ArabicFormat.Number(r.Meals.Distributed)],
            ["بنود الإنتاج", ArabicFormat.Number(r.Production.Lines)],
        ];
        if (r.Production.Cost is decimal cost)
        {
            figures.Add(["تكلفة الإنتاج", ArabicFormat.Money(cost)]);
        }

        if (r.Production.CostPerServing is decimal perServing)
        {
            figures.Add(["تكلفة الحصة", ArabicFormat.Money(perServing)]);
        }

        string basis = r.Frozen && !r.Stale
            ? $"الأرقام من تقرير الموسم المعتمد عند إغلاقه في {ArabicFormat.Instant(r.FrozenAtUtc ?? r.ClosedAtUtc)}."
            : $"الأرقام حتى {today}، والموسم لم يُغلق بعد.";
        var model = new DocumentModel(
            new PdfPageInfo("خطاب الكافل", r.SeasonCode, r.SeasonCode, $"{r.SeasonCode} · {today}", "خطاب رسمي من الجمعية",
                currentUser.DisplayName, timeProvider.GetUtcNow().UtcDateTime),
            [
                new DocTitle($"خطاب شكر وتقدير إلى {sponsorName}", []),
                new DocKeyValues(about),
                new DocText($"السادة / {sponsorName} المحترمين،"),
                new DocText(
                    $"تحية طيبة وبعد، تتقدم الجمعية بخالص الشكر والتقدير على مشاركتكم في موسم «{r.SeasonNameAr}» بمطبخ «{ArabicFormat.Text(r.KitchenNameAr)}»، " +
                    "ويسرّنا أن نطلعكم على ما تحقق خلال الموسم:"),
                new DocSection(1, "ما تحقق في الموسم"),
                new DocTable([new PdfColumn("البيان", 3), new PdfColumn("القيمة", 2)], figures),
                new DocText(basis, DocTextStyle.Bold),
                new DocText("وتفضلوا بقبول فائق الاحترام والتقدير،"),
                new DocColumns([
                    [new DocText("رئيس مجلس الإدارة: ........................")],
                    [new DocText($"التاريخ: {today}")],
                ]),
            ]);

        OrganizationBranding branding = await brandingSource.GetAsync(ct);
        bool word = string.Equals(query.Format, "docx", StringComparison.OrdinalIgnoreCase);
        string name = $"خطاب-الكافل-{r.SeasonCode}";
        return word
            ? new SponsorLetterFile(DocxDocumentRenderer.Render(model, branding), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", $"{name}.docx")
            : new SponsorLetterFile(PdfDocumentRenderer.Render(model, branding), "application/pdf", $"{name}.pdf");
    }
}
