using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts.Exports;
using Kitchen.Contracts.Production;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Export;

internal sealed class ExportProductionLinesValidator : AbstractValidator<ExportProductionLinesQuery>
{
    public ExportProductionLinesValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-K: «بطاقة بند الإنتاج», from the reads of the line's own window: what it is, its materials, its supply, its production, and
/// what it cost for who holds <c>Kitchen.Costing.View</c>. The history of its statuses is left out.</summary>
internal sealed class ExportProductionLinesHandler(
    IQueryHandler<GetProductionLineQuery, ProductionLineDetail> one, IQueryHandler<GetProductionLineCardQuery, ProductionLineCard> cardOf,
    IQueryHandler<GetLineOtherCostsQuery, IReadOnlyList<LineOtherCost>> costsOf, IEmployeeDirectory employees, ISupplierDirectory suppliers,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportProductionLinesQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "بنود الإنتاج", KitchenPaper.Footer,
        [
            "الرقم", "البند", "الوجبة", "الحالة", "تاريخ الإنتاج", "الحصص المطلوبة", "الحصص المنتجة", "الكفيل", "مخزن المواد", "التكلفة", "تكلفة الوجبة",
            "ملاحظات",
        ]);

    private sealed record Line(ProductionLineSummary Summary, ProductionLineCard Card, IReadOnlyList<LineOtherCost> Costs);

