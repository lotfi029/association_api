using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Exports;
using Kitchen.Contracts.MealsOut;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Export;

// EXP-K: the papers of the cooked meals: a batch, a hand-out and waste.

internal sealed class ExportMealBatchesValidator : AbstractValidator<ExportMealBatchesQuery>
{
    public ExportMealBatchesValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportMealDistributionsValidator : AbstractValidator<ExportMealDistributionsQuery>
{
    public ExportMealDistributionsValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportMealWasteValidator : AbstractValidator<ExportMealWasteQuery>
{
    public ExportMealWasteValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportMealBatchesHandler(
    IQueryHandler<GetMealBatchQuery, MealBatchSummary> one, ISupplierDirectory suppliers, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportMealBatchesQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الوجبات الجاهزة", KitchenPaper.Footer,
        [
            "الرقم", "الوجبة", "الحالة", "من بند", "وقت الإنتاج", "الصلاحية", "أُنتج", "صُرف", "هُدر", "في المخازن", "بقي", "الكفيل", "تكلفة الحصة",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportMealBatchesQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        Result<IReadOnlyList<MealBatchSummary>> read = await export.ReadAsync(query, one, id => new GetMealBatchQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Dictionary<Guid, string> sponsors = await KitchenPaper.SponsorsAsync(suppliers, user, read.Value!.Select(b => b.SponsorSupplierId), ct);
        bool money = CostVisibility.Visible(user);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(b => Paper(b, sponsors, money))], ct));
    }

    private static ExportDocument Paper(MealBatchSummary b, Dictionary<Guid, string> sponsors, bool money)
    {
        string? sponsor = KitchenPaper.Name(sponsors, b.SponsorSupplierId);
        string? Cost(decimal? value) => money && value is not null ? ArabicFormat.Money(value) : null;
        return new ExportDocument("دفعة وجبات", b.Number, null,
            [
                SelectedExport.Facts(
                    ("الوجبة", b.MealNameAr), ("الحالة", KitchenWords.Batch(b.Status)), ("وقت الإنتاج", ArabicFormat.Instant(b.ProducedAtUtc)),
                    ("الصلاحية", ArabicFormat.Instant(b.UseByUtc)), ("من بند", b.LineNameAr ?? b.LineNumber), ("الكفيل", sponsor),
                    ("تكلفة الحصة", Cost(b.UnitCost)), ("منها مواد", Cost(b.MaterialsUnitCost)), ("منها تكاليف أخرى", Cost(b.OtherUnitCost))),
                new DocCards(
                [
                    ("أُنتج", ArabicFormat.Number(b.Produced), false), ("صُرف", ArabicFormat.Number(b.Distributed), false), ("هُدر", ArabicFormat.Number(b.Wasted), false),
                    .. b.InWarehouse > 0 ? [("في المخازن", ArabicFormat.Number(b.InWarehouse), false)] : Array.Empty<(string, string, bool)>(),
                    ("بقي", ArabicFormat.Number(b.Remaining), false),
                ]),
                SelectedExport.Signatures("مدير المطبخ"),
            ],
            [
                b.Number, ArabicFormat.Text(b.MealNameAr), KitchenWords.Batch(b.Status), b.LineNameAr ?? b.LineNumber ?? "", ArabicFormat.Instant(b.ProducedAtUtc),
                ArabicFormat.Instant(b.UseByUtc), SelectedExport.Cell(b.Produced), SelectedExport.Cell(b.Distributed), SelectedExport.Cell(b.Wasted),
                SelectedExport.Cell(b.InWarehouse), SelectedExport.Cell(b.Remaining), sponsor ?? "", SelectedExport.Cell(money ? b.UnitCost : null),
            ]);
    }
}

internal sealed class ExportMealDistributionsHandler(
    IQueryHandler<GetMealDistributionQuery, MealDistributionSummary> one, IFamilyDirectory families, IOrganizationBrandingSource branding, TimeProvider time,
    ICurrentUser user)
    : IQueryHandler<ExportMealDistributionsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الصرف", KitchenPaper.Footer,
        [
            "الرقم", "النوع", "الحالة", "لمن", "الوجبات", "التاريخ المخطط", "صُرف في", "سُلِّم في", "المستلم", "المطلوب", "المصروف", "المسلَّم", "سبب النقص", "سبب الإلغاء",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportMealDistributionsQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        Result<IReadOnlyList<MealDistributionSummary>> read = await export.ReadAsync(query, one, id => new GetMealDistributionQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        // Kitchen.MealDistributions.View, which the route asks for, is also what names the families (GET /api/kitchen/lookups/beneficiaries).
        Guid[] ids = [.. read.Value!.SelectMany(d => d.Lines).Select(l => l.FamilyId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = ids.Length == 0 ? [] : (await families.GetAsync(ids, ct)).ToDictionary(x => x.Id, x => x.FullNameAr);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(d => Paper(d, names))], ct));
    }

