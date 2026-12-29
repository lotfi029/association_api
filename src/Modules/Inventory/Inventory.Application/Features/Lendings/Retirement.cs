using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Lending;
using Inventory.Domain.Attachments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Lendings;

internal sealed class CreateRetirementRequestValidator : AbstractValidator<CreateRetirementRequestCommand>
{
    public CreateRetirementRequestValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined<RetirementReason>(r, out _)).WithMessage("سبب التكهين غير صالح.");
        RuleFor(c => c.DisposalMethod).Must(d => EnumInput.TryParseDefined<DisposalMethod>(d, out _)).When(c => c.DisposalMethod is not null).WithMessage("طريقة التصرف غير صالحة.");
        RuleFor(c => c.Details).MaximumLength(RetirementRequest.TextMax);
        RuleFor(c => c).Must(c => (c.UnitIds?.Count ?? 0) + (c.Lines?.Count ?? 0) is > 0 and <= 100).WithMessage("حدد سطرًا واحدًا على الأقل (حتى 100).");
        RuleForEach(c => c.Lines).ChildRules(l => l.RuleFor(x => x.Quantity).GreaterThan(0));
    }
}

/// <summary>
/// Inventory.Retirement.Request (plan §5 "Retirement", D13): unit lines (not OnLoan / Retired / already pending → unit
/// PendingRetirement, previous status remembered) and/or quantity lines of ordinary products (≤ the batch's stock in the
/// warehouse - NOT reserved, re-checked at approval). One document, approval needed (D3).
/// </summary>
internal sealed class CreateRetirementRequestHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateRetirementRequestCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateRetirementRequestCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return active.Error;
        }

        EnumInput.TryParseDefined(command.Reason, out RetirementReason reason);
        DisposalMethod? disposal = command.DisposalMethod is not null && EnumInput.TryParseDefined(command.DisposalMethod, out DisposalMethod d) ? d : null;
        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Result<RetirementRequest> created = RetirementRequest.Create(
            await DocumentNumbering.NextAsync(db, "rtr_seq", "RTR", 6, ct), command.WarehouseId, reason, command.Details, disposal, employeeId, now, null);
        if (created.IsFailure)
        {
            return created.Error;
        }

        RetirementRequest request = created.Value!;
        db.RetirementRequests.Add(request);
        foreach (Guid unitId in (command.UnitIds ?? []).Distinct())
        {
            var unit = await db.LendableUnits.Where(u => u.Id == unitId).Select(u => new { u.Status, u.WarehouseId, u.UnitValue }).FirstOrDefaultAsync(ct);
            if (unit is null || unit.Status == LendableUnitStatus.Voided)
            {
                return LendableUnitErrors.NotFound;
            }

            if (unit.Status is not (LendableUnitStatus.Available or LendableUnitStatus.UnderMaintenance))
            {
                return RetirementErrors.UnitNotEligible;
            }

            if (unit.WarehouseId != command.WarehouseId)
            {
                return RetirementErrors.WarehouseMismatch;
            }

            Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
                db, unitId, unit.Status, new UnitChange(LendableUnitStatus.PendingRetirement),
                new UnitEventContext(UnitEventType.RetirementRequested, now, employeeId, LendingLabels.Ar(reason), DocumentType: "RetirementRequest",
                    DocumentId: request.Id, DocumentNumber: request.Number),
                ct);
            if (changed.IsFailure)
            {
                return changed.Error;
            }

            db.RetirementRequestItems.Add(RetirementRequestItem.ForUnit(request.Id, unitId, unit.Status, unit.WarehouseId, unit.UnitValue).ValueOrThrow());
        }

        // LR-FIX-1: two lines of one item are one line of their sum - each would pass the stock check alone.
        IEnumerable<RetirementQuantityLine> quantityLines = (command.Lines ?? [])
            .GroupBy(l => l.ProductId)
            .Select(g => new RetirementQuantityLine(g.Key, g.Sum(l => l.Quantity)));
        foreach (RetirementQuantityLine line in quantityLines)
        {
            var product = await db.Items.Where(p => p.Id == line.ProductId).Select(p => new { p.IsLendable, p.StockUomId }).FirstOrDefaultAsync(ct);
            if (product is null)
            {
                return ProductErrors.NotFound;
            }

            if (product.IsLendable)
            {
                return RetirementErrors.LendableQuantityLine;
            }

            if (!await Features.Products.QuantityRules.IsAllowedForUnitAsync(db, product.StockUomId, line.Quantity, ct))
            {
                return LendingLegacyCodes.QuantityMustBeInteger;
            }

            var balance = await db.StockBalances.ApplyWarehouseScope(warehouseContext)
                .Where(s => s.ItemId == line.ProductId && s.WarehouseId == command.WarehouseId)
                .Select(s => new { s.ActualQty, s.ValuationRate }).FirstOrDefaultAsync(ct);
            if (balance is null || line.Quantity > balance.ActualQty)
            {
                return RetirementErrors.InsufficientStock;
            }

            db.RetirementRequestItems.Add(RetirementRequestItem.ForQuantity(request.Id, line.ProductId, line.Quantity, balance.ValuationRate).ValueOrThrow());
        }

        await db.SaveChangesAsync(ct);
        return request.Id;
    }
}

