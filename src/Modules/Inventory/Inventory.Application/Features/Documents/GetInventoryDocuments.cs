using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Receiving;
using Inventory.Domain.Returns;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using DistributionDoc = Inventory.Domain.Distribution.Distribution;

namespace Inventory.Application.Features.Documents;

internal sealed class GetInventoryDocumentsValidator : AbstractValidator<GetInventoryDocumentsQuery>
{
    public GetInventoryDocumentsValidator()
    {
        RuleFor(q => q.Type).Must(t => InventoryDocumentKinds.All.Contains(t!)).When(q => q.Type is not null)
            .WithMessage("نوع المستند غير معروف.");
        RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).When(q => q.Kind is not null)
            .WithMessage(WarehouseKinds.InvalidMessage);
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1).WithMessage("رقم الصفحة يبدأ من 1.");
        RuleFor(q => q.Size).InclusiveBetween(1, 200).WithMessage("حجم الصفحة من 1 إلى 200.");
        RuleFor(q => q.Search).MaximumLength(50).WithMessage("نص البحث طويل جدًا.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
    }
}

/// <summary>DA-1 <c>GET /api/inventory/documents</c>: receipts, distributions, transfers, adjustments, returns and kitchen
/// issues as one list, paged in SQL (one <c>UNION ALL</c> over six projections). Every kind is narrowed by the caller's
/// warehouse scope exactly as its own list is (<c>ApplyWarehouseScope</c>; a transfer when either side is kept) and by
/// the warehouse kind (<c>Main</c> by default) unless a warehouse is named; a kind the caller may not read never enters
/// the query. Names (warehouse, supplier, beneficiary, kitchen) are resolved for the page only.</summary>
internal sealed class GetInventoryDocumentsHandler(
    InventoryDbContext db,
    IWarehouseContext warehouseContext,
    ICurrentUser currentUser,
    ISupplierDirectory suppliers,
    IBeneficiaryDirectory beneficiaries,
    IKitchenDirectory kitchens)
    : IQueryHandler<GetInventoryDocumentsQuery, InventoryDocumentPage>
{
    private const byte CounterpartySupplier = 1;
    private const byte CounterpartyBeneficiary = 2;
    private const byte CounterpartyKitchen = 3;
    private const byte CounterpartyWarehouse = 4;

    public async Task<Result<InventoryDocumentPage>> HandleAsync(GetInventoryDocumentsQuery query, CancellationToken ct = default)
    {
        var readable = InventoryDocumentKinds.All.Where(k => InventoryDocumentKinds.CanRead(k, currentUser)).ToList();
        List<string> kinds = query.Type is null ? readable : readable.Where(k => k == query.Type).ToList();

        IQueryable<DocRow>? union = null;
        foreach (string kind in kinds)
        {
            IQueryable<DocRow>? part = Branch(kind, query);
            if (part is null)
            {
                continue;
            }

            union = union is null ? part : union.Concat(part);
        }

        if (union is null)
        {
            return Result.Success(new InventoryDocumentPage([], 0, query.Page, query.Size, readable));
        }

        int total = await union.CountAsync(ct);
        List<DocRow> rows = await union
            .OrderByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Number)
            .Skip((query.Page - 1) * query.Size).Take(query.Size)
            .ToListAsync(ct);

        IReadOnlyList<InventoryDocumentRow> items = await ResolveAsync(rows, ct);
        return Result.Success(new InventoryDocumentPage(items, total, query.Page, query.Size, readable));
    }

    /// <summary>One kind's projection with its scope, kind, status, date and number filters — or null when the status
    /// name is not one of that kind's (it then contributes nothing).</summary>
    private IQueryable<DocRow>? Branch(string kind, GetInventoryDocumentsQuery q)
    {
        string? pattern = string.IsNullOrWhiteSpace(q.Search) ? null : LikePattern.Contains(q.Search.Trim());
        switch (kind)
        {
            case InventoryDocumentKinds.Receipt:
                {
                    IQueryable<StockReceipt> s = db.StockReceipts.ApplyWarehouseScope(warehouseContext).ApplyWarehouseFilter(q.WarehouseId, db.Warehouses, q.Kind);
                    if (q.Status is not null)
                    {
                        if (!EnumInput.TryParseDefined(q.Status, out ReceiptStatus status))
                        {
                            return null;
                        }

                        s = s.Where(r => r.Status == status);
                    }

                    if (q.From is { } from)
                    {
                        s = s.Where(r => r.ReceiptDate >= from);
                    }

                    if (q.To is { } to)
                    {
                        s = s.Where(r => r.ReceiptDate <= to);
                    }

                    if (pattern is not null)
                    {
                        s = s.Where(r => EF.Functions.ILike(r.ReceiptNumber, pattern, LikePattern.EscapeChar));
                    }

                    return s.Select(r => new DocRow
                    {
                        Type = InventoryDocumentKinds.Receipt,
                        Id = r.Id,
                        Number = r.ReceiptNumber,
                        StatusCode = (byte)r.Status,
                        Date = r.ReceiptDate,
                        WarehouseId = r.WarehouseId,
                        CounterpartyId = r.SupplierId,
                        CounterpartyKind = CounterpartySupplier,
                        LineCount = db.StockReceiptItems.Count(i => i.ReceiptId == r.Id),
                        TotalQuantity = db.StockReceiptItems.Where(i => i.ReceiptId == r.Id).Sum(i => (decimal?)i.Quantity) ?? 0,
                        CreatedAtUtc = r.CreatedAtUtc,
                    });
                }

            case InventoryDocumentKinds.Distribution:
                {
                    IQueryable<DistributionDoc> s = db.Distributions.ApplyWarehouseScope(warehouseContext).ApplyWarehouseFilter(q.WarehouseId);
                    if (WarehouseScopeExtensions.KindIds(q.WarehouseId, q.Kind, db.Warehouses) is { } ids)
                    {
                        s = s.Where(d => ids.Contains(d.WarehouseId));
                    }

                    if (q.Status is not null)
                    {
                        if (!EnumInput.TryParseDefined(q.Status, out DistributionStatus status))
                        {
                            return null;
                        }

                        s = s.Where(d => d.Status == status);
                    }

                    if (q.From is { } from)
                    {
                        s = s.Where(d => d.DistributionDate >= from);
                    }

                    if (q.To is { } to)
                    {
                        s = s.Where(d => d.DistributionDate <= to);
                    }

                    if (pattern is not null)
                    {
                        s = s.Where(d => EF.Functions.ILike(d.DistributionNumber, pattern, LikePattern.EscapeChar));
                    }

                    return s.Select(d => new DocRow
                    {
                        Type = InventoryDocumentKinds.Distribution,
                        Id = d.Id,
                        Number = d.DistributionNumber,
                        StatusCode = (byte)d.Status,
                        Date = d.DistributionDate,
                        WarehouseId = d.WarehouseId,
                        CounterpartyId = d.BeneficiaryId,
                        CounterpartyKind = CounterpartyBeneficiary,
                        LineCount = db.DistributionItems.Count(i => i.DistributionId == d.Id),
                        TotalQuantity = db.DistributionItems.Where(i => i.DistributionId == d.Id).Sum(i => (decimal?)i.Quantity) ?? 0,
                        CreatedAtUtc = d.CreatedAtUtc,
                    });
                }

            case InventoryDocumentKinds.Transfer:
                {
                    IQueryable<StockTransfer> s = db.StockTransfers.ApplyWarehouseScope(warehouseContext).ApplyWarehouseFilter(q.WarehouseId, db.Warehouses, q.Kind);
                    if (q.Status is not null)
                    {
                        if (!EnumInput.TryParseDefined(q.Status, out TransferStatus status))
                        {
                            return null;
                        }

                        s = s.Where(t => t.Status == status);
                    }

                    if (q.From is { } from)
                    {
                        s = s.Where(t => (t.DispatchDate ?? t.ReceiptDate) >= from);
                    }

                    if (q.To is { } to)
                    {
                        s = s.Where(t => (t.DispatchDate ?? t.ReceiptDate) <= to);
                    }

                    if (pattern is not null)
                    {
                        s = s.Where(t => EF.Functions.ILike(t.TransferNumber, pattern, LikePattern.EscapeChar));
                    }

                    return s.Select(t => new DocRow
                    {
                        Type = InventoryDocumentKinds.Transfer,
                        Id = t.Id,
                        Number = t.TransferNumber,
                        StatusCode = (byte)t.Status,
                        Date = t.DispatchDate ?? t.ReceiptDate,
                        WarehouseId = t.SourceWarehouseId,
                        CounterpartyId = t.DestinationWarehouseId,
                        CounterpartyKind = CounterpartyWarehouse,
                        LineCount = db.StockTransferItems.Count(i => i.TransferId == t.Id),
                        TotalQuantity = db.StockTransferItems.Where(i => i.TransferId == t.Id).Sum(i => (decimal?)i.DispatchedQuantity) ?? 0,
                        CreatedAtUtc = t.CreatedAtUtc,
                    });
                }

            case InventoryDocumentKinds.Adjustment:
                {
                    IQueryable<StockAdjustment> s = db.StockAdjustments.ApplyWarehouseScope(warehouseContext).ApplyWarehouseFilter(q.WarehouseId, db.Warehouses, q.Kind);
                    if (q.Status is not null)
                    {
                        if (!EnumInput.TryParseDefined(q.Status, out AdjustmentStatus status))
                        {
                            return null;
                        }

                        s = s.Where(a => a.Status == status);
                    }

                    if (q.From is { } from)
                    {
                        s = s.Where(a => a.AdjustmentDate >= from);
                    }

                    if (q.To is { } to)
                    {
                        s = s.Where(a => a.AdjustmentDate <= to);
                    }

                    if (pattern is not null)
                    {
                        s = s.Where(a => EF.Functions.ILike(a.AdjustmentNumber, pattern, LikePattern.EscapeChar));
                    }

                    return s.Select(a => new DocRow
                    {
                        Type = InventoryDocumentKinds.Adjustment,
                        Id = a.Id,
                        Number = a.AdjustmentNumber,
                        StatusCode = (byte)a.Status,
                        Date = a.AdjustmentDate,
                        WarehouseId = a.WarehouseId,
                        CounterpartyId = null,
                        CounterpartyKind = 0,
                        LineCount = db.StockAdjustmentItems.Count(i => i.AdjustmentId == a.Id),
                        TotalQuantity = db.StockAdjustmentItems.Where(i => i.AdjustmentId == a.Id).Sum(i => (decimal?)(i.CountedQuantity - i.SystemQuantity)) ?? 0,
                        CreatedAtUtc = a.CreatedAtUtc,
                    });
                }

            case InventoryDocumentKinds.Return:
                {
                    IQueryable<StockReturn> s = db.StockReturns.ApplyWarehouseScope(warehouseContext).ApplyWarehouseFilter(q.WarehouseId, db.Warehouses, q.Kind);
                    if (q.Status is not null)
                    {
                        if (!EnumInput.TryParseDefined(q.Status, out ReturnStatus status))
                        {
                            return null;
                        }

                        s = s.Where(r => r.Status == status);
                    }

                    if (q.From is { } from)
                    {
                        s = s.Where(r => r.ReturnDate >= from);
                    }

                    if (q.To is { } to)
                    {
                        s = s.Where(r => r.ReturnDate <= to);
                    }

                    if (pattern is not null)
                    {
                        s = s.Where(r => EF.Functions.ILike(r.ReturnNumber, pattern, LikePattern.EscapeChar));
                    }

                    return s.Select(r => new DocRow
                    {
                        Type = InventoryDocumentKinds.Return,
                        Id = r.Id,
                        Number = r.ReturnNumber,
                        StatusCode = (byte)r.Status,
                        Date = r.ReturnDate,
                        WarehouseId = r.WarehouseId,
                        CounterpartyId = r.SupplierId ?? r.BeneficiaryId,
                        CounterpartyKind = r.SupplierId != null ? CounterpartySupplier : CounterpartyBeneficiary,
                        LineCount = db.StockReturnItems.Count(i => i.ReturnId == r.Id),
                        TotalQuantity = db.StockReturnItems.Where(i => i.ReturnId == r.Id).Sum(i => (decimal?)i.Quantity) ?? 0,
                        CreatedAtUtc = r.CreatedAtUtc,
                    });
                }

            case InventoryDocumentKinds.KitchenIssue:
                {
                    IQueryable<KitchenIssue> s = db.KitchenIssues.ApplyWarehouseScope(warehouseContext);
                    if (q.WarehouseId is { } warehouseId)
                    {
                        s = s.Where(i => i.WarehouseId == warehouseId);
                    }

                    if (WarehouseScopeExtensions.KindIds(q.WarehouseId, q.Kind, db.Warehouses) is { } ids)
                    {
                        s = s.Where(i => ids.Contains(i.WarehouseId));
                    }

                    if (q.Status is not null)
                    {
                        if (!EnumInput.TryParseDefined(q.Status, out KitchenIssueStatus status))
                        {
                            return null;
                        }

                        s = s.Where(i => i.Status == status);
                    }

                    // A kitchen issue has no document date: its creation instant stands in (UTC day bounds).
                    if (q.From is { } from)
                    {
                        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                        s = s.Where(i => i.CreatedAtUtc >= start);
                    }

                    if (q.To is { } to)
                    {
                        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                        s = s.Where(i => i.CreatedAtUtc < end);
                    }

                    if (pattern is not null)
                    {
                        s = s.Where(i => EF.Functions.ILike(i.Number, pattern, LikePattern.EscapeChar));
                    }

                    return s.Select(i => new DocRow
                    {
                        Type = InventoryDocumentKinds.KitchenIssue,
                        Id = i.Id,
                        Number = i.Number,
                        StatusCode = (byte)i.Status,
                        Date = null,
                        WarehouseId = i.WarehouseId,
                        CounterpartyId = i.KitchenId,
                        CounterpartyKind = CounterpartyKitchen,
                        LineCount = db.KitchenIssueItems.Count(x => x.IssueId == i.Id),
                        TotalQuantity = db.KitchenIssueItems.Where(x => x.IssueId == i.Id).Sum(x => (decimal?)x.Quantity) ?? 0,
                        CreatedAtUtc = i.CreatedAtUtc,
                    });
                }

            default:
                return null;
        }
    }

    private async Task<IReadOnlyList<InventoryDocumentRow>> ResolveAsync(List<DocRow> rows, CancellationToken ct)
    {
        var warehouseIds = rows.Select(r => r.WarehouseId)
            .Concat(rows.Where(r => r.CounterpartyKind == CounterpartyWarehouse).Select(r => r.CounterpartyId!.Value)).ToHashSet();
        Dictionary<Guid, string> warehouses = await db.Warehouses.Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.NameAr, ct);
        Guid[] Ids(byte kind) => rows.Where(r => r.CounterpartyKind == kind && r.CounterpartyId != null).Select(r => r.CounterpartyId!.Value).Distinct().ToArray();
        var supplierNames = (await suppliers.GetAsync(Ids(CounterpartySupplier), ct)).ToDictionary(s => s.Id, s => s.NameAr);
        var beneficiaryNames = (await beneficiaries.GetAsync(Ids(CounterpartyBeneficiary), ct)).ToDictionary(b => b.Id, b => b.FullNameAr);
        var kitchenNames = (await kitchens.GetAsync(Ids(CounterpartyKitchen), ct)).ToDictionary(k => k.Id, k => k.NameAr);

        string? Name(DocRow r) => r.CounterpartyId is not { } id
            ? null
            : r.CounterpartyKind switch
            {
                CounterpartySupplier => supplierNames.GetValueOrDefault(id),
                CounterpartyBeneficiary => beneficiaryNames.GetValueOrDefault(id),
                CounterpartyKitchen => kitchenNames.GetValueOrDefault(id),
                CounterpartyWarehouse => warehouses.GetValueOrDefault(id),
                _ => null,
            };

        return rows.Select(r => new InventoryDocumentRow(
                r.Type, r.Id, r.Number, InventoryDocumentKinds.StatusName(r.Type, r.StatusCode),
                r.Date ?? DateOnly.FromDateTime(r.CreatedAtUtc), r.WarehouseId, warehouses.GetValueOrDefault(r.WarehouseId),
                r.CounterpartyId, Name(r), r.LineCount, r.TotalQuantity, r.CreatedAtUtc))
            .ToList();
    }

    /// <summary>The shared projection of the six kinds (one SQL <c>UNION ALL</c> row shape).</summary>
    private sealed class DocRow
    {
        public string Type { get; init; } = null!;
        public Guid Id { get; init; }
        public string Number { get; init; } = null!;
        public byte StatusCode { get; init; }
        public DateOnly? Date { get; init; }
        public Guid WarehouseId { get; init; }
        public Guid? CounterpartyId { get; init; }
        public byte CounterpartyKind { get; init; }
        public int LineCount { get; init; }
        public decimal TotalQuantity { get; init; }
        public DateTime CreatedAtUtc { get; init; }
    }
}
