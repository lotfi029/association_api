using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

internal sealed class NewProductionLineValidator : AbstractValidator<NewProductionLine>
{
    public NewProductionLineValidator()
    {
        RuleFor(l => l.MealId).NotEmpty().WithMessage("اختر الوجبة.");
        RuleFor(l => l.Servings).InclusiveBetween(1, ProductionRules.MaxServings).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(l => l.NameAr).MaximumLength(ProductionLine.NameMaxLength).WithMessage("اسم البند طويل جدًا (120 حرفًا على الأكثر).");
    }
}

internal sealed class CreateProductionRequestValidator : AbstractValidator<CreateProductionRequestCommand>
{
    public CreateProductionRequestValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty().WithMessage("اختر المطبخ.");
        RuleFor(c => c.NameAr).MaximumLength(ProductionRequest.NameMaxLength).WithMessage("اسم الطلب طويل جدًا (120 حرفًا على الأكثر).");
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c).Must(c => c.PeriodFrom is null || c.PeriodTo is null || c.PeriodTo >= c.PeriodFrom)
            .WithMessage("نهاية فترة الإنتاج يجب أن تكون في يوم بدايتها أو بعده.");
        RuleFor(c => c.Lines).Must(l => l is null || l.Count <= 100).WithMessage("حد أقصى 100 بند في الطلب.");
        RuleForEach(c => c.Lines).SetValidator(new NewProductionLineValidator());
    }
}

/// <summary>PQ-1/PQ-2/PQ-8: a request (kitchen required, season defaulting to the kitchen's Active one) with its Draft lines.</summary>
internal sealed class CreateProductionRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateProductionRequestCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProductionRequestCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result<Guid> season = await SeasonGuard.ResolveAsync(db, command.KitchenId, command.SeasonId, ct);
        if (season.IsFailure)
        {
            return season.Error;
        }

        if (!await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return MealErrors.SponsorNotFound;
        }

        Guid? employee = ProductionRules.Employee(currentUser);
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly requestedOn = command.RequestedOn ?? OrganizationCalendar.Today(time);
        string nameAr = string.IsNullOrWhiteSpace(command.NameAr)
            ? await RequestNames.DefaultAsync(db, command.KitchenId, requestedOn, command.PeriodFrom, command.PeriodTo, ct)
            : command.NameAr;
        Result<ProductionRequest> request = ProductionRequest.Create(
            await DocumentNumbering.NextAsync(db, "kpq_number_seq", "KPQ", 6, ct), nameAr, command.KitchenId, season.Value, command.SponsorSupplierId,
            requestedOn, command.PeriodFrom, command.PeriodTo, command.ResponsibleEmployeeId, command.Notes, employee);
        if (request.IsFailure)
        {
            return request.Error;
        }

        db.ProductionRequests.Add(request.Value!);
        foreach (NewProductionLine input in command.Lines ?? [])
        {
            Result<ProductionLine> line = await ProductionRules.NewLineAsync(db, kitchenContext, suppliers, request.Value!, input, employee, now, ct);
            if (line.IsFailure)
            {
                return line.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        return request.Value!.Id;
    }
}

internal sealed class UpdateProductionRequestValidator : AbstractValidator<UpdateProductionRequestCommand>
{
    public UpdateProductionRequestValidator()
    {
        RuleFor(c => c.NameAr).MaximumLength(ProductionRequest.NameMaxLength).WithMessage("اسم الطلب طويل جدًا (120 حرفًا على الأكثر).");
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c).Must(c => c.PeriodFrom is null || c.PeriodTo is null || c.PeriodTo >= c.PeriodFrom)
            .WithMessage("نهاية فترة الإنتاج يجب أن تكون في يوم بدايتها أو بعده.");
    }
}