    public async Task<Result<ExportFile>> HandleAsync(ExportProductionLinesQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        bool money = CostVisibility.Visible(user);
        Result<IReadOnlyList<Line>> read = await export.ReadAsync(query, id => ReadAsync(id, money, ct));
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        IReadOnlyList<Line> lines = read.Value!;
        Dictionary<Guid, string> sponsors = await KitchenPaper.SponsorsAsync(suppliers, user, lines.Select(l => l.Summary.SponsorSupplierId), ct);
        Dictionary<Guid, string> people = await KitchenPaper.EmployeesAsync(employees, user, lines.SelectMany(l => l.Card.Runs).Select(r => r.EmployeeId), ct);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. lines.Select(l => Paper(l, money, sponsors, people))], ct));
    }

    private async Task<Result<Line>> ReadAsync(Guid id, bool money, CancellationToken ct)
    {
        Result<ProductionLineDetail> detail = await one.HandleAsync(new GetProductionLineQuery(id), ct);
        if (detail.IsFailure)
        {
            return Result.Failure<Line>(detail.Error);
        }

        Result<ProductionLineCard> card = await cardOf.HandleAsync(new GetProductionLineCardQuery(id), ct);
        if (card.IsFailure)
        {
            return Result.Failure<Line>(card.Error);
        }

        if (!money)
        {
            return Result.Success(new Line(detail.Value!.Line, card.Value!, []));
        }

        Result<IReadOnlyList<LineOtherCost>> costs = await costsOf.HandleAsync(new GetLineOtherCostsQuery(id), ct);
        return costs.IsFailure ? Result.Failure<Line>(costs.Error) : Result.Success(new Line(detail.Value!.Line, card.Value!, costs.Value!));
    }

    private static ExportDocument Paper(Line line, bool money, Dictionary<Guid, string> sponsors, Dictionary<Guid, string> people)
    {
        (ProductionLineSummary l, ProductionLineCard c, _) = line;
        LineCardCost cost = c.Cost;
        bool made = c.ProducedServings > 0;
        decimal? total = made ? cost.TotalCost : cost.EstTotalCost;
        decimal? meal = cost.PerServingEstimated ? cost.EstTotalPerServing : cost.TotalPerServing;
        string? sponsor = KitchenPaper.Name(sponsors, l.SponsorSupplierId);
        List<DocBlock> blocks =
        [
            SelectedExport.Facts(
                ("البند", l.DisplayNameAr), ("الوجبة", l.MealNameAr), ("الوصفة", l.RecipeVersionCode), ("الحالة", KitchenWords.Line(l.Status)),
                ("تاريخ الإنتاج", ArabicFormat.Date(l.PlannedDate)), ("مخزن المواد", l.WarehouseNameAr), ("الكفيل", sponsor),
                ("بدء الإنتاج", Moment(c.FirstRunAtUtc)), ("انتهاء الإنتاج", Moment(c.LastRunAtUtc)),
                (l.Status == "Cancelled" ? "سبب الإلغاء" : "سبب الإغلاق", l.ClosedReason), ("ملاحظات", l.Notes)),
            new DocCards(
            [
                ("الحصص المطلوبة", ArabicFormat.Number(c.PlannedServings), false), ("المنتج", ArabicFormat.Number(c.ProducedServings), false),
                .. money
                    ? (IEnumerable<(string, string, bool)>)
                    [
                        (made ? "التكلفة" : "التكلفة (تقديرية)", ArabicFormat.Money(total), false),
                        (cost.PerServingEstimated ? "تكلفة الوجبة (تقديرية)" : "تكلفة الوجبة", ArabicFormat.Money(meal), false),
                    ]
                    : [],
            ]),
            .. Materials(c.Materials, money),
            .. KitchenPaper.Section(2, "التوريد", "لا توريد بعد.",
                [
                    new PdfColumn("النوع", 1.4f), new PdfColumn("الرقم", 2), new PdfColumn("الحالة", 1.6f), new PdfColumn("مرسل", 1.2f), new PdfColumn("مستلم", 1.2f),
                    new PdfColumn("فاقد النقل", 1.3f),
                ],
                c.Supply.Select(s => (IReadOnlyList<string>)
                [
                    KitchenWords.Supply(s.Kind), s.Number, KitchenWords.SupplyStatus(s.Kind, s.Status), ArabicFormat.Number(s.Sent), ArabicFormat.Number(s.Received),
                    ArabicFormat.Number(s.TransitLoss),
                ])),
            .. KitchenPaper.Section(3, "الإنتاج", "لم يُنتج شيء بعد.",
                [
                    new PdfColumn("التشغيلة", 2), new PdfColumn("البداية", 2), new PdfColumn("النهاية", 2), new PdfColumn("الحصص", 1.1f), new PdfColumn("الموظف", 2.4f),
                    .. money ? [new PdfColumn("التكلفة", 1.6f)] : Array.Empty<PdfColumn>(),
                ],
                c.Runs.Select(r => (IReadOnlyList<string>)
                [
                    r.Number, ArabicFormat.Instant(r.StartAtUtc), ArabicFormat.Instant(r.EndAtUtc), ArabicFormat.Number(r.Servings),
                    ArabicFormat.Text(KitchenPaper.Name(people, r.EmployeeId)), .. money ? [ArabicFormat.Money(r.Cost)] : Array.Empty<string>(),
                ])),
        ];
        if (money)
        {
            blocks.AddRange(Costs(line, made));
        }

        blocks.Add(SelectedExport.Signatures("مدير المطبخ", "أمين المخزن"));
        return new ExportDocument("بطاقة بند الإنتاج", l.Number, SelectedExport.Stamp(l.Status), blocks,
            [
                l.Number, ArabicFormat.Text(l.DisplayNameAr), ArabicFormat.Text(l.MealNameAr), KitchenWords.Line(l.Status), SelectedExport.Cell(l.PlannedDate),
                SelectedExport.Cell(c.PlannedServings), SelectedExport.Cell(c.ProducedServings), sponsor ?? "", l.WarehouseNameAr ?? "",
                SelectedExport.Cell(total), SelectedExport.Cell(meal), l.Notes ?? "",
            ]);
    }

    /// <summary>What was needed and what became of it. What a line rarely has (shared stock, stock let go) takes a column only where it has some.</summary>
    private static DocBlock[] Materials(IReadOnlyList<LineCardMaterial> materials, bool money)
    {
        List<(PdfColumn Column, Func<LineCardMaterial, string> Cell)> columns =
        [
            (new PdfColumn("الصنف", 3), m => ArabicFormat.Text(m.ItemNameAr) + (m.IsExtra ? " (إضافي)" : "")),
            (new PdfColumn("الوحدة", 1.1f), m => ArabicFormat.Text(m.UnitNameAr)),
            (new PdfColumn("المطلوب", 1.2f), m => ArabicFormat.Number(m.PlannedTotal)),
            (new PdfColumn("مستلم", 1.2f), m => ArabicFormat.Number(m.Received)),
        ];
        void Rare(string header, Func<LineCardMaterial, decimal> value)
        {
            if (materials.Any(m => value(m) != 0))
            {
                columns.Add((new PdfColumn(header, 1.2f), m => ArabicFormat.Number(value(m))));
            }
        }

        Rare("من المشترك", m => m.FromShared);
        Rare("مُرجَع", m => m.Returned);
        columns.Add((new PdfColumn("مستهلك", 1.2f), m => ArabicFormat.Number(m.Consumed)));
        Rare("هدر", m => m.Wasted);
        Rare("أُفرج للمشترك", m => m.Released);
        columns.Add((new PdfColumn("محتفظ به", 1.2f), m => ArabicFormat.Number(m.Retained)));
        if (money)
        {
            columns.Add((new PdfColumn("قيمة الاستهلاك", 1.6f), m => ArabicFormat.Money(m.ConsumedValue)));
        }

        return KitchenPaper.Section(1, "المواد", "لا مواد لهذا البند.", [.. columns.Select(x => x.Column)],
            materials.Select(m => (IReadOnlyList<string>)[.. columns.Select(x => x.Cell(m))]));
    }

    private static IEnumerable<DocBlock> Costs(Line line, bool made)
    {
        LineCardCost cost = line.Card.Cost;
        yield return new DocSection(4, "التكلفة");
        yield return new DocTable(
            [new PdfColumn("البيان", 2.4f), new PdfColumn("التقديرية (عند الاعتماد)", 2), new PdfColumn("الحالية (بأسعار اليوم)", 2), new PdfColumn("الفعلية", 2)],
            [
                .. (cost.Parts ?? []).Select(p => (IReadOnlyList<string>)
                [
                    KitchenWords.CostPart(p.Part), ArabicFormat.Money(p.Estimated), ArabicFormat.Money(p.Current), ArabicFormat.Money(p.Actual),
                ]),
                ["للحصة", ArabicFormat.Money(cost.EstTotalPerServing), ArabicFormat.Money(cost.CurrentPerServing), ArabicFormat.Money(cost.ActualTotalPerServing)],
            ],
            ["الإجمالي", ArabicFormat.Money(cost.EstTotalCost), ArabicFormat.Money(cost.CurrentCost), made ? ArabicFormat.Money(cost.TotalCost) : ArabicFormat.Dash]);
        if (cost.WasteCost is > 0)
        {
            yield return SelectedExport.Facts(("هدر المواد (خارج الإجمالي)", ArabicFormat.Money(cost.WasteCost)));
        }

        if (line.Costs.Count > 0)
        {
            foreach (DocBlock block in KitchenPaper.Section(5, "تكاليف أخرى", "",
                [
                    new PdfColumn("التكلفة", 2.6f), new PdfColumn("سعر الوحدة", 1.5f), new PdfColumn("العدد", 1), new PdfColumn("الإجمالي", 1.5f),
                    new PdfColumn("المصروف", 1.8f), new PdfColumn("حالة الدفع", 1.5f), new PdfColumn("ملاحظة", 2.2f),
                ],
                line.Costs.Select(o => (IReadOnlyList<string>)
                [
                    o.NameAr, ArabicFormat.Money(o.UnitAmount), ArabicFormat.Number(o.Quantity), ArabicFormat.Money(o.Total), ArabicFormat.Text(o.ExpenseNumber),
                    KitchenWords.Payment(o.PaymentStatus), ArabicFormat.Text(o.Note),
                ])))
            {
                yield return block;
            }
        }
    }

    private static string? Moment(DateTime? utc) => utc is null ? null : ArabicFormat.Instant(utc);
}
