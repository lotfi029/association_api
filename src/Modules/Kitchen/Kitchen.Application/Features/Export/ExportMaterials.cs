using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Exports;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Endpoints;
using SharedKernel;

namespace Kitchen.Application.Features.Export;

// EXP-K: the papers of the kitchen's materials: asked for, sent from the store, and gone out of it (returned or written off).

internal sealed class ExportMaterialRequestsValidator : AbstractValidator<ExportMaterialRequestsQuery>
{
    public ExportMaterialRequestsValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportKitchenTransfersValidator : AbstractValidator<ExportKitchenTransfersQuery>
{
    public ExportKitchenTransfersValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportMaterialOutValidator : AbstractValidator<ExportMaterialOutQuery>
{
    public ExportMaterialOutValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportMaterialRequestsHandler(
    IQueryHandler<GetMaterialRequestQuery, MaterialRequestSummary> one, IWarehouseDirectory warehouses,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportMaterialRequestsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "طلبات المواد", KitchenPaper.Footer,
        ["الرقم", "الحالة", "البند", "من المخزن", "مطلوب بحلول", "التحويل", "أمر الشراء", "تاريخ التوريد المطلوب", "عدد الأصناف", "سبب الرفض"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportMaterialRequestsQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        Result<IReadOnlyList<MaterialRequestSummary>> read = await export.ReadAsync(query, one, id => new GetMaterialRequestQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Dictionary<Guid, string> stores = await KitchenPaper.WarehousesAsync(warehouses, user, ct);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(r => Paper(r, stores))], ct));
    }

    private static ExportDocument Paper(MaterialRequestSummary r, Dictionary<Guid, string> stores)
    {
        string? store = KitchenPaper.Name(stores, r.SourceWarehouseId);
        return new ExportDocument("طلب مواد", r.Number, SelectedExport.Stamp(r.Status),
            [
                SelectedExport.Facts(
                    ("الحالة", KitchenWords.Request(r.Status)), ("البند", r.LineNumber), ("من المخزن", store), ("مطلوب بحلول", ArabicFormat.Date(r.NeededBy)),
                    ("التحويل", r.TransferDocumentNumber is null ? null : $"{r.TransferDocumentNumber} - {KitchenWords.Transfer(r.TransferStatus)}"),
                    ("أمر الشراء", r.PurchaseOrderNumber is null ? null : $"{r.PurchaseOrderNumber} - {KitchenWords.Order(r.PurchaseOrderStatus)}"),
                    ("تاريخ التوريد المطلوب", r.RequestedDeliveryDate is null ? null : ArabicFormat.Date(r.RequestedDeliveryDate)), ("سبب الرفض", r.RejectReason)),
                .. KitchenPaper.Section(1, "المواد", "لا مواد في هذا الطلب.",
                    [
                        new PdfColumn("م", 0.6f), new PdfColumn("الصنف", 4), new PdfColumn("بالتحويل", 1.4f), new PdfColumn("استُلم", 1.4f), new PdfColumn("بالشراء", 1.4f),
                        new PdfColumn("استُلم من الشراء", 1.6f),
                    ],
                    r.Lines.Select((l, i) => (IReadOnlyList<string>)
                    [
                        ArabicFormat.Number(i + 1), ArabicFormat.Text(l.ItemNameAr) + NotOrdered(l), ArabicFormat.Number(l.TransferQty), ArabicFormat.Number(l.ReceivedQty),
                        ArabicFormat.Number(l.PurchaseQty), ArabicFormat.Number(l.PurchaseReceivedQty),
                    ])),
                SelectedExport.Signatures("مدير المطبخ", "أمين المخزن"),
            ],
            [
                r.Number, KitchenWords.Request(r.Status), r.LineNumber ?? "", store ?? "", SelectedExport.Cell(r.NeededBy), r.TransferDocumentNumber ?? "",
                r.PurchaseOrderNumber ?? "", SelectedExport.Cell(r.RequestedDeliveryDate), SelectedExport.Cell(r.Lines.Count), r.RejectReason ?? "",
            ]);
    }

    private static string NotOrdered(MaterialRequestLineItem l) => l.PurchaseNotOrderedQty > 0
        ? $"\n{KitchenLabels.NotOrdered(l.PurchaseNotOrderedReason)} - {ArabicFormat.Number(l.PurchaseNotOrderedQty)} لم تُضف لأمر الشراء"
        : "";
}

internal sealed class ExportKitchenTransfersHandler(
    IQueryHandler<GetKitchenTransfersQuery, IReadOnlyList<KitchenTransferItem>> list, IKitchenStockPosting stock, IWarehouseDirectory warehouses,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportKitchenTransfersQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الاستلام من المخزن", KitchenPaper.Footer,
        ["الرقم", "الحالة", "طلب المواد", "البند", "من المخزن", "أُرسل في", "استُلم في", "عدد الأصناف", "قيمة الفاقد", "سبب النقص"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportKitchenTransfersQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        Result<IReadOnlyList<IReadOnlyList<KitchenTransferItem>>> read = await export.ReadAsync(query, id => ReadAsync(id, ct));
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Dictionary<Guid, string> stores = await KitchenPaper.WarehousesAsync(warehouses, user, ct);
        Guid[] itemIds = [.. read.Value!.SelectMany(t => t).SelectMany(t => t.Lines).Select(l => l.ItemId).Distinct()];
        var items = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId);
        bool money = CostVisibility.Visible(user);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(t => Paper(t, stores, items, money))], ct));
    }

    /// <summary>One transfer of the store: a row for each material request it serves (KD-2).</summary>
    private async Task<Result<IReadOnlyList<KitchenTransferItem>>> ReadAsync(Guid documentId, CancellationToken ct)
    {
        Result<IReadOnlyList<KitchenTransferItem>> rows = await list.HandleAsync(new GetKitchenTransfersQuery(null, documentId), ct);
        return rows.IsSuccess && rows.Value!.Count == 0 ? Result.Failure<IReadOnlyList<KitchenTransferItem>>(SupplyErrors.TransferNotFound) : rows;
    }

    private static ExportDocument Paper(
        IReadOnlyList<KitchenTransferItem> served, Dictionary<Guid, string> stores, Dictionary<Guid, KitchenItemRef> items, bool money)
    {
        KitchenTransferItem t = served[0];
        List<ReceivedTransferItem> lines = [.. served.SelectMany(x => x.Lines).DistinctBy(l => l.DocumentLineId)];
        string requests = string.Join("، ", served.Select(x => x.MaterialRequestNumber).Distinct().Order(StringComparer.Ordinal));
        string forLines = string.Join("، ", served.Select(x => x.LineNumber).OfType<string>().Distinct().Order(StringComparer.Ordinal));
        string? store = KitchenPaper.Name(stores, t.SourceWarehouseId);
        bool received = t.ReceivedAtUtc is not null;
        return new ExportDocument("تحويل إلى المطبخ", t.Number, SelectedExport.Stamp(t.Status),
            [
                SelectedExport.Facts(
                    ("الحالة", KitchenWords.Transfer(t.Status)), ("من المخزن", store), ("طلب المواد", requests), ("البند", forLines),
                    ("أُرسل في", t.DispatchedAtUtc is null ? null : ArabicFormat.Instant(t.DispatchedAtUtc)),
                    ("استُلم في", received ? ArabicFormat.Instant(t.ReceivedAtUtc) : null), ("سبب النقص", t.ShortfallReason)),
                .. KitchenPaper.Section(1, "الأصناف", "لا أصناف في هذا التحويل.",
                    [
                        new PdfColumn("م", 0.6f), new PdfColumn("الصنف", 3.4f), new PdfColumn("المرسَل", 1.5f), new PdfColumn("المستلَم", 1.5f), new PdfColumn("فاقد الطريق", 1.3f),
                        .. money ? [new PdfColumn("السعر", 1.4f), new PdfColumn("قيمة الفاقد", 1.4f)] : Array.Empty<PdfColumn>(),
                    ],
                    lines.Select((l, i) =>
                    {
                        KitchenItemRef? item = items.GetValueOrDefault(l.ItemId);
                        return (IReadOnlyList<string>)
                        [
                            ArabicFormat.Number(i + 1), ArabicFormat.Text(item?.NameAr), SelectedExport.Qty(l.SentQty, item?.StockUomNameAr),
                            received ? SelectedExport.Qty(l.ReceivedQty, item?.StockUomNameAr) : ArabicFormat.Dash, ArabicFormat.Number(l.TransitLossQty),
                            .. money ? [ArabicFormat.Money(l.Rate), ArabicFormat.Money(l.TransitLossValue)] : Array.Empty<string>(),
                        ];
                    })),
                SelectedExport.Signatures("أمين المخزن", "المستلم في المطبخ"),
            ],
            [
                t.Number, KitchenWords.Transfer(t.Status), requests, forLines, store ?? "", When(t.DispatchedAtUtc), When(t.ReceivedAtUtc),
                SelectedExport.Cell(lines.Count), money ? SelectedExport.Cell(lines.Sum(l => l.TransitLossValue ?? 0)) : "", t.ShortfallReason ?? "",
            ]);
    }

    private static string When(DateTime? utc) => utc is null ? "" : ArabicFormat.Instant(utc);
}