internal sealed class UpdateProductionRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : ICommandHandler<UpdateProductionRequestCommand>
{
    public async Task<Result> HandleAsync(UpdateProductionRequestCommand command, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (!await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return MealErrors.SponsorNotFound;
        }

        if (command.NameAr is not null)
        {
            Result renamed = request.Rename(command.NameAr);
            if (renamed.IsFailure)
            {
                return renamed;
            }
        }

        Result updated = request.Update(command.SponsorSupplierId, command.RequestedOn, command.PeriodFrom, command.PeriodTo, command.ResponsibleEmployeeId, command.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AddProductionLineValidator : AbstractValidator<AddProductionLineCommand>
{
    public AddProductionLineValidator() => RuleFor(c => c.Line).NotNull().SetValidator(new NewProductionLineValidator());
}

internal sealed class AddProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<AddProductionLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == command.RequestId, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        if (!await db.Seasons.AnyAsync(s => s.Id == request.SeasonId && (s.Status == SeasonStatus.Planned || s.Status == SeasonStatus.Active), ct))
        {
            return ProductionRequestErrors.SeasonNotActive;
        }

        Result<ProductionLine> line = await ProductionRules.NewLineAsync(
            db, kitchenContext, suppliers, request, command.Line, ProductionRules.Employee(currentUser), time.GetUtcNow().UtcDateTime, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        await db.SaveChangesAsync(ct);
        return line.Value!.Id;
    }
}

internal sealed class UpdateProductionLineValidator : AbstractValidator<UpdateProductionLineCommand>
{
    public UpdateProductionLineValidator() =>
        RuleFor(c => c.Servings).InclusiveBetween(1, ProductionRules.MaxServings).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
}

/// <summary>A Draft line: servings, date and recipe version.</summary>
internal sealed class UpdateProductionLineHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<UpdateProductionLineCommand>
{
    public async Task<Result> HandleAsync(UpdateProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result<Guid> recipe = await ProductionRules.RecipeAsync(db, line.MealId, command.RecipeVersionId ?? line.RecipeVersionId, ct);
        if (recipe.IsFailure)
        {
            return recipe.Error;
        }

        Result updated = line.UpdateDraft(command.Servings, command.PlannedDate, recipe.Value);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>PQ-3: change (or clear) the operational plan link until the first confirmed run; the new plan starts when the line is
/// approved.</summary>
internal sealed class SetLinePlanHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<SetLinePlanCommand>
{
    public async Task<Result> HandleAsync(SetLinePlanCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result plan = await ProductionRules.PlanLinkAsync(db, kitchenContext, command.OperationalPlanId, line.MealId, line.SeasonId, ct);
        if (plan.IsFailure)
        {
            return plan;
        }

        Result set = line.SetOperationalPlan(command.OperationalPlanId);
        if (set.IsFailure)
        {
            return set;
        }

        if (line.IsApproved && command.OperationalPlanId is { } planId)
        {
            Domain.Planning.OperationalPlan? op = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(p => p.Id == planId, ct);
            if (op is { Status: OperationalPlanStatus.Approved })
            {
                op.MarkInProgress();
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>PQ-12 (D2): the line's sponsor (any time - its runs, batches and distributions follow it).</summary>
internal sealed class SetLineSponsorHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : ICommandHandler<SetLineSponsorCommand>
{
    public async Task<Result> HandleAsync(SetLineSponsorCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (!await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return MealErrors.SponsorNotFound;
        }

        line.SetSponsor(command.SponsorSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RenameProductionLineValidator : AbstractValidator<RenameProductionLineCommand>
{
    public RenameProductionLineValidator() =>
        RuleFor(c => c.NameAr).MaximumLength(ProductionLine.NameMaxLength).WithMessage("اسم البند طويل جدًا (120 حرفًا على الأكثر).");
}

/// <summary>A line's own name (any status; empty = the meal's name is shown).</summary>
internal sealed class RenameProductionLineHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<RenameProductionLineCommand>
{
    public async Task<Result> HandleAsync(RenameProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result renamed = line.Rename(command.NameAr);
        if (renamed.IsFailure)
        {
            return renamed;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------------------------------------------------------- reads

internal sealed class GetProductionLineNamesValidator : AbstractValidator<GetProductionLineNamesQuery>
{
    public GetProductionLineNamesValidator() => RuleFor(q => q.Ids).Must(i => i.Count <= 150).WithMessage("حد أقصى 150 معرّفًا.");
}

internal sealed class GetProductionLineNamesHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionLineNamesQuery, IReadOnlyList<ProductionLineName>>
{
    public async Task<Result<IReadOnlyList<ProductionLineName>>> HandleAsync(GetProductionLineNamesQuery query, CancellationToken ct = default)
    {
        List<Guid> ids = [.. query.Ids.Distinct()];
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => ids.Contains(l.Id))
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId, l.RequestId }).ToListAsync(ct);
        List<Guid> meals = [.. lines.Select(l => l.MealId).Distinct()];
        List<Guid> requests = [.. lines.Select(l => l.RequestId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => meals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        Dictionary<Guid, string> requestNames = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => requests.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.NameAr, ct);
        return lines.OrderBy(l => l.Number, StringComparer.Ordinal)
            .Select(l => new ProductionLineName(l.Id, l.Number, l.NameAr ?? mealNames.GetValueOrDefault(l.MealId), l.RequestId, requestNames.GetValueOrDefault(l.RequestId)))
            .ToList();
    }
}

internal sealed class GetProductionRequestsValidator : AbstractValidator<GetProductionRequestsQuery>
{
    public GetProductionRequestsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out ProductionRequestStatus _)).WithMessage("حالة الطلب غير صالحة.");
        RuleFor(q => q.Search).MaximumLength(120);
    }
}

internal sealed class GetProductionRequestsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionRequestsQuery, IReadOnlyList<ProductionRequestSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionRequestSummary>>> HandleAsync(GetProductionRequestsQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionRequest> requests = db.ProductionRequests.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            requests = requests.Where(r => r.KitchenId == k);
        }

        if (query.SeasonId is { } s)
        {
            requests = requests.Where(r => r.SeasonId == s);
        }

        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            requests = requests.Where(r => EF.Functions.ILike(r.NameAr, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(r.Number, pattern, LikePattern.EscapeChar));
        }

        List<ProductionRequestSummary> rows = await RequestReads.SummariesAsync(db, kitchenContext, requests, ct);
        if (EnumInput.TryParseDefined(query.Status, out ProductionRequestStatus status))
        {
            rows = [.. rows.Where(r => r.Status == status.ToString())];
        }

        return rows;
    }
}

internal sealed class GetProductionLinesValidator : AbstractValidator<GetProductionLinesQuery>
{
    public GetProductionLinesValidator()
    {
        RuleFor(q => q.Status).Must(s => LineFilters.TryStatuses(s, out _)).WithMessage("حالة البند غير صالحة.");
        RuleFor(q => q.To).GreaterThanOrEqualTo(q => q.From).When(q => q.From is not null && q.To is not null).WithMessage("تاريخ النهاية قبل البداية.");
        RuleFor(q => q.Search).MaximumLength(100);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>K-R0: the lines list's filters, one place - the list and its facets read the same WHERE (the RD2 rule).</summary>
internal static class LineFilters
{
    public static bool TryStatuses(string? value, out List<ProductionLineStatus> statuses)
    {
        statuses = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!EnumInput.TryParseDefined(part, out ProductionLineStatus s))
            {
                return false;
            }

            statuses.Add(s);
        }

        return true;
    }

    public static IQueryable<ProductionLine> Apply(
        KitchenDbContext db, IKitchenContext kitchenContext, GetProductionLinesQuery query, bool withStatus)
    {
        IQueryable<ProductionLine> lines = db.ProductionLines.ApplyKitchenScope(kitchenContext);
        (Guid? k, Guid? s, Guid? m, Guid? p, DateOnly? from, DateOnly? to) = (query.KitchenId, query.SeasonId, query.MealId, query.OperationalPlanId, query.From, query.To);
        lines = lines.Where(l => (k == null || l.KitchenId == k) && (s == null || l.SeasonId == s) && (m == null || l.MealId == m)
            && (p == null || l.OperationalPlanId == p) && (from == null || l.PlannedDate >= from) && (to == null || l.PlannedDate <= to));
        if (withStatus && TryStatuses(query.Status, out List<ProductionLineStatus> statuses) && statuses.Count > 0)
        {
            lines = lines.Where(l => statuses.Contains(l.Status));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            string pattern = LikePattern.Contains(term)!;
            IQueryable<Guid> meals = db.Meals.Where(m => EF.Functions.ILike(m.NameAr, pattern, LikePattern.EscapeChar)).Select(m => m.Id);
            IQueryable<Guid> requests = db.ProductionRequests.Where(r => EF.Functions.ILike(r.NameAr, pattern, LikePattern.EscapeChar)).Select(r => r.Id);
            lines = lines.Where(l => EF.Functions.ILike(l.Number, pattern, LikePattern.EscapeChar) || meals.Contains(l.MealId)
                || l.NameAr != null && EF.Functions.ILike(l.NameAr, pattern, LikePattern.EscapeChar) || requests.Contains(l.RequestId));
        }

        return lines;
    }
}

/// <summary>KW2: the lines list for the «بنود الإنتاج» page - one scoped query, then the shared name lookups. With a page
/// (K-R0) it answers that page; without one, the newest 500 (X-Total-Count says how many match).</summary>
internal sealed class GetProductionLinesHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetProductionLinesQuery, IReadOnlyList<ProductionLineSummary>>
{
    private const int Max = 500;

    public async Task<Result<IReadOnlyList<ProductionLineSummary>>> HandleAsync(GetProductionLinesQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionLine> lines = LineFilters.Apply(db, kitchenContext, query, withStatus: true);
        int total = await lines.CountAsync(ct);
        IQueryable<ProductionLine> ordered = lines.OrderByDescending(l => l.PlannedDate).ThenByDescending(l => l.Number).ThenBy(l => l.Id);
        List<Guid> ids = query.Page is { } page
            ? await ordered.Skip(page * (query.PageSize ?? OptionalPaging.DefaultPageSize)).Take(query.PageSize ?? OptionalPaging.DefaultPageSize).Select(l => l.Id).ToListAsync(ct)
            : await ordered.Take(Max).Select(l => l.Id).ToListAsync(ct);
        List<ProductionLineSummary> rows = await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => ids.Contains(l.Id)), ct);
        bool money = CostVisibility.Visible(currentUser);
        return new PagedList<ProductionLineSummary>(
            [.. rows.OrderByDescending(l => l.PlannedDate).ThenByDescending(l => l.Number, StringComparer.Ordinal).ThenBy(l => l.Id).Select(l => CostVisibility.Redact(l, money))], total);
    }
}

/// <summary>K-R0: the status counts of the lines list (every filter but the status).</summary>
internal sealed class GetProductionLineFacetsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionLineFacetsQuery, ProductionLineFacets>
{
    public async Task<Result<ProductionLineFacets>> HandleAsync(GetProductionLineFacetsQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionLine> lines = LineFilters.Apply(db, kitchenContext, query.Filter, withStatus: false);
        var counts = await lines.GroupBy(l => l.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        IReadOnlyDictionary<string, int> status = counts.ToDictionary(c => c.Key.ToString(), c => c.Count);
        return new ProductionLineFacets(counts.Sum(c => c.Count), new Dictionary<string, IReadOnlyDictionary<string, int>> { ["status"] = status });
    }
}

/// <summary>A request created without a name is named after its kitchen and period («مطبخ X — 01/12 إلى 07/12»).</summary>
internal static class RequestNames
{
    public static async Task<string> DefaultAsync(KitchenDbContext db, Guid kitchenId, DateOnly requestedOn, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        string kitchen = await db.Kitchens.AsNoTracking().Where(k => k.Id == kitchenId).Select(k => k.NameAr).FirstOrDefaultAsync(ct) ?? "طلب إنتاج";
        DateOnly start = from ?? requestedOn;
        string period = to is { } end && end != start ? $"{start:dd/MM} إلى {end:dd/MM}" : start.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        string name = $"{kitchen} — {period}";
        return name.Length <= ProductionRequest.NameMaxLength ? name : name[..ProductionRequest.NameMaxLength];
    }
}

internal static class RequestReads
{
    public static async Task<List<ProductionRequestSummary>> SummariesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IQueryable<ProductionRequest> requests, CancellationToken ct)
    {
        List<ProductionRequest> rows = await requests.AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id).ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(r => r.Id)];
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => ids.Contains(l.RequestId))
            .Select(l => new { l.RequestId, l.Status, l.RunCount, l.PlannedServings, l.ProducedServings }).ToListAsync(ct);
        List<Guid> kitchens = [.. rows.Select(r => r.KitchenId).Distinct()];
        List<Guid> seasons = [.. rows.Select(r => r.SeasonId).Distinct()];
        Dictionary<Guid, string> kitchenNames = await db.Kitchens.AsNoTracking().Where(k => kitchens.Contains(k.Id)).ToDictionaryAsync(k => k.Id, k => k.NameAr, ct);
        Dictionary<Guid, string> seasonNames = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(s => seasons.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.NameAr, ct);
        return [.. rows.Select(r =>
        {
            var own = lines.Where(l => l.RequestId == r.Id && l.Status != ProductionLineStatus.Cancelled).ToList();
            var all = lines.Where(l => l.RequestId == r.Id).Select(l => (l.Status, l.RunCount)).ToList();
            return new ProductionRequestSummary(
                r.Id, r.Number, r.KitchenId, kitchenNames.GetValueOrDefault(r.KitchenId), r.SeasonId, seasonNames.GetValueOrDefault(r.SeasonId), r.SponsorSupplierId,
                r.RequestedOn, r.PeriodFrom, r.PeriodTo, ProductionRules.Derive(all).ToString(), all.Count, own.Sum(l => l.PlannedServings),
                own.Sum(l => l.ProducedServings), r.CreatedAtUtc, r.NameAr);
        })];
    }
}

internal sealed class GetProductionRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser) : IQueryHandler<GetProductionRequestQuery, ProductionRequestDetail>
{
    public async Task<Result<ProductionRequestDetail>> HandleAsync(GetProductionRequestQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionRequest> one = db.ProductionRequests.ApplyKitchenScope(kitchenContext).Where(r => r.Id == query.Id);
        List<ProductionRequestSummary> rows = await RequestReads.SummariesAsync(db, kitchenContext, one, ct);
        if (rows.Count == 0)
        {
            return ProductionRequestErrors.NotFound;
        }

        var extra = await one.AsNoTracking().Select(r => new { r.ResponsibleEmployeeId, r.Notes }).FirstAsync(ct);
        List<ProductionLineSummary> lines = await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.RequestId == query.Id), ct);
        bool cost = CostVisibility.Visible(currentUser);
        return new ProductionRequestDetail(rows[0], extra.ResponsibleEmployeeId, extra.Notes, [.. lines.Select(l => CostVisibility.Redact(l, cost))]);
    }
}

