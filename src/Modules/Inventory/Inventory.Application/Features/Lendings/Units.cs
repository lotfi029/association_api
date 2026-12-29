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
#pragma warning disable AMS0002 // narrows units the caller already read through the warehouse scope, by their own loan or request
    public static IQueryable<LendableUnit> Apply(
        InventoryDbContext db, IQueryable<LendableUnit> units, Guid? productId, string? status, string? condition, Guid? warehouseId,
        Guid? supplierId, string? search, string? except = null)
    {
        units = units.Where(u => u.Status != LendableUnitStatus.Voided);
        if (productId is { } p && except != "product")
        {
            // An item with variants takes in the units of its variants (association_docs#235).
            units = units.Where(u => u.ProductId == p || db.Items.Any(i => i.Id == u.ProductId && i.VariantOfId == p));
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
            // #245: a device a family has belongs to the warehouse that lent it, and a lost one that waits to the warehouse of its
            // request - as the dashboard and the scope count them.
            units = units.Where(u => u.WarehouseId == w
                || u.WarehouseId == null && u.Status == LendableUnitStatus.OnLoan && db.LendingItems.Any(i => i.UnitId == u.Id && i.HandedOverAtUtc != null
                    && i.ClosedAtUtc == null && db.Lendings.Any(l => l.Id == i.LendingId && l.WarehouseId == w))
                || u.WarehouseId == null && u.Status == LendableUnitStatus.PendingRetirement && db.RetirementRequestItems.Any(i => i.UnitId == u.Id
                    && db.RetirementRequests.Any(r => r.Id == i.RequestId && r.Status == RetirementStatus.Pending && r.WarehouseId == w)));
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
#pragma warning restore AMS0002
}

/// <summary>Inventory.Lending.View. GET /api/inventory/lendable-units.</summary>
internal sealed class GetLendableUnitsHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, Beneficiaries.Contracts.IFamilyDirectory families)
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

        List<LendableUnitSummary> rows = await UnitHolders.NameAsync(await UnitReads.ToSummariesAsync(db, units, warehouseContext, Documents.StockPrices.Shown(currentUser), ct), currentUser, families, ct);
        return Result.Success<IReadOnlyList<LendableUnitSummary>>(new PagedList<LendableUnitSummary>(rows, total));
    }
}

/// <summary>#245: the names of the families that have the units, and of the members their loans name.</summary>
internal static class UnitHolders
{
    public static async Task<List<LendableUnitSummary>> NameAsync(
        List<LendableUnitSummary> units, ICurrentUser currentUser, Beneficiaries.Contracts.IFamilyDirectory families, CancellationToken ct)
    {
        LendingNames names = await LendingNames.ReadAsync(
            [.. units.Where(u => u.Holder is not null).Select(u => u.Holder!.FamilyId)], [.. units.Select(u => u.Holder?.BeneficiaryId)], currentUser, families, ct);
        return [.. units.Select(u => u.Holder is not { } h ? u : u with
        {
            Holder = h with { FamilyNumber = names.Family(h.FamilyId)?.Number, FamilyNameAr = names.Family(h.FamilyId)?.FullNameAr, MemberNameAr = names.Member(h.BeneficiaryId) },
        })];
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

internal sealed class GetLendableUnitHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, Beneficiaries.Contracts.IFamilyDirectory families)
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

        LendableUnitSummary row = (await UnitHolders.NameAsync(await UnitReads.ToSummariesAsync(db, unit, warehouseContext, Documents.StockPrices.Shown(currentUser), ct), currentUser, families, ct))[0];
        var waits = row.Status == nameof(LendableUnitStatus.PendingRetirement)
            ? await db.RetirementRequests.ApplyWarehouseScope(warehouseContext)
                .Where(r => r.Status == RetirementStatus.Pending && db.RetirementRequestItems.Any(i => i.RequestId == r.Id && i.UnitId == q.Id))
                .Select(r => new { r.Id, r.Number }).FirstOrDefaultAsync(ct)
            : null;
        bool canBeFound = row.Status == nameof(LendableUnitStatus.Retired) && await LostUnits.FoundSourceAsync(db, q.Id, ct) is not null;
        return Result.Success(new LendableUnitDetail(row, extra.Doc?.Id, extra.Doc?.Number, extra.Notes, waits?.Id, waits?.Number, canBeFound));
    }
}

internal sealed class GetLendableUnitHistoryValidator : AbstractValidator<GetLendableUnitHistoryQuery>
{
    public GetLendableUnitHistoryValidator() => LendingPaging.Rules(this, q => q.Page, q => q.PageSize); // LR-FIX-1: page ≥ 0
}

