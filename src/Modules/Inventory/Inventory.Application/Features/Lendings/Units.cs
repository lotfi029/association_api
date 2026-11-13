using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Products;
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
                || db.Products.Any(pr => pr.Id == u.ProductId && EF.Functions.ILike(pr.NameAr, pattern, LikePattern.EscapeChar)));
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
        // INV2-S4 (P1): SourceReceiptId keeps its name and carries the receipt entry's id (SourceEntryId, S5 backfills old rows).
        var extra = await unit.Select(u => new { SourceReceiptId = u.SourceEntryId ?? u.SourceReceiptId, u.Notes }).FirstOrDefaultAsync(ct);
        if (extra is null)
        {
            return Result.Failure<LendableUnitDetail>(LendableUnitErrors.NotFound);
        }

        List<LendableUnitSummary> rows = await UnitReads.ToSummariesAsync(db, unit, warehouseContext, ct);
        return Result.Success(new LendableUnitDetail(rows[0], extra.SourceReceiptId, extra.Notes));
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

internal sealed class RegisterLendableUnitsValidator : AbstractValidator<RegisterLendableUnitsCommand>
{
    public const int MaxUnits = 500;

    public RegisterLendableUnitsValidator()
    {
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.BatchId).NotEmpty();
        RuleFor(c => c.Count).InclusiveBetween(1, MaxUnits).WithMessage("عدد الوحدات من 1 إلى 500.");
        RuleFor(c => c.Condition).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out UnitCondition c) && c != UnitCondition.Damaged)
            .WithMessage("الحالة الفنية غير صالحة.");
        RuleFor(c => c.SerialNumbers).Must((c, s) => s is null || s.Count == 0 || s.Count == c.Count)
            .WithMessage("عدد الأرقام التسلسلية يجب أن يساوي عدد الوحدات.");
        // RVF: each serial 1..100 characters (the column) - a longer one was a 500.
        RuleForEach(c => c.SerialNumbers).Must(s => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= 100)
            .WithMessage("الرقم التسلسلي من 1 إلى 100 حرف.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>
/// Inventory.Lending.Manage «تسجيل وحدات من الرصيد الحالي» (plan §5 "Register"): <c>Count</c> ≤ on-hand − units already
/// registered in this warehouse/batch (409 <c>LendableUnit.ExceedsUnregisteredStock</c>). The stock row is locked first
/// (<c>FOR UPDATE</c>) so two concurrent registrations can't both pass. No stock moves - the units describe stock already
/// counted. The batch's donor follows each unit. Allowed whether or not the product's flag is on yet (D-L10).
/// </summary>
internal sealed class RegisterLendableUnitsHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RegisterLendableUnitsCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(RegisterLendableUnitsCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(active.Error);
        }

        if (await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure<IReadOnlyList<Guid>>(LendingErrors.NotMainWarehouse);
        }

        // LR-FIX-1: the product row FOR SHARE - the «قابل للإعارة» toggle takes it FOR UPDATE, so the two never count the
        // same gap twice. Then the stock row FOR UPDATE (two registrations of one batch serialise on it).
        if ((await LendableStockGap.LockProductAsync(db, command.ProductId, exclusive: false, ct)).Count == 0)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ProductErrors.NotFound);
        }

        var batch = await db.ProductBatches.Where(b => b.Id == command.BatchId && b.ProductId == command.ProductId)
            .Select(b => new { b.Id, b.SupplierId, b.UnitValue }).FirstOrDefaultAsync(ct);
        if (batch is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(BatchErrors.NotFound);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly acquiredOn = command.AcquiredOn ?? today;
        if (acquiredOn > today)
        {
            return Result.Failure<IReadOnlyList<Guid>>(LendableUnitErrors.InvalidAcquiredOn);
        }

        List<decimal> locked = await db.Database.SqlQuery<decimal>($"""
            SELECT "Quantity" AS "Value" FROM inv."Stock"
            WHERE "ProductId" = {command.ProductId} AND "WarehouseId" = {command.WarehouseId} AND "BatchId" = {command.BatchId}
            FOR UPDATE
            """).ToListAsync(ct);
        decimal onHand = locked.Count == 0 ? 0 : locked[0];
        int registered = await UnitReads.CountedInStock(db.LendableUnits.ApplyWarehouseScope(db, warehouseContext))
            .CountAsync(u => u.ProductId == command.ProductId && u.WarehouseId == command.WarehouseId && u.BatchId == command.BatchId, ct);
        if (command.Count > onHand - registered)
        {
            return Result.Failure<IReadOnlyList<Guid>>(LendableUnitErrors.ExceedsUnregisteredStock with
            {
                Extensions = new Dictionary<string, object?> { ["unregistered"] = Math.Max(0, onHand - registered) },
            });
        }

        EnumInput.TryParseDefined(command.Condition, out UnitCondition condition);
        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<Guid> ids = [];
        for (int i = 0; i < command.Count; i++)
        {
            string number = await LendableUnitWriter.NextUnitNumberAsync(db, ct);
            string? serial = command.SerialNumbers is { Count: > 0 } s ? s[i] : null;
            Result<LendableUnit> unit = LendableUnit.Create(
                number, command.ProductId, batch.Id, batch.SupplierId, command.WarehouseId, serial, condition, acquiredOn, batch.UnitValue, null, command.Notes);
            if (unit.IsFailure)
            {
                return Result.Failure<IReadOnlyList<Guid>>(unit.Error);
            }

            Result<LendableUnit> added = await LendableUnitWriter.CreateAsync(
                db, unit.Value!, new UnitEventContext(UnitEventType.Registered, now, employeeId, command.Notes), ct);
            if (added.IsFailure)
            {
                return Result.Failure<IReadOnlyList<Guid>>(added.Error);
            }

            ids.Add(added.Value!.Id);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>(ids);
    }
}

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