    private static ExportDocument Paper(MealDistributionSummary d, Dictionary<Guid, string> families)
    {
        bool everyone = d.Mode == "Bulk";
        string Who(MealDistributionLineItem l) =>
            ArabicFormat.Text(d.Mode == "Beneficiaries" ? KitchenPaper.Name(families, l.FamilyId) : l.SupplierNameAr);
        // Nothing was handed out yet: a dash, not 0.
        string HandedOut(int servings) => d.DispatchedAtUtc is not null || servings > 0 ? ArabicFormat.Number(servings) : ArabicFormat.Dash;
        string whom = everyone ? ArabicFormat.Text(d.RecipientNote) : string.Join("، ", d.Lines.Select(Who).Distinct());
        string meals = string.Join("، ", d.Lines.Select(l => ArabicFormat.Text(l.MealNameAr)).Distinct());
        return new ExportDocument("صرف وجبات", d.Number, SelectedExport.Stamp(d.Status),
            [
                SelectedExport.Facts(
                    ("النوع", KitchenWords.Mode(d.Mode)), ("الحالة", KitchenWords.HandOut(d.Status)), ("التاريخ المخطط", ArabicFormat.Date(d.PlannedDate)),
                    (everyone ? "لمن" : "ملاحظة", d.RecipientNote), ("صُرف في", d.DispatchedAtUtc is null ? null : ArabicFormat.Instant(d.DispatchedAtUtc)),
                    ("سُلِّم في", d.ActualDate is null ? null : ArabicFormat.Date(d.ActualDate)), ("المستلم", d.ReceiverName), ("سبب النقص", d.ShortfallReason),
                    ("سبب الإلغاء", d.CancelReason)),
                new DocSection(1, "الوجبات"),
                new DocTable(
                    [
                        new PdfColumn("م", 0.6f), .. everyone ? Array.Empty<PdfColumn>() : [new PdfColumn(d.Mode == "Sponsor" ? "الكفيل" : "الأسرة", 3)],
                        new PdfColumn("الوجبة", 2.4f), new PdfColumn("الدفعة", 2.2f), new PdfColumn("المطلوب", 1.2f), new PdfColumn("المصروف", 1.2f), new PdfColumn("المسلَّم", 1.2f),
                    ],
                    [
                        .. d.Lines.Select((l, i) => (IReadOnlyList<string>)
                        [
                            ArabicFormat.Number(i + 1), .. everyone ? Array.Empty<string>() : [Who(l)], ArabicFormat.Text(l.MealNameAr), Batches(l),
                            ArabicFormat.Number(l.Requested), HandedOut(l.Dispatched), ArabicFormat.Number(l.Delivered),
                        ]),
                    ],
                    [
                        "", .. everyone ? Array.Empty<string>() : [""], "الإجمالي", "", ArabicFormat.Number(d.Requested), HandedOut(d.Dispatched),
                        ArabicFormat.Number(d.Delivered),
                    ]),
                SelectedExport.Signatures("مدير المطبخ", "المستلم"),
            ],
            [
                d.Number, KitchenWords.Mode(d.Mode), KitchenWords.HandOut(d.Status), whom, meals, SelectedExport.Cell(d.PlannedDate),
                d.DispatchedAtUtc is null ? "" : ArabicFormat.Instant(d.DispatchedAtUtc), SelectedExport.Cell(d.ActualDate), d.ReceiverName ?? "",
                SelectedExport.Cell(d.Requested), SelectedExport.Cell(d.Dispatched), SelectedExport.Cell(d.Delivered), d.ShortfallReason ?? "", d.CancelReason ?? "",
            ]);
    }