internal sealed class DecideRetirementValidator : AbstractValidator<DecideRetirementCommand>
{
    public DecideRetirementValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Note).NotEmpty().When(c => !c.Approve).WithMessage("سبب الرفض مطلوب.");
        RuleFor(c => c.Note).MaximumLength(RetirementRequest.TextMax);
        RuleFor(c => c.DisposalMethod).Must(d => EnumInput.TryParseDefined<DisposalMethod>(d, out _)).When(c => c.DisposalMethod is not null).WithMessage("طريقة التصرف غير صالحة.");
    }
}

/// <summary>
/// Inventory.Retirement.Approve (plan §5, D3): the approver is never the requester (409 <c>Retirement.SelfApproval</c>, also a
/// CHECK). <b>Approve:</b> quantity lines re-checked and decremented (409 <c>Retirement.InsufficientStock</c> if stock left
/// meanwhile), in-warehouse units −1 each, all with a <c>Retirement</c> ledger row; units Retired (out of every warehouse);
/// a unit lost / damaged on a household's loan raises <c>LentUnitRetired</c>. <b>Reject:</b> note required; units back to
/// their previous status and warehouse. LR-FIX-1 (owner decision): a request holding a lost line can't be rejected
/// (409 <c>Retirement.LostLineFinal</c>) - a device found later comes back through «عُثر عليه».
/// </summary>
internal sealed class DecideRetirementHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<DecideRetirementCommand>
{
    public async Task<Result> HandleAsync(DecideRetirementCommand command, CancellationToken ct = default)
    {
        RetirementRequest? request = await db.RetirementRequests.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return Result.Failure(RetirementErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, request.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (!command.Approve && (await LostUnits.ForRequestsAsync(db, [request.Id], ct)).Count > 0)
        {
            return Result.Failure(RetirementErrors.LostLineFinal);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DisposalMethod? disposal = command.DisposalMethod is not null && EnumInput.TryParseDefined(command.DisposalMethod, out DisposalMethod d) ? d : null;
        Result decided = command.Approve ? request.Approve(employeeId, command.Note, disposal, now) : request.Reject(employeeId, command.Note ?? "", now);
        if (decided.IsFailure)
        {
            return decided;
        }

        List<RetirementRequestItem> lines = await db.RetirementRequestItems.Where(i => i.RequestId == request.Id).ToListAsync(ct);
        var source = request.SourceReturnId is { } returnId
            ? await db.LendingReturns.Where(r => r.Id == returnId).Join(db.Lendings, r => r.LendingId, l => l.Id, (r, l) => new { l.Id, l.Number, l.FamilyId }).FirstOrDefaultAsync(ct)
            : null;
        // LR-FIX-3 (D7): a quantity line of a product turned lendable since the request would take stock with no unit behind it.
        if (command.Approve
            && await LendingStock.AnyLendableAsync(db, [.. lines.Where(l => l.UnitId is null && l.ProductId is not null).Select(l => l.ProductId!.Value)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        foreach (RetirementRequestItem line in lines)
        {
            if (line.UnitId is { } unitId)
            {
                Result unitResult = command.Approve
                    ? await RetireUnitAsync(unitId, request, source?.Id, source?.Number, source?.FamilyId, employeeId, now, ct)
                    : await RestoreUnitAsync(unitId, line, request, command.Note!, employeeId, now, ct);
                if (unitResult.IsFailure)
                {
                    return unitResult;
                }
            }
            else if (command.Approve)
            {
                Result moved = await LendingStock.MoveAsync(
                    db, VoucherType.Retirement, request.Id, request.Number, OrganizationCalendar.Today(timeProvider), employeeId,
                    line.ProductId!.Value, request.WarehouseId, -line.Quantity!.Value, line.Id, now, ct);
                if (moved.IsFailure)
                {
                    return Result.Failure(RetirementErrors.InsufficientStock);
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result> RetireUnitAsync(
        Guid unitId, RetirementRequest request, Guid? lendingId, string? lendingNumber, Guid? familyId, Guid employeeId, DateTime now, CancellationToken ct)
    {
        Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
            db, unitId, LendableUnitStatus.PendingRetirement, new UnitChange(LendableUnitStatus.Retired, SetWarehouse: true, WarehouseId: null),
            new UnitEventContext(UnitEventType.Retired, now, employeeId,
                request.DisposalMethod is { } dm ? $"{LendingLabels.Ar(request.Reason)} · {LendingLabels.Ar(dm)}" : LendingLabels.Ar(request.Reason),
                familyId, null, "RetirementRequest", request.Id, request.Number),
            ct);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error);
        }

        UnitSnapshot unit = changed.Value!;
        if (unit.WarehouseIdBefore is { } wh)
        {
            Result moved = await LendingStock.MoveAsync(
                db, VoucherType.Retirement, request.Id, request.Number, OrganizationCalendar.Today(timeProvider), employeeId,
                unit.ProductId, wh, -1, unitId, now, ct);
            if (moved.IsFailure)
            {
                return Result.Failure(RetirementErrors.InsufficientStock);
            }
        }

        if (familyId is { } family)
        {
            string productName = await db.Items.Where(p => p.Id == unit.ProductId).Select(p => p.NameAr).FirstAsync(ct);
            db.Outbox().Enqueue(new LentUnitRetired(
                Guid.CreateVersion7(), timeProvider.GetUtcNow(), unit.Id, unit.UnitNumber, productName, family, request.Reason.ToString(), request.Number,
                lendingId, lendingNumber));
        }

        return Result.Success();
    }

    private async Task<Result> RestoreUnitAsync(
        Guid unitId, RetirementRequestItem line, RetirementRequest request, string note, Guid employeeId, DateTime now, CancellationToken ct)
    {
        Guid? restoreWarehouse = line.PreviousWarehouseId ?? request.WarehouseId;
        LendableUnitStatus restore = line.PreviousUnitStatus ?? LendableUnitStatus.UnderMaintenance;
        Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
            db, unitId, LendableUnitStatus.PendingRetirement, new UnitChange(restore, SetWarehouse: true, WarehouseId: restoreWarehouse),
            new UnitEventContext(UnitEventType.RetirementRejected, now, employeeId, note, DocumentType: "RetirementRequest", DocumentId: request.Id,
                DocumentNumber: request.Number),
            ct);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error);
        }

        // RVF-LOW (A8): only a lost unit has no warehouse, and a lost line is final (reject refuses it above;
        // LR-FIX-1) - it comes back only through «عُثر عليه». The old restore-to-stock branch could never run; a unit
        // without a warehouse reaching here is refused, never silently left out of stock (D7).
        if (changed.Value!.WarehouseIdBefore is null)
        {
            return Result.Failure(RetirementErrors.LostLineFinal);
        }

        return Result.Success();
    }
}

/// <summary>Inventory.Retirement.Request - the requester cancels a Pending request; its units go back like a rejection.
/// LR-FIX-1: a request raised by a return is never cancelled (409 <c>Retirement.FromReturn</c>) - its lines came from the
/// return's decision; a lost line can only be approved.</summary>
internal sealed class CancelRetirementHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<CancelRetirementCommand>
{
    public async Task<Result> HandleAsync(CancelRetirementCommand command, CancellationToken ct = default)
    {
        RetirementRequest? request = await db.RetirementRequests.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return Result.Failure(RetirementErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, request.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (request.SourceReturnId is not null)
        {
            return Result.Failure((await LostUnits.ForRequestsAsync(db, [request.Id], ct)).Count > 0 ? RetirementErrors.LostLineFinal : RetirementErrors.FromReturn);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        Result cancelled = request.Cancel(employeeId);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (RetirementRequestItem line in await db.RetirementRequestItems.Where(i => i.RequestId == request.Id && i.UnitId != null).ToListAsync(ct))
        {
            Guid? restoreWarehouse = line.PreviousWarehouseId ?? request.WarehouseId;
            Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
                db, line.UnitId!.Value, LendableUnitStatus.PendingRetirement,
                new UnitChange(line.PreviousUnitStatus ?? LendableUnitStatus.UnderMaintenance, SetWarehouse: true, WarehouseId: restoreWarehouse),
                new UnitEventContext(UnitEventType.RetirementRejected, now, employeeId, "أُلغي طلب التكهين", DocumentType: "RetirementRequest",
                    DocumentId: request.Id, DocumentNumber: request.Number),
                ct);
            if (changed.IsFailure)
            {
                return Result.Failure(changed.Error);
            }

            if (changed.Value!.WarehouseIdBefore is null) // RVF-LOW (A8): see RestoreUnitAsync
            {
                return Result.Failure(RetirementErrors.LostLineFinal);
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetRetirementRequestsValidator : AbstractValidator<GetRetirementRequestsQuery>
{
    private static readonly string[] SortKeys = ["warehouse", "reason", "disposal", "lines", "value", "requested", "status"];

    public GetRetirementRequestsValidator()
    {
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<RetirementStatus>(s, out _)).When(q => q.Status is not null).WithMessage("حالة الطلب غير صالحة.");
        RuleFor(q => q.Reason).Must(s => EnumInput.TryParseDefined<RetirementReason>(s, out _)).When(q => q.Reason is not null).WithMessage("السبب غير صالح.");
        RuleFor(q => q.Search).MaximumLength(100).WithMessage("نص البحث حتى 100 حرف.");
        LendingPaging.Rules(this, q => q.Page, q => q.PageSize);
        this.ApplySortRules(q => q.Sort, SortKeys);
    }
}

/// <summary>Inventory.Lending.View or Retirement.Request - «طلبات التكهين» (and RP5 with status=Approved). Newest first, or by a
/// column of the report.</summary>
internal sealed class GetRetirementRequestsHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : IQueryHandler<GetRetirementRequestsQuery, IReadOnlyList<RetirementSummary>>
{
    public async Task<Result<IReadOnlyList<RetirementSummary>>> HandleAsync(GetRetirementRequestsQuery q, CancellationToken ct = default)
    {
        IQueryable<RetirementRequest> requests = db.RetirementRequests.ApplyWarehouseScope(warehouseContext);
        if (q.Status is not null && EnumInput.TryParseDefined(q.Status, out RetirementStatus status))
        {
            requests = requests.Where(r => r.Status == status);
        }

        if (q.Reason is not null && EnumInput.TryParseDefined(q.Reason, out RetirementReason reason))
        {
            requests = requests.Where(r => r.Reason == reason);
        }

        if (q.WarehouseId is { } w)
        {
            requests = requests.Where(r => r.WarehouseId == w);
        }

        if (LikePattern.Contains(q.Search) is { } pattern)
        {
            requests = requests.Where(r => EF.Functions.ILike(r.Number, pattern, LikePattern.EscapeChar)
                || db.RetirementRequestItems.Any(i => i.RequestId == r.Id
                    && (db.Items.Any(p => p.Id == i.ProductId && EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar))
                        || db.LendableUnits.Any(u => u.Id == i.UnitId
                            && (EF.Functions.ILike(u.UnitNumber, pattern, LikePattern.EscapeChar)
                                || u.SerialNumber != null && EF.Functions.ILike(u.SerialNumber, pattern, LikePattern.EscapeChar)
                                || db.Items.Any(p => p.Id == u.ProductId && EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar)))))));
        }

        // LR-FIX-1: RP5 (status=Approved) is dated by the decision, every other list by the request.
        bool byDecision = q.Status is not null && EnumInput.TryParseDefined(q.Status, out RetirementStatus dated) && dated == RetirementStatus.Approved;
        if (q.From is { } from)
        {
            DateTime start = OrganizationCalendar.LocalDayStartUtc(from);
            requests = byDecision ? requests.Where(r => r.DecidedAtUtc >= start) : requests.Where(r => r.RequestedAtUtc >= start);
        }

        if (q.To is { } to)
        {
            DateTime end = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));
            requests = byDecision ? requests.Where(r => r.DecidedAtUtc < end) : requests.Where(r => r.RequestedAtUtc < end);
        }

        var sort = ReportSort.Parse(q.Sort);
        bool down = sort is { Descending: true };
        IOrderedQueryable<RetirementRequest>? sorted = sort?.Key switch
        {
            "warehouse" => await requests.OrderByNameAsync(
                r => r.WarehouseId, db.Warehouses.Where(w => requests.Select(r => r.WarehouseId).Contains(w.Id)).Select(w => new SortName(w.Id, w.NameAr)), down, ct),
            "reason" => requests.OrderBySort(ReportSorting.WordOrder<RetirementRequest, RetirementReason>(r => r.Reason, LendingLabels.Ar), down),
            "disposal" => requests.OrderBySort(ReportSorting.WordOrder<RetirementRequest, DisposalMethod>(r => r.DisposalMethod, LendingLabels.Ar), down),
            // counted and summed as RetirementReads does
            "lines" => requests.OrderBySort(r => db.RetirementRequestItems.Count(i => i.RequestId == r.Id), down),
            // association_docs#249: never for a caller the value is not sent to - the order would tell it
            "value" when Documents.StockPrices.Shown(currentUser) => requests.OrderBySort(r => db.RetirementRequestItems.Where(i => i.RequestId == r.Id).Sum(i => (decimal?)(i.UnitValueSnapshot * (i.Quantity ?? 1))), down),
            "requested" => requests.OrderBySort(r => r.RequestedAtUtc, down),
            "status" => requests.OrderBySort(ReportSorting.WordOrder<RetirementRequest, RetirementStatus>(r => r.Status, LendingLabels.Ar), down),
            _ => null,
        };
        requests = (sorted?.ThenByDescending(r => r.Number) ?? requests.OrderByDescending(r => r.Number)).ThenBy(r => r.Id);
        int total = await requests.CountAsync(ct);
        if (q.Page is { } page)
        {
            int size = q.PageSize ?? OptionalPaging.DefaultPageSize;
            requests = requests.Skip(page * size).Take(size);
        }

        List<RetirementSummary> rows = await RetirementReads.SummariesAsync(db, requests, currentUser, ct);
        return Result.Success<IReadOnlyList<RetirementSummary>>(new PagedList<RetirementSummary>(rows, total));
    }
}

internal sealed class GetRetirementRequestHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : IQueryHandler<GetRetirementRequestQuery, RetirementDetail>
{
    public async Task<Result<RetirementDetail>> HandleAsync(GetRetirementRequestQuery q, CancellationToken ct = default)
    {
        IQueryable<RetirementRequest> one = db.RetirementRequests.ApplyWarehouseScope(warehouseContext).Where(r => r.Id == q.Id);
        var extra = await one.Select(r => new { r.Details, r.DecisionNote }).FirstOrDefaultAsync(ct);
        if (extra is null)
        {
            return Result.Failure<RetirementDetail>(RetirementErrors.NotFound);
        }

        RetirementSummary summary = (await RetirementReads.SummariesAsync(db, one, currentUser, ct))[0];
        HashSet<(Guid RequestId, Guid UnitId)> lost = await LostUnits.ForRequestsAsync(db, [q.Id], ct);
        var lines = await db.RetirementRequestItems.Where(i => i.RequestId == q.Id)
            .Select(i => new
            {
                i.Id,
                i.UnitId,
                i.ProductId,
                i.Quantity,
                i.PreviousUnitStatus,
                i.UnitValueSnapshot,
                Unit = db.LendableUnits.Where(u => u.Id == i.UnitId).Select(u => new { u.UnitNumber, u.ProductId, u.SerialNumber, u.Status, u.Condition }).FirstOrDefault(),
            }).ToListAsync(ct);
        List<Guid> productIds = [.. lines.Select(l => l.ProductId ?? l.Unit!.ProductId).Distinct()];
        Dictionary<Guid, string> names = await db.Items.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.NameAr, ct);
        bool prices = Documents.StockPrices.Shown(currentUser);
        List<RetirementLineDetail> details = [.. lines.Select(l =>
        {
            Guid productId = l.ProductId ?? l.Unit!.ProductId;
            return new RetirementLineDetail(
                l.Id, l.UnitId, l.Unit?.UnitNumber, productId, names.GetValueOrDefault(productId, "—"),
                l.Quantity ?? 1, l.PreviousUnitStatus?.ToString(), prices ? l.UnitValueSnapshot : null, l.UnitId is { } u && lost.Contains((q.Id, u)),
                l.Unit?.SerialNumber, l.Unit?.Status.ToString(), l.Unit is null ? null : LendingLabels.Ar(l.Unit.Status),
                l.Unit?.Condition.ToString(), l.Unit is null ? null : LendingLabels.Ar(l.Unit.Condition));
        })];
        var source = summary.SourceReturnId is { } returnId
            ? await db.Lendings.ApplyWarehouseScope(warehouseContext).Where(l => db.LendingReturns.Any(r => r.Id == returnId && r.LendingId == l.Id))
                .Select(l => new { l.Id, l.Number }).FirstOrDefaultAsync(ct)
            : null;
        List<LendingAttachmentItem> attachments = await db.Attachments
            .Where(a => a.OwnerType == AttachmentOwnerType.RetirementRequest && a.OwnerId == q.Id && a.IsActive).OrderBy(a => a.CreatedAtUtc)
            .Select(a => new LendingAttachmentItem(a.Id, a.Kind.ToString(), a.OriginalName, a.ContentType, a.SizeBytes, a.CreatedAtUtc)).ToListAsync(ct);
        return Result.Success(new RetirementDetail(summary, extra.Details, extra.DecisionNote, details, source?.Id, source?.Number, attachments));
    }
}

internal static class RetirementReads
{
    public static async Task<List<RetirementSummary>> SummariesAsync(
        InventoryDbContext db, IQueryable<RetirementRequest> requests, ICurrentUser user, CancellationToken ct)
    {
        Guid me = Guid.TryParse(user.UserId, out Guid id) ? id : Guid.Empty;
        bool approver = user.HasPermission(InventoryPermissions.Retirement.Request); // APPROVALS-REMOVED: the requester finishes it
        bool prices = Documents.StockPrices.Shown(user);
        var rows = await requests.Select(r => new
        {
            r.Id,
            r.Number,
            r.WarehouseId,
            r.Reason,
            r.DisposalMethod,
            r.Status,
            r.RequestedByEmployeeId,
            r.RequestedAtUtc,
            r.DecidedByEmployeeId,
            r.DecidedAtUtc,
            r.SourceReturnId,
            r.Details,
            Lines = db.RetirementRequestItems.Count(i => i.RequestId == r.Id),
            Value = db.RetirementRequestItems.Where(i => i.RequestId == r.Id).Sum(i => (decimal?)(i.UnitValueSnapshot * (i.Quantity ?? 1))),
        }).ToListAsync(ct);
        HashSet<(Guid RequestId, Guid UnitId)> lost = await LostUnits.ForRequestsAsync(db, [.. rows.Where(r => r.SourceReturnId != null).Select(r => r.Id)], ct);
        ILookup<Guid, RetirementItemCount> items = await ItemsAsync(db, [.. rows.Select(r => r.Id)], ct);
        return [.. rows.Select(r => new RetirementSummary(
            r.Id, r.Number, r.WarehouseId, r.Reason.ToString(), LendingLabels.Ar(r.Reason), r.DisposalMethod?.ToString(),
            r.DisposalMethod is { } dm ? LendingLabels.Ar(dm) : null, r.Status.ToString(), LendingLabels.Ar(r.Status), r.RequestedByEmployeeId,
            r.RequestedAtUtc, r.DecidedByEmployeeId, r.DecidedAtUtc, r.Lines, prices ? r.Value : null, r.SourceReturnId,
            approver && r.Status == RetirementStatus.Pending, lost.Any(x => x.RequestId == r.Id),
            r.RequestedByEmployeeId == me, r.Details, [.. items[r.Id]]))];
    }

    /// <summary>#245: what each request takes out, by item: one read for all the rows.</summary>
#pragma warning disable AMS0002 // the ids are requests the caller already read through the warehouse scope
    private static async Task<ILookup<Guid, RetirementItemCount>> ItemsAsync(InventoryDbContext db, IReadOnlyCollection<Guid> requestIds, CancellationToken ct)
    {
        var lines = await db.RetirementRequestItems.Where(i => requestIds.Contains(i.RequestId))
            .Select(i => new
            {
                i.RequestId,
                Quantity = i.Quantity ?? 1,
                ItemId = i.ProductId ?? db.LendableUnits.Where(u => u.Id == i.UnitId).Select(u => (Guid?)u.ProductId).FirstOrDefault(),
            })
            .Join(db.Items, x => x.ItemId, p => (Guid?)p.Id, (x, p) => new { x.RequestId, x.Quantity, ItemId = p.Id, p.NameAr }).ToListAsync(ct);
        return lines.GroupBy(x => new { x.RequestId, x.ItemId, x.NameAr }).OrderBy(g => g.Key.NameAr, StringComparer.Ordinal)
            .ToLookup(g => g.Key.RequestId, g => new RetirementItemCount(g.Key.NameAr, g.Sum(x => x.Quantity)));
    }
#pragma warning restore AMS0002
}
