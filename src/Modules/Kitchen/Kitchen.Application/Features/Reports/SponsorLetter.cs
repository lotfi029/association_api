using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetSponsorLetterValidator : AbstractValidator<GetSponsorLetterQuery>
{
    public GetSponsorLetterValidator()
    {
        this.ApplyDateRangeRules(q => (DateOnly?)q.From, q => (DateOnly?)q.To);
        RuleFor(q => q.Format).Must(f => f is null || f.Equals("pdf", StringComparison.OrdinalIgnoreCase) || f.Equals("docx", StringComparison.OrdinalIgnoreCase))
            .WithMessage("صيغة الخطاب بي دي إف أو وورد.");
    }
}

/// <summary>
/// FIX-K1 «خطاب الكافل», production without kitchens (D15): one letter to a line sponsor for a date range, built from the lines he
/// sponsored whose planned date falls in it (read through <c>ApplyKitchenScope</c>). Money (the cost and the cost per serving) only
/// with <c>Kitchen.Costing.View</c>, never printed as 0. PDF and Word with the official letterhead, read per request. An unknown
/// supplier is 404 <c>Supplier.NotFound</c>.
/// </summary>
internal sealed class GetSponsorLetterHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, IOrganizationBrandingSource brandingSource,
    ICurrentUser currentUser, TimeProvider timeProvider) : IQueryHandler<GetSponsorLetterQuery, SponsorLetterFile>
{
    public async Task<Result<SponsorLetterFile>> HandleAsync(GetSponsorLetterQuery query, CancellationToken ct = default)
    {
        SupplierRef? sponsor = (await suppliers.GetAsync([query.SupplierId], ct)).FirstOrDefault();
        if (sponsor is null)
        {
            return ReportErrors.SupplierNotFound;
        }

        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => l.SponsorSupplierId == query.SupplierId && l.PlannedDate >= query.From && l.PlannedDate <= query.To)
            .Select(l => new { l.Id, l.PlannedServings, l.ProducedServings })
            .ToListAsync(ct);
        List<Guid> ids = [.. lines.Select(l => l.Id)];
        int distributed = ids.Count == 0 ? 0 : await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => ids.Contains(b.ProductionLineId))
            .SumAsync(b => (int?)(b.ProducedQty - b.RemainingQty - b.InWarehouseQty - (db.MealWaste.Where(w => w.MealBatchId == b.Id).Sum(w => (int?)w.Quantity) ?? 0)), ct) ?? 0;

        int planned = lines.Sum(l => l.PlannedServings);
        int produced = lines.Sum(l => l.ProducedServings);
        bool money = CostVisibility.Visible(currentUser);
        decimal? cost = null;
        if (money && ids.Count > 0)
        {
            cost = (await LineMoneyReader.ReadAsync(db, ids, ct)).Values.Sum(m => m.Actual);
        }

        string today = ArabicFormat.Date(OrganizationCalendar.Today(timeProvider));
        string period = $"{ArabicFormat.Date(query.From)} - {ArabicFormat.Date(query.To)}";
        List<IReadOnlyList<string>> figures =
        [
            ["بنود الإنتاج", ArabicFormat.Number(lines.Count)],
            ["الحصص المخططة", ArabicFormat.Number(planned)],
            ["الحصص المنتجة", ArabicFormat.Number(produced)],
            ["الحصص المصروفة للمستفيدين", ArabicFormat.Number(distributed)],
        ];
        if (cost is decimal c)
        {
            figures.Add(["تكلفة الإنتاج", ArabicFormat.Money(c)]);
            if (produced > 0)
            {
                figures.Add(["تكلفة الحصة", ArabicFormat.Money(Math.Round(c / produced, 2))]);
            }
        }

        string reference = $"{query.From:yyyyMMdd}-{query.To:yyyyMMdd}";
        var model = new DocumentModel(
            new PdfPageInfo("خطاب الكافل", reference, reference, $"{reference} · {today}", "خطاب رسمي من الجمعية",
                currentUser.DisplayName, timeProvider.GetUtcNow().UtcDateTime),
            [
                new DocTitle($"خطاب شكر وتقدير إلى {sponsor.NameAr}", []),
                new DocKeyValues([("الكافل", sponsor.NameAr), ("الفترة", period)]),
                new DocText($"السادة / {sponsor.NameAr} المحترمين،"),
                new DocText($"تحية طيبة وبعد، تتقدم الجمعية بخالص الشكر والتقدير على كفالتكم بنود إنتاج الوجبات في الفترة من {period}، ويسرّنا أن نطلعكم على ما تحقق:"),
                new DocSection(1, "ما تحقق في الفترة"),
                new DocTable([new PdfColumn("البيان", 3), new PdfColumn("القيمة", 2)], figures),
                new DocText($"الأرقام حتى {today}.", DocTextStyle.Bold),
                new DocText("وتفضلوا بقبول فائق الاحترام والتقدير،"),
                new DocColumns([
                    [new DocText("رئيس مجلس الإدارة: ........................")],
                    [new DocText($"التاريخ: {today}")],
                ]),
            ]);

        OrganizationBranding branding = await brandingSource.GetAsync(ct);
        bool word = string.Equals(query.Format, "docx", StringComparison.OrdinalIgnoreCase);
        string name = $"خطاب-الكافل-{reference}";
        return word
            ? new SponsorLetterFile(DocxDocumentRenderer.Render(model, branding), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", $"{name}.docx")
            : new SponsorLetterFile(PdfDocumentRenderer.Render(model, branding), "application/pdf", $"{name}.pdf");
    }
}
