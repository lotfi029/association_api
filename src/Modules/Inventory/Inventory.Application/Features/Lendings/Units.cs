using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Lendings;

/// <summary>LR: the lending lists page at most 200 rows (plan §9), 0-based like every other inv list.</summary>
internal static class LendingPaging
{
    public const int MaxPageSize = 200;

    public static void Rules<T>(AbstractValidator<T> v, Func<T, int?> page, Func<T, int?> size)
    {
        v.RuleFor(x => page(x)).GreaterThanOrEqualTo(0).When(x => page(x) is not null).WithMessage("رقم الصفحة غير صالح.");
        v.RuleFor(x => size(x)).InclusiveBetween(1, MaxPageSize).When(x => size(x) is not null).WithMessage("حجم الصفحة من 1 إلى 200.");
    }
}

internal sealed class GetLendableUnitsValidator : AbstractValidator<GetLendableUnitsQuery>
{
    public GetLendableUnitsValidator()
    {
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<LendableUnitStatus>(s, out _)).When(q => q.Status is not null).WithMessage("حالة الجهاز غير صالحة.");
        RuleFor(q => q.Condition).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out _)).When(q => q.Condition is not null).WithMessage("الحالة الفنية غير صالحة.");
        RuleFor(q => q.Search).MaximumLength(100);
        LendingPaging.Rules(this, q => q.Page, q => q.PageSize);
    }
}

/// <summary>The shared filter of the unit list and its facets (one place - the FamilyFilters precedent). Voided units are
/// never listed (R4). <paramref name="except"/> leaves out one group's own filter (facet counts).</summary>
internal static class UnitFilters
{
    public static IQueryable<LendableUnit> Apply(
        InventoryDbContext db, IQueryable<LendableUnit> units, Guid? productId, string? status, string? condition, Guid? warehouseId,
        Guid? supplierId, string? search, string? except = null)
    {
        units = units.Where(u => u.Status != LendableUnitStatus.Voided);
        if (productId is { } p && except != "product")
        {
            units = units.Where(u => u.ProductId == p);
        }

        if (except != "status" && status is not null && EnumInput.TryParseDefined(status, out LendableUnitStatus st))
        {
            units = units.Where(u => u.Status == st);
        }

        if (except != "condition" && condition is not null && EnumInput.TryParseDefined(condition, out UnitCondition c))
        {
            units = units.Where(u => u.Condition == c);
        }

        if (warehouseId is { } w && except != "warehouse")
        {
            units = units.Where(u => u.WarehouseId == w);
        }

        if (supplierId is { } s && except != "supplier")
        {
            units = units.Where(u => u.SupplierId == s);
        }

        if (LikePattern.Contains(search) is { } pattern)
        {
            units = units.Where(u => EF.Functions.ILike(u.UnitNumber, pattern, LikePattern.EscapeChar)
                || u.SerialNumber != null && EF.Functions.ILike(u.SerialNumber, pattern, LikePattern.EscapeChar)
                || db.Items.Any(pr => pr.Id == u.ProductId && EF.Functions.ILike(pr.NameAr, pattern, LikePattern.EscapeChar)));
        }

        return units;
    }
}

/// <summary>Inventory.Lending.View. GET /api/inventory/lendable-units.</summary>
internal sealed class GetLendableUnitsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendableUnitsQuery, IReadOnlyList<LendableUnitSummary>>
{
    public async Task<Result<IReadOnlyList<LendableUnitSummary>>> HandleAsync(GetLendableUnitsQuery q, CancellationToken ct = default)
    {
        IQueryable<LendableUnit> scoped = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext);
        IQueryable<LendableUnit> units = UnitFilters.Apply(db, scoped, q.ProductId, q.Status, q.Condition, q.WarehouseId, q.SupplierId, q.Search)
            .OrderByDescending(u => u.UnitNumber).ThenBy(u => u.Id);

        int total = await units.CountAsync(ct);
        if (q.Page is { } page)
        {
            int size = q.PageSize ?? OptionalPaging.DefaultPageSize;
            units = units.Skip(page * size).Take(size);
        }