    /// <summary>The batches a row was drawn from, each with its servings where there are several.</summary>
    private static string Batches(MealDistributionLineItem l) => l.Allocations.Count == 0
        ? ArabicFormat.Dash
        : string.Join("\n", l.Allocations.Select(a => ArabicFormat.Text(a.BatchNumber) + (l.Allocations.Count > 1 ? $" ({ArabicFormat.Number(a.Qty)})" : "")));
}

internal sealed class ExportMealWasteHandler(
    KitchenDbContext db, IQueryHandler<GetMealWasteQuery, IReadOnlyList<MealWasteSummary>> list, IEmployeeDirectory employees,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportMealWasteQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الهدر", KitchenPaper.Footer, ["الرقم", "التاريخ", "الوجبة", "الحصص", "السبب", "المصدر", "الدفعة", "من بند", "سجّله", "ملاحظات"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportMealWasteQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        Result<IReadOnlyList<MealWasteSummary>> read = await export.ReadAsync(query, id => ReadAsync(id, ct));
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        IReadOnlyList<MealWasteSummary> rows = read.Value!;
        Dictionary<Guid, string> people = await KitchenPaper.EmployeesAsync(employees, user, rows.Select(w => w.EmployeeId), ct);
        Dictionary<Guid, string> lines = await KitchenPaper.LinesAsync(db, user, rows.Select(w => w.LineId), ct);
        Dictionary<Guid, string> meals = await MealsAsync([.. rows.Select(w => w.MealBatchId).Distinct()], ct);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. rows.Select(w => Paper(w, people, lines, meals))], ct));
    }

    private async Task<Result<MealWasteSummary>> ReadAsync(Guid id, CancellationToken ct)
    {
        Result<IReadOnlyList<MealWasteSummary>> rows = await list.HandleAsync(new GetMealWasteQuery(null, null, id), ct);
        return rows.IsFailure ? Result.Failure<MealWasteSummary>(rows.Error)
            : rows.Value is [var waste] ? Result.Success(waste) : Result.Failure<MealWasteSummary>(MealWasteErrors.NotFound);
    }

    /// <summary>The meal is its batch's: for who may read the batches, as in the list.</summary>
    private async Task<Dictionary<Guid, string>> MealsAsync(Guid[] batchIds, CancellationToken ct) =>
        !user.HasPermission(KitchenPermissions.Stock.View) ? [] : await db.MealBatches.AsNoTracking().Where(b => batchIds.Contains(b.Id))
            .Join(db.Meals, b => b.MealId, m => m.Id, (b, m) => new { b.Id, m.NameAr }).ToDictionaryAsync(x => x.Id, x => x.NameAr, ct);

    private static ExportDocument Paper(MealWasteSummary w, Dictionary<Guid, string> people, Dictionary<Guid, string> lines, Dictionary<Guid, string> meals)
    {
        string? meal = KitchenPaper.Name(meals, w.MealBatchId);
        string? line = KitchenPaper.Name(lines, w.LineId);
        string by = w.EmployeeId is null ? "النظام" : ArabicFormat.Text(KitchenPaper.Name(people, w.EmployeeId));
        string source = KitchenWords.WasteSource(w.Reason, w.SourceDistributionId, w.EmployeeId);
        return new ExportDocument("هدر وجبات", w.Number, null,
            [
                SelectedExport.Facts(
                    ("الوجبة", meal), ("الحصص", ArabicFormat.Number(w.Quantity)), ("السبب", KitchenWords.Waste(w.Reason)), ("المصدر", source), ("الدفعة", w.BatchNumber),
                    ("من بند", line), ("سجّله", by), ("التاريخ", ArabicFormat.Instant(w.CreatedAtUtc)), ("ملاحظات", w.Notes)),
                SelectedExport.Signatures("مدير المطبخ"),
            ],
            [
                w.Number, ArabicFormat.Instant(w.CreatedAtUtc), meal ?? "", SelectedExport.Cell(w.Quantity), KitchenWords.Waste(w.Reason), source, w.BatchNumber ?? "",
                line ?? "", by, w.Notes ?? "",
            ]);
    }
}