internal sealed class ExportMaterialOutHandler(
    KitchenDbContext db, IQueryHandler<GetKitchenReturnsQuery, IReadOnlyList<KitchenReturnSummary>> returns,
    IQueryHandler<GetMaterialWriteOffQuery, MaterialWriteOffSummary> writeOff, IKitchenStockPosting stock, IWarehouseDirectory warehouses,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportMaterialOutQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الصادر", KitchenPaper.Footer,
        ["الرقم", "النوع", "الحالة", "إلى المخزن", "السبب", "البند", "مستند المخزن", "أُكّد في", "عدد الأصناف", "القيمة", "ملاحظات"]);

    /// <summary>A return and a write-off, as «الصادر» shows both.</summary>
    private sealed record Out(
        bool IsReturn, string Number, string Status, string? Reason, string? Notes, Guid? LineId, string? LineNumber, Guid? ToWarehouseId, string? DocumentNumber,
        DateTime? ConfirmedAtUtc, IReadOnlyList<MaterialQtyValue> Lines);

    public async Task<Result<ExportFile>> HandleAsync(ExportMaterialOutQuery query, CancellationToken ct = default)
    {
        SelectedExport export = KitchenPaper.File(branding, time, user);
        Result<IReadOnlyList<Out>> read = await export.ReadAsync(query, id => ReadAsync(id, ct));
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Dictionary<Guid, string> stores = await KitchenPaper.WarehousesAsync(warehouses, user, ct);
        Dictionary<Guid, string> lines = await KitchenPaper.LinesAsync(db, user, read.Value!.Select(o => o.LineId), ct);
        Guid[] itemIds = [.. read.Value!.SelectMany(o => o.Lines).Select(l => l.ItemId).Distinct()];
        var units = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.StockUomNameAr);
        bool money = CostVisibility.Visible(user);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(o => Paper(o, stores, lines, units, money))], ct));
    }

    /// <summary>Only the kinds the caller may open are looked in, so one of the other kind answers as if it were not there.</summary>
    private async Task<Result<Out>> ReadAsync(Guid id, CancellationToken ct)
    {
        if (user.HasPermission(KitchenPermissions.MaterialReturns.View))
        {
            Result<IReadOnlyList<KitchenReturnSummary>> rows = await returns.HandleAsync(new GetKitchenReturnsQuery(null, id), ct);
            if (rows.IsSuccess && rows.Value is [var r])
            {
                return Result.Success(new Out(
                    true, r.Number, r.Status, r.Reason, null, r.LineId, r.LineNumber, r.TargetWarehouseId, r.TransferDocumentNumber, r.ConfirmedAtUtc, r.Lines));
            }
        }

        if (user.HasPermission(KitchenPermissions.MaterialWriteOffs.View))
        {
            Result<MaterialWriteOffSummary> row = await writeOff.HandleAsync(new GetMaterialWriteOffQuery(id), ct);
            if (row.IsSuccess)
            {
                MaterialWriteOffSummary w = row.Value!;
                return Result.Success(new Out(
                    false, w.Number, w.Status, KitchenWords.WriteOff(w.Reason), w.Notes, w.LineId, w.LineNumber, null, w.SaDocumentNumber, w.ConfirmedAtUtc, w.Lines));
            }
        }

        return Result.Failure<Out>(MaterialWriteOffErrors.OutNotFound);
    }

    private static ExportDocument Paper(
        Out o, Dictionary<Guid, string> stores, Dictionary<Guid, string> lineNames, Dictionary<Guid, string?> units, bool money)
    {
        string kind = o.IsReturn ? "مرتجع" : "إتلاف";
        string? store = KitchenPaper.Name(stores, o.ToWarehouseId);
        string? line = KitchenPaper.Name(lineNames, o.LineId) ?? o.LineNumber;
        // A draft write-off has no value yet, and a caller without the costs never sees one: the column is left out, not shown empty.
        bool values = money && o.Lines.Any(l => l.Value is not null);
        decimal? total = values ? o.Lines.Sum(l => l.Value ?? 0) : null;
        return new ExportDocument(o.IsReturn ? "مرتجع إلى المخزن" : "إذن إتلاف مواد", o.Number, SelectedExport.Stamp(o.Status),
            [
                SelectedExport.Facts(
                    ("النوع", kind), ("الحالة", KitchenWords.Document(o.Status)), ("إلى المخزن", store), ("السبب", o.Reason),
                    ("البند", line ?? (o.LineId is null ? (o.IsReturn ? "مرتجع عام" : "لا يخص بندًا") : null)),
                    (o.IsReturn ? "التحويل" : "مستند التسوية", o.DocumentNumber),
                    ("أُكّد في", o.ConfirmedAtUtc is null ? null : ArabicFormat.Instant(o.ConfirmedAtUtc)), ("ملاحظات", o.Notes)),
                new DocSection(1, "الأصناف"),
                new DocTable(
                    [new PdfColumn("م", 0.6f), new PdfColumn("الصنف", 4), new PdfColumn("الكمية", 1.8f), .. values ? [new PdfColumn("القيمة", 1.8f)] : Array.Empty<PdfColumn>()],
                    [
                        .. o.Lines.Select((l, i) => (IReadOnlyList<string>)
                        [
                            ArabicFormat.Number(i + 1), ArabicFormat.Text(l.ItemNameAr), SelectedExport.Qty(l.Qty, units.GetValueOrDefault(l.ItemId)),
                            .. values ? [ArabicFormat.Money(l.Value)] : Array.Empty<string>(),
                        ]),
                    ],
                    values ? ["", "الإجمالي", "", ArabicFormat.Money(total)] : null),
                SelectedExport.Signatures("مدير المطبخ", "أمين المخزن"),
            ],
            [
                o.Number, kind, KitchenWords.Document(o.Status), store ?? "", o.Reason ?? "", line ?? "", o.DocumentNumber ?? "",
                o.ConfirmedAtUtc is null ? "" : ArabicFormat.Instant(o.ConfirmedAtUtc), SelectedExport.Cell(o.Lines.Count), SelectedExport.Cell(total), o.Notes ?? "",
            ]);
    }
}
