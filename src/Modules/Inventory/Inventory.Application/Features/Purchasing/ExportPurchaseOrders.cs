using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Exports;
using Inventory.Contracts.Purchasing;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Purchasing;

internal sealed class ExportPurchaseOrdersValidator : AbstractValidator<ExportPurchaseOrdersQuery>
{
    public ExportPurchaseOrdersValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-C: purchase orders on paper and in a sheet, as their window shows them. The needs behind an order are never on it.</summary>
internal sealed class ExportPurchaseOrdersHandler(
    InventoryDbContext db, IQueryHandler<GetPurchaseOrderQuery, PurchaseOrderDetail> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportPurchaseOrdersQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "أوامر الشراء", "أمر شراء", ["الرقم", "المورد", "يُستلم في", "الحالة", "كُتب في", "مطلوب قبل", "عدد الأصناف", "ملاحظات"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportPurchaseOrdersQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, InventoryPermissions.Reports.Export, ReportErrors.ExportNotPermitted);
        Result<IReadOnlyList<PurchaseOrderDetail>> read = await export.ReadAsync(query, one, id => new GetPurchaseOrderQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Guid[] unitIds = [.. read.Value!.SelectMany(o => o.Lines).Select(l => l.UomId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> units = await db.UnitsOfMeasure.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NameAr, ct);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(o => Paper(o, units))], ct));
    }

    private static ExportDocument Paper(PurchaseOrderDetail o, Dictionary<Guid, string> units)
    {
        string status = StatusAr(o.Status);
        DateOnly written = OrganizationCalendar.ToLocalDate(o.CreatedAtUtc);
        bool received = o.Lines.Any(l => l.ReceivedQuantity > 0);
        bool prices = o.Lines.Any(l => l.EstimatedUnitCost is not null);
        List<PdfColumn> columns = [new("م", 0.6f), new("الصنف", 4), new("الكمية", 1.6f)];
        if (received)
        {
            columns.Add(new("استُلم", 1.6f));
        }

        if (prices)
        {
            columns.Add(new("تكلفة تقديرية للوحدة", 2));
        }

        columns.Add(new("ملاحظات", 2));
        var rows = new List<IReadOnlyList<string>>();
        foreach (PurchaseOrderLineDetail l in o.Lines)
        {
            string? unit = l.UomId is { } u ? units.GetValueOrDefault(u) : null;
            List<string> row = [ArabicFormat.Number(rows.Count + 1), ArabicFormat.Text(l.ProductNameAr), SelectedExport.Qty(l.Quantity, unit)];
            if (received)
            {
                row.Add(SelectedExport.Qty(l.ReceivedQuantity, unit));
            }

            if (prices)
            {
                row.Add(ArabicFormat.Money(l.EstimatedUnitCost));
            }

            row.Add(ArabicFormat.Text(l.Notes));
            rows.Add(row);
        }

        return new ExportDocument("أمر شراء", o.Number, SelectedExport.Stamp(o.Status),
            [
                SelectedExport.Facts(
                    ("المورد", o.SupplierNameAr ?? "لم يُحدد"), ("يُستلم في", o.WarehouseNameAr), ("كُتب في", ArabicFormat.Date(written)),
                    ("مطلوب قبل", ArabicFormat.Date(o.RequestedDeliveryDate)), ("الحالة", status), ("بند الإنتاج", o.KitchenLineNumber),
                    (o.Status == nameof(PurchaseOrderStatus.Cancelled) ? "سبب الإلغاء" : "سبب الإغلاق", o.CancelReason)),
                new DocSection(1, "الأصناف"),
                new DocTable(columns, rows),
                .. o.Notes is { Length: > 0 } notes ? [new DocSection(2, "ملاحظات"), new DocText(notes)] : Array.Empty<DocBlock>(),
                SelectedExport.Signatures("المسؤول", "المورد"),
            ],
            [
                o.Number, o.SupplierNameAr ?? "", o.WarehouseNameAr ?? "", status, SelectedExport.Cell(written), SelectedExport.Cell(o.RequestedDeliveryDate),
                SelectedExport.Cell(o.Lines.Count), o.Notes ?? "",
            ]);
    }

    /// <summary>Twin of the web's <c>STATUS_MAP</c> for an order.</summary>
    private static string StatusAr(string status) => Enum.Parse<PurchaseOrderStatus>(status) switch
    {
        PurchaseOrderStatus.Draft => "مسودة",
        PurchaseOrderStatus.InProgress => "قيد التنفيذ",
        PurchaseOrderStatus.PartiallyReceived => "استُلم جزئيًا",
        PurchaseOrderStatus.Received => "مستلم",
        PurchaseOrderStatus.ClosedShort => "أُغلق بالمستلم",
        _ => "ملغي",
    };
}