        List<LendableUnitSummary> rows = await UnitReads.ToSummariesAsync(db, units, warehouseContext, ct);
        return Result.Success<IReadOnlyList<LendableUnitSummary>>(new PagedList<LendableUnitSummary>(rows, total));
    }
}

internal sealed class GetLendableUnitFacetsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendableUnitFacetsQuery, UnitFacets>
{
    public async Task<Result<UnitFacets>> HandleAsync(GetLendableUnitFacetsQuery q, CancellationToken ct = default)
    {
        IQueryable<LendableUnit> scoped = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext);
        IQueryable<LendableUnit> F(string? except) =>
            UnitFilters.Apply(db, scoped, q.ProductId, q.Status, q.Condition, q.WarehouseId, q.SupplierId, q.Search, except);

        int total = await F(null).CountAsync(ct);
        var facets = new Dictionary<string, IReadOnlyDictionary<string, int>>
        {
            ["status"] = (await F("status").GroupBy(u => u.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => x.Key.ToString(), x => x.N),
            ["condition"] = (await F("condition").GroupBy(u => u.Condition).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => x.Key.ToString(), x => x.N),
            ["product"] = (await F("product").GroupBy(u => u.ProductId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => x.Key.ToString(), x => x.N),
            ["warehouse"] = (await F("warehouse").Where(u => u.WarehouseId != null).GroupBy(u => u.WarehouseId!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => x.Key.ToString(), x => x.N),
            ["supplier"] = (await F("supplier").Where(u => u.SupplierId != null).GroupBy(u => u.SupplierId!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
                .ToDictionary(x => x.Key.ToString(), x => x.N),
        };
        return Result.Success(new UnitFacets(total, facets));
    }
}

internal sealed class GetLendableUnitHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendableUnitQuery, LendableUnitDetail>
{
    public async Task<Result<LendableUnitDetail>> HandleAsync(GetLendableUnitQuery q, CancellationToken ct = default)
    {
        IQueryable<LendableUnit> unit = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.Id == q.Id && u.Status != LendableUnitStatus.Voided);
        // INV3: the unit's source is the PR/OB line that created it (SourceDocumentItemId → its document).
        var extra = await unit.Select(u => new
        {
            Doc = db.StockDocumentItems.Where(l => l.Id == u.SourceDocumentItemId)
                .Join(db.StockDocuments, l => l.DocumentId, d => d.Id, (l, d) => new { d.Id, d.Number }).FirstOrDefault(),
            u.Notes,
        }).FirstOrDefaultAsync(ct);
        if (extra is null)
        {
            return Result.Failure<LendableUnitDetail>(LendableUnitErrors.NotFound);
        }

        List<LendableUnitSummary> rows = await UnitReads.ToSummariesAsync(db, unit, warehouseContext, ct);
        return Result.Success(new LendableUnitDetail(rows[0], extra.Doc?.Id, extra.Doc?.Number, extra.Notes));
    }
}

internal sealed class GetLendableUnitHistoryValidator : AbstractValidator<GetLendableUnitHistoryQuery>
{
    public GetLendableUnitHistoryValidator() => LendingPaging.Rules(this, q => q.Page, q => q.PageSize); // LR-FIX-1: page ≥ 0
}

/// <summary>ERD §3 «سجل الجهاز»: every event, oldest first (paged, ≤ 200).</summary>
internal sealed class GetLendableUnitHistoryHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendableUnitHistoryQuery, IReadOnlyList<UnitEventItem>>
{
    public async Task<Result<IReadOnlyList<UnitEventItem>>> HandleAsync(GetLendableUnitHistoryQuery q, CancellationToken ct = default)
    {
        bool visible = await db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .AnyAsync(u => u.Id == q.Id && u.Status != LendableUnitStatus.Voided, ct);
        if (!visible)
        {
            return Result.Failure<IReadOnlyList<UnitEventItem>>(LendableUnitErrors.NotFound);
        }

        PagedList<LendableUnitEvent> events = await db.LendableUnitEvents.Where(e => e.UnitId == q.Id)
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id)
            .ToPagedListAsync(q.Page, q.PageSize, ct);
        return Result.Success<IReadOnlyList<UnitEventItem>>(new PagedList<UnitEventItem>([.. events.Select(UnitEventMapping.ToItem)], events.TotalCount));
    }
}

internal static class UnitEventMapping
{
    public static UnitEventItem ToItem(LendableUnitEvent e) => new(
        e.Id, e.OccurredAtUtc, e.EventType.ToString(), LendingLabels.Ar(e.EventType), e.StatusBefore?.ToString(), e.StatusAfter.ToString(),
        e.ConditionBefore?.ToString(), e.ConditionAfter.ToString(), e.WarehouseIdBefore, e.WarehouseId, e.FamilyId, e.BeneficiaryId,
        e.DocumentType, e.DocumentId, e.DocumentNumber, e.Note, e.ByEmployeeId);
}

// INV3 (plan §2b): «تسجيل وحدات موجودة» is removed - an opening balance (OB) with serials creates the units.

internal sealed class SetUnitMaintenanceValidator : AbstractValidator<SetUnitMaintenanceCommand>
{
    public SetUnitMaintenanceValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Note).NotEmpty().WithMessage("الملاحظة مطلوبة.").MaximumLength(500);
    }
}

