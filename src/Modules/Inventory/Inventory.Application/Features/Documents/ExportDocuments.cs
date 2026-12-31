using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Contracts.Exports;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Discovery;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Documents;

internal sealed class ExportDocumentsValidator : AbstractValidator<ExportDocumentsQuery>
{
    public ExportDocumentsValidator() => SelectedExportRules.Apply(this);
}

/// <summary>EXP-C: stock documents on paper and in a sheet. The paper is the web's printed document (association_docs#240): the two
/// sides, the items and who signs. It leaves the office, so only a receipt has prices, and only for who may see them; the needs behind
/// a document are never on it.</summary>
internal sealed class ExportDocumentsHandler(
    InventoryDbContext db, IQueryHandler<GetDocumentQuery, DocumentDetail> one, ISupplierDirectory suppliers, IFamilyDirectory families,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportDocumentsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "مستندات المخزون", "مستند مخزون", ["الرقم", "النوع", "الحالة", "التاريخ", "من", "إلى", "عدد الأصناف", "القيمة", "الرقم المرجعي", "ملاحظات"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportDocumentsQuery query, CancellationToken ct = default)
    {
        var export = new SelectedExport(branding, time, user, InventoryPermissions.Reports.Export, ReportErrors.ExportNotPermitted);
        Result<IReadOnlyList<DocumentDetail>> read = await export.ReadAsync(query, one, id => new GetDocumentQuery(null, id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        Names names = await NamesAsync(read.Value!, ct);
        return Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(d => Paper(d, names))], ct));
    }

    private static ExportDocument Paper(DocumentDetail d, Names names)
    {
        DocumentSummary h = d.Header;
        DocType type = Enum.Parse<DocType>(h.DocType);
        string title = InventoryDocumentText.TypeAr(type, h.IsReturn, h.ReceiptKind is { } k ? Enum.Parse<ReceiptKind>(k) : null);
        (string from, string to) = Sides(d, type, names);
        string status = StatusAr(h.Status);
        bool count = type == DocType.StockAdjustment;
        return new ExportDocument(title, h.Number, SelectedExport.Stamp(h.Status),
            [
                SelectedExport.Facts(
                    ("من", from), ("إلى", to), ("التاريخ", ArabicFormat.Date(h.PostingDate)), ("الحالة", status),
                    ("رقم مرجعي", d.ReferenceNumber), ("السبب", count ? d.Reason : null), ("سبب العجز", d.ShortfallReason), ("سبب الإلغاء", d.CancelReason)),
                new DocSection(1, "الأصناف"),
                count ? CountTable(d, names) : ItemsTable(d, type, names),
                .. d.Notes is { Length: > 0 } notes ? [new DocSection(2, "ملاحظات"), new DocText(notes)] : Array.Empty<DocBlock>(),
                SelectedExport.Signatures("سلَّم", "استلم"),
            ],
            [
                h.Number, title, status, SelectedExport.Cell(h.PostingDate), from, to, SelectedExport.Cell(h.LineCount), SelectedExport.Cell(h.TotalValue),
                d.ReferenceNumber ?? "", d.Notes ?? "",
            ]);
    }

    private static DocTable CountTable(DocumentDetail d, Names names) => new(
        [new PdfColumn("م", 0.6f), new PdfColumn("الصنف", 4), new PdfColumn("الرصيد", 1.5f), new PdfColumn("المعدود", 1.5f), new PdfColumn("الفرق", 1.5f)],
        [.. d.Lines.Select((l, i) => (IReadOnlyList<string>)
            [
                ArabicFormat.Number(i + 1), Item(l), SelectedExport.Qty(l.SystemQty, names.Unit(l.StockUomId)),
                l.CountedQty is null ? "لم يُعدّ" : SelectedExport.Qty(l.CountedQty, names.Unit(l.StockUomId)), SelectedExport.Qty(l.Difference, names.Unit(l.StockUomId)),
            ])]);

    private static DocTable ItemsTable(DocumentDetail d, DocType type, Names names)
    {
        bool received = d.Lines.Any(l => l.ReceivedQty is not null);
        bool prices = type == DocType.PurchaseReceipt && !d.Header.IsReturn && d.Lines.Any(l => l.Rate is not null);
        List<PdfColumn> columns = [new("م", 0.6f), new("الصنف", 4), new(received ? "أُرسل" : "الكمية", 1.6f)];
        if (received)
        {
            columns.Add(new("استُلم", 1.6f));
        }

        if (prices)
        {
            columns.AddRange([new("سعر الوحدة", 1.6f), new("القيمة", 1.8f)]);
        }

        var rows = new List<IReadOnlyList<string>>();
        foreach (DocumentLine l in d.Lines)
        {
            string qty = SelectedExport.Qty(l.Qty, names.Unit(l.UomId));
            List<string> row = [ArabicFormat.Number(rows.Count + 1), Item(l), l.UomId == l.StockUomId ? qty : $"{qty}\n{SelectedExport.Qty(l.StockQty, names.Unit(l.StockUomId))}"];
            if (received)
            {
                row.Add(SelectedExport.Qty(l.ReceivedQty, names.Unit(l.UomId)));
            }

            if (prices)
            {
                row.AddRange([ArabicFormat.Money(l.Rate), ArabicFormat.Money(Amount(l))]);
            }

            rows.Add(row);
        }

        // Known only when every price is: a price that is missing makes no total.
        decimal? total = d.Lines.All(l => l.Rate is not null) ? d.Lines.Sum(Amount) : null;
        return new DocTable(columns, rows, prices ? ["", "الإجمالي", .. Enumerable.Repeat("", columns.Count - 3), ArabicFormat.Money(total)] : null);
    }

    private static decimal? Amount(DocumentLine l) => l.Rate is { } rate ? Math.Round(l.Qty * rate, 2, MidpointRounding.AwayFromZero) : null;

    private static string Item(DocumentLine l)
    {
        IReadOnlyList<string>? serials = l.IsLendable ? l.SerialNumbers ?? l.UnitSerials : null;
        string name = $"{l.ItemNameAr}\n{ArabicFormat.Ltr(l.ItemCode)}";
        return serials is { Count: > 0 } ? $"{name}\nالأرقام التسلسلية: {string.Join("، ", serials.Select(ArabicFormat.Ltr))}" : name;
    }

    /// <summary>Who hands over and who receives, as on the web's paper: the warehouse on one side, whoever it deals with on the other. A
    /// return goes the other way.</summary>
    private static (string From, string To) Sides(DocumentDetail d, DocType type, Names names)
    {
        DocumentSummary h = d.Header;
        if (type == DocType.StockTransfer)
        {
            return (names.Warehouse(h.SourceWarehouseId), names.Warehouse(h.TargetWarehouseId));
        }

        string store = names.Warehouse(h.SourceWarehouseId ?? h.TargetWarehouseId);
        string other = (type, h) switch
        {
            (DocType.StockAdjustment, _) => "العدّ الفعلي",
            (DocType.OpeningBalance, _) => "الأرصدة القائمة",
            (_, { SupplierId: { } supplier }) => names.Suppliers.GetValueOrDefault(supplier, ArabicFormat.Dash),
            (_, { FamilyId: { } family }) => names.Families.GetValueOrDefault(family, ArabicFormat.Dash),
            (_, { IssueTo: "Kitchen" }) => "المطبخ",
            _ => !h.IsReturn && d.Reason is { Length: > 0 } reason ? reason : "استخدام داخلي",
        };
        return type == DocType.StockIssue != h.IsReturn ? (store, other) : (other, store);
    }

    /// <summary>Twin of the web's <c>stockDocStatus</c>.</summary>
    private static string StatusAr(string status) => Enum.Parse<DocStatus>(status) switch
    {
        DocStatus.Draft => "مسودة",
        DocStatus.InTransit => "في الطريق",
        DocStatus.Submitted => "منفَّذ",
        _ => "ملغى",
    };

    private sealed record Names(
        Dictionary<Guid, string> Warehouses, Dictionary<Guid, string> Units, Dictionary<Guid, string> Suppliers, Dictionary<Guid, string> Families)
    {
        public string Warehouse(Guid? id) => id is { } w ? Warehouses.GetValueOrDefault(w, ArabicFormat.Dash) : ArabicFormat.Dash;

        public string? Unit(Guid id) => Units.GetValueOrDefault(id);
    }

    /// <summary>The names the documents point at. A family's is another module's: only for who may read it there (as #243).</summary>
    private async Task<Names> NamesAsync(IReadOnlyList<DocumentDetail> details, CancellationToken ct)
    {
        Guid[] warehouseIds = Ids(details.SelectMany(d => new[] { d.Header.SourceWarehouseId, d.Header.TargetWarehouseId }));
        Guid[] unitIds = Ids(details.SelectMany(d => d.Lines).SelectMany(l => new Guid?[] { l.UomId, l.StockUomId }));
        Guid[] supplierIds = Ids(details.Select(d => d.Header.SupplierId));
        Guid[] familyIds = user.HasPermission(BeneficiariesPermissions.Beneficiaries.View) ? Ids(details.Select(d => d.Header.FamilyId)) : [];
        return new Names(
            await db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.NameAr, ct),
            await db.UnitsOfMeasure.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NameAr, ct),
            supplierIds.Length == 0 ? [] : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr),
            familyIds.Length == 0 ? [] : (await families.GetAsync(familyIds, ct)).ToDictionary(f => f.Id, f => f.FullNameAr));

        static Guid[] Ids(IEnumerable<Guid?> ids) => [.. ids.OfType<Guid>().Distinct()];
    }
}