/// <summary>
/// Inventory.Products.Update - the «قابل للإعارة» toggle (D5, D-L10). On: every (warehouse, batch) must hold exactly as many
/// registered units as stock; with <c>RegisterExisting</c> the missing units are registered (condition Good) in the same
/// transaction, else 409 <c>Product.LendableUnitsMismatch</c> with the gap. More units than stock is always 409. Off: no unit
/// that is not Retired / Voided may exist (409 <c>Product.HasLendableUnits</c>). LR-FIX-1: the product row is locked
/// FOR UPDATE first; turning on is refused while an open document holds the product (409 <c>Product.LendableOpenDocuments</c>,
/// Args = the numbers) - confirming it later would move a lendable product's stock without its units.
/// </summary>
internal sealed class SetProductLendableHandler(
    InventoryDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetProductLendableCommand, ProductLendableResult>
{
    public async Task<Result<ProductLendableResult>> HandleAsync(SetProductLendableCommand command, CancellationToken ct = default)
    {
        if ((await LendableStockGap.LockProductAsync(db, command.ProductId, exclusive: true, ct)).Count == 0)
        {
            return Result.Failure<ProductLendableResult>(ProductErrors.NotFound);
        }

        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<ProductLendableResult>(ProductErrors.NotFound);
        }

        if (command.IsLendable && !product.IsLendable)
        {
            List<string> open = await LendableStockGap.OpenDocumentsAsync(db, product.Id, ct);
            if (open.Count > 0)
            {
                return Result.Failure<ProductLendableResult>(ProductErrors.LendableOpenDocuments(open));
            }
        }

        int registeredNow = 0;
        if (!command.IsLendable && product.IsLendable && await LendableStockGap.HasLiveUnitsAsync(db, product.Id, ct))
        {
            return Result.Failure<ProductLendableResult>(ProductErrors.HasLendableUnits);
        }

        if (command.IsLendable && !product.IsLendable)
        {
            List<LendableStockGap.Gap> gaps = await LendableStockGap.ForProductAsync(db, product.Id, ct);
            int missing = (int)gaps.Sum(g => Math.Max(0, g.Stock - g.Units));
            bool fractional = gaps.Any(g => g.Stock != Math.Truncate(g.Stock));
            bool tooMany = gaps.Any(g => g.Units > g.Stock);
            if (fractional || tooMany || missing > 0 && !command.RegisterExisting)
            {
                return Result.Failure<ProductLendableResult>(ProductErrors.LendableUnitsMismatch with
                {
                    Extensions = new Dictionary<string, object?>
                    {
                        ["gap"] = gaps.Where(g => g.Stock != g.Units)
                            .Select(g => new { warehouseId = g.WarehouseId, batchId = g.BatchId, stock = g.Stock, units = g.Units }).ToList(),
                    },
                });
            }

            // RVF: lending is main-warehouse only (D11) and a kitchen store never moves a lendable product (D12) - units made
            // there would be stranded. And the same 500-unit ceiling the register route has.
            Guid[] gapWarehouses = [.. gaps.Where(g => g.Stock > g.Units).Select(g => g.WarehouseId).Distinct()];
            if (await db.Warehouses.AnyAsync(w => gapWarehouses.Contains(w.Id) && w.KitchenId != null, ct))
            {
                return Result.Failure<ProductLendableResult>(ProductErrors.LendableKitchenStoreStock);
            }

            if (gaps.Where(g => g.Stock > g.Units).Sum(g => g.Stock - g.Units) > RegisterLendableUnitsValidator.MaxUnits)
            {
                return Result.Failure<ProductLendableResult>(ProductErrors.LendableTooManyUnits);
            }

            var employeeId = Guid.Parse(currentUser.UserId!);
            DateTime now = timeProvider.GetUtcNow().UtcDateTime;
            DateOnly today = OrganizationCalendar.Today(timeProvider);
            foreach (LendableStockGap.Gap gap in gaps.Where(g => g.Stock > g.Units))
            {
                for (int i = 0; i < (int)(gap.Stock - gap.Units); i++)
                {
                    string number = await LendableUnitWriter.NextUnitNumberAsync(db, ct);
                    LendableUnit unit = LendableUnit.Create(
                        number, product.Id, gap.BatchId, gap.SupplierId, gap.WarehouseId, null, UnitCondition.Good, today, gap.UnitValue, null, null).ValueOrThrow();
                    Result<LendableUnit> added = await LendableUnitWriter.CreateAsync(
                        db, unit, new UnitEventContext(UnitEventType.Registered, now, employeeId, "تسجيل عند تفعيل «قابل للإعارة»"), ct);
                    if (added.IsFailure)
                    {
                        return Result.Failure<ProductLendableResult>(added.Error);
                    }

                    registeredNow++;
                }
            }
        }

        Result set = product.SetLendable(command.IsLendable, command.DefaultLoanDays);
        if (set.IsFailure)
        {
            return set.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new ProductLendableResult(product.IsLendable, registeredNow));
    }
}