/// <summary>ERD §3 «سجل الجهاز»: every event, oldest first (paged, ≤ 200).</summary>
internal sealed class GetLendableUnitHistoryHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, Beneficiaries.Contracts.IFamilyDirectory families)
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
        LendingNames names = await LendingNames.ReadAsync([.. events.Where(e => e.FamilyId is not null).Select(e => e.FamilyId!.Value)], [], currentUser, families, ct);
        return Result.Success<IReadOnlyList<UnitEventItem>>(new PagedList<UnitEventItem>(
            [.. events.Select(e => UnitEventMapping.ToItem(e) with { FamilyNameAr = e.FamilyId is { } f ? names.Family(f)?.FullNameAr : null })], events.TotalCount));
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
        RuleFor(c => c.Count).InclusiveBetween(1, MaxUnits).WithMessage("عدد الأجهزة من 1 إلى 500.");
        RuleFor(c => c.Condition).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out UnitCondition c) && c != UnitCondition.Damaged)
            .WithMessage("الحالة الفنية غير صالحة.");
        RuleFor(c => c.SerialNumbers).Must((c, s) => s is null || s.Count == 0 || s.Count == c.Count)
            .WithMessage("عدد الأرقام التسلسلية يجب أن يساوي عدد الأجهزة.");
        RuleForEach(c => c.SerialNumbers).Must(s => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= 100)
            .WithMessage("الرقم التسلسلي من 1 إلى 100 حرف.");
        RuleFor(c => c.Notes).MaximumLength(500);
        RuleFor(c => c.UnitValue).GreaterThanOrEqualTo(0).When(c => c.UnitValue is not null).WithMessage("القيمة لا تكون سالبة.");
    }
}

/// <summary>
/// Inventory.Lending.Manage «تسجيل أجهزة» (plan §2b): a thin call over the five documents - creates and submits an OB
/// (Draft → Submitted in this one transaction; the OB handlers are constructed here so they join it) whose one line carries
/// the serials (or auto-numbers). The OB creates the units (Registered events) and writes +Count. A condition other than
/// Good is applied afterwards through the unit writer (ConditionChanged). Returns the new unit ids (shape unchanged).
/// </summary>
internal sealed class RegisterLendableUnitsHandler(
    InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time,
    Suppliers.Contracts.ISupplierDirectory suppliers, Beneficiaries.Contracts.IFamilyDirectory families)
    : ICommandHandler<RegisterLendableUnitsCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(RegisterLendableUnitsCommand command, CancellationToken ct = default)
    {
        Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, command.WarehouseId, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(gate.Error);
        }

        if (!await db.Items.AnyAsync(i => i.Id == command.ProductId && i.IsLendable, ct))
        {
            return Result.Failure<IReadOnlyList<Guid>>(LendableUnitErrors.ProductNotLendable);
        }

        bool serials = command.SerialNumbers is { Count: > 0 };
        var header = new Contracts.Documents.DocumentHeaderInput(
            command.AcquiredOn ?? OrganizationCalendar.Today(time), null, command.WarehouseId, null, null, null, null, null, null, null, null,
            command.Notes ?? "تسجيل أجهزة");
        var input = new Contracts.Documents.DocumentLineInput(
            command.ProductId, null, command.Count, command.UnitValue ?? 0, null, null, null,
            serials ? [.. command.SerialNumbers!.Select(x => x.Trim())] : null, !serials, null, null);
        Result<Contracts.Documents.DocumentCreated> created = await new Documents.CreateDocumentHandler(db, warehouses, user, time, suppliers, families)
            .HandleAsync(new Contracts.Documents.CreateDocumentCommand("OpeningBalance", header, [input]), ct);
        if (created.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(created.Error);
        }

        Result<Contracts.Documents.DocumentCreated> submitted = await new Documents.SubmitDocumentHandler(db, warehouses, user, time, suppliers, families) { AllowOpeningOverHistory = true }
            .HandleAsync(new Contracts.Documents.SubmitDocumentCommand("OpeningBalance", created.Value!.Id), ct);
        if (submitted.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(submitted.Error);
        }

        List<Guid> ids = await db.LendableUnits
            .Where(u => db.StockDocumentItems.Any(l => l.Id == u.SourceDocumentItemId && l.DocumentId == created.Value.Id))
            .OrderBy(u => u.UnitNumber).Select(u => u.Id).ToListAsync(ct);
        EnumInput.TryParseDefined(command.Condition, out UnitCondition condition);
        if (condition != UnitCondition.Good)
        {
            DateTime now = time.GetUtcNow().UtcDateTime;
            var employeeId = Guid.Parse(user.UserId!);
            foreach (Guid id in ids)
            {
                Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
                    db, id, LendableUnitStatus.Available, new UnitChange(LendableUnitStatus.Available, condition),
                    new UnitEventContext(UnitEventType.ConditionChanged, now, employeeId, LendingLabels.Ar(condition), DocumentType: "OpeningBalance",
                        DocumentId: created.Value.Id, DocumentNumber: created.Value.Number),
                    ct);
                if (changed.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<Guid>>(changed.Error);
                }
            }

            await db.SaveChangesAsync(ct);
        }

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