/// <summary>A line with its ingredients' §12.3 balance, its material requests, movements and status history.</summary>
internal sealed class GetProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser)
    : IQueryHandler<GetProductionLineQuery, ProductionLineDetail>
{
    public async Task<Result<ProductionLineDetail>> HandleAsync(GetProductionLineQuery query, CancellationToken ct = default)
    {
        List<ProductionLineSummary> rows = await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.Id == query.Id), ct);
        if (rows.Count == 0)
        {
            return LineErrors.NotFound;
        }

        ProductionLineSummary line = rows[0];
        var head = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => l.Id == query.Id)
            .Join(db.ProductionRequests, l => l.RequestId, r => r.Id, (l, r) => new { r.Number, l.KitchenId, l.SeasonId }).FirstAsync(ct);
        List<ProductionLineIngredient> ingredients = await LineMaterials.IngredientsAsync(db, [query.Id], ct);
        var balances = (await LineMaterials.BalancesAsync(db, [query.Id], ct)).ToDictionary(b => b.ItemId);
        var pending = (await LineMaterials.PendingAsync(db, stock, purchaseOrders, [query.Id], ct)).ToDictionary(p => p.ItemId);
        List<Guid> itemIds = [.. ingredients.Select(i => i.ItemId).Union(balances.Keys).Distinct()];
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);

        List<LineIngredientItem> items = [.. ingredients.OrderBy(i => i.IsExtra).ThenBy(i => names.GetValueOrDefault(i.ItemId), StringComparer.Ordinal).Select(i =>
        {
            LineItemBalance b = balances.GetValueOrDefault(i.ItemId) ?? new LineItemBalance(query.Id, i.ItemId, 0, 0, 0, 0, 0, 0, 0);
            LinePending? p = pending.GetValueOrDefault(i.ItemId);
            return new LineIngredientItem(
                i.ItemId, names.GetValueOrDefault(i.ItemId), i.PlannedPerServing, i.PlannedTotal, i.IsExtra, i.ExtraId, i.ChargeToOverhead, b.Received, b.FromShared,
                b.Returned, b.Consumed, b.Wasted, b.Released, b.ReceiptCancelled, b.Retained, (p?.TransferPending ?? 0) + (p?.PurchasePending ?? 0));
        })];

        List<LineMovementItem> movements = await db.LineMaterialMovements.AsNoTracking().Where(m => m.LineId == query.Id).OrderBy(m => m.AtUtc).ThenBy(m => m.Id)
            .Select(m => new LineMovementItem(m.Id, m.ItemId, m.Kind.ToString(), m.Qty, m.Value, m.InvDocumentId, m.InvDocumentNumber, m.SourceType, m.SourceId, m.AtUtc))
            .ToListAsync(ct);
        List<ProductionLineStatusHistory> history = await db.ProductionLineStatusHistory.AsNoTracking().Where(h => h.LineId == query.Id)
            .OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);
        IReadOnlyList<MaterialRequestSummary> requests = await MaterialRequestReads.SummariesAsync(
            db, kitchenContext, stock, purchaseOrders, db.MaterialRequests.ApplyKitchenScope(kitchenContext).Where(r => r.LineId == query.Id), ct);
        bool cost = CostVisibility.Visible(currentUser);
        return new ProductionLineDetail(
            CostVisibility.Redact(line, cost), head.Number, head.KitchenId, head.SeasonId, items, requests, [.. movements.Select(m => CostVisibility.Redact(m, cost))],
            [.. history.Select(h => new LineStatusItem(h.FromStatus?.ToString(), h.ToStatus.ToString(), h.Note, h.EmployeeId, h.AtUtc))]);
    }
}

/// <summary>PQ-3: the meal's open operational plans in the season; those whose period covers the date first.</summary>
internal sealed class GetPlanSuggestionsHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetPlanSuggestionsQuery, IReadOnlyList<PlanSuggestion>>
{
    public async Task<Result<IReadOnlyList<PlanSuggestion>>> HandleAsync(GetPlanSuggestionsQuery query, CancellationToken ct = default)
    {
        var plans = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(p => p.SeasonId == query.SeasonId && p.MealId == query.MealId
                && (p.Status == OperationalPlanStatus.Draft || p.Status == OperationalPlanStatus.Approved || p.Status == OperationalPlanStatus.InProgress))
            .Select(p => new { p.Id, p.Number, p.NameAr, p.FromDate, p.ToDate, p.Status })
            .ToListAsync(ct);
        return plans.Select(p => new PlanSuggestion(p.Id, p.Number, p.NameAr, p.FromDate, p.ToDate, p.Status.ToString(), p.FromDate <= query.Date && query.Date <= p.ToDate))
            .OrderByDescending(p => p.CoversDate).ThenBy(p => p.FromDate).ThenBy(p => p.Number).ToList();
    }
}