/// <summary>Inventory.Lending.Manage (plan §5 "Maintenance"): Available ⇄ UnderMaintenance, note required, one event each.</summary>
internal sealed class SetUnitMaintenanceHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetUnitMaintenanceCommand>
{
    public async Task<Result> HandleAsync(SetUnitMaintenanceCommand command, CancellationToken ct = default)
    {
        var unit = await db.LendableUnits.Where(u => u.Id == command.Id && u.Status != LendableUnitStatus.Voided)
            .Select(u => new { u.WarehouseId, u.Status }).FirstOrDefaultAsync(ct);
        if (unit is null)
        {
            return Result.Failure(LendableUnitErrors.NotFound);
        }

        if (unit.WarehouseId is not { } warehouseId)
        {
            return Result.Failure(LendableUnitErrors.NotInWarehouse);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, warehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        (LendableUnitStatus from, LendableUnitStatus to, UnitEventType type) = command.UnderMaintenance
            ? (LendableUnitStatus.Available, LendableUnitStatus.UnderMaintenance, UnitEventType.MaintenanceIn)
            : (LendableUnitStatus.UnderMaintenance, LendableUnitStatus.Available, UnitEventType.MaintenanceOut);
        if (unit.Status != from)
        {
            return Result.Failure(LendableUnitErrors.InvalidTransition);
        }

        Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
            db, command.Id, from, new UnitChange(to),
            new UnitEventContext(type, timeProvider.GetUtcNow().UtcDateTime, Guid.Parse(currentUser.UserId!), command.Note, DocumentType: "Maintenance"),
            ct);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ChangeUnitConditionValidator : AbstractValidator<ChangeUnitConditionCommand>
{
    public ChangeUnitConditionValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Condition).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out _)).WithMessage("الحالة الفنية غير صالحة.");
        RuleFor(c => c.Note).NotEmpty().WithMessage("الملاحظة مطلوبة.").MaximumLength(500);
    }
}

/// <summary>Inventory.Lending.Manage: a unit in a warehouse changes its condition (ERD §3 ConditionChanged). A unit on loan
/// changes condition only through its return.</summary>
internal sealed class ChangeUnitConditionHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ChangeUnitConditionCommand>
{
    public async Task<Result> HandleAsync(ChangeUnitConditionCommand command, CancellationToken ct = default)
    {
        var unit = await db.LendableUnits.Where(u => u.Id == command.Id && u.Status != LendableUnitStatus.Voided)
            .Select(u => new { u.WarehouseId, u.Status }).FirstOrDefaultAsync(ct);
        if (unit is null)
        {
            return Result.Failure(LendableUnitErrors.NotFound);
        }

        if (unit.WarehouseId is not { } warehouseId || unit.Status == LendableUnitStatus.Retired)
        {
            return Result.Failure(LendableUnitErrors.InvalidTransition);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, warehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        EnumInput.TryParseDefined(command.Condition, out UnitCondition condition);
        Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
            db, command.Id, unit.Status, new UnitChange(unit.Status, condition),
            new UnitEventContext(UnitEventType.ConditionChanged, timeProvider.GetUtcNow().UtcDateTime, Guid.Parse(currentUser.UserId!), command.Note),
            ct);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

