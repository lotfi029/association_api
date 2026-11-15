using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Csv;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

/// <summary>KV2-K5: shared rules of the planning writes.</summary>
internal static class PlanningRules
{
    public const int MaxQty = 10_000_000;

    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;

    /// <summary>A season in scope (404) whose kitchen is writable (404 / 409 inactive) and still open for planning
    /// (Planned or Active; a Closed or Cancelled season's plans are final - 409).</summary>
    public static async Task<Result<Season>> OpenSeasonAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid seasonId, CancellationToken ct)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == seasonId, ct);
        if (season is null)
        {
            return SeasonErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        return season.Status is SeasonStatus.Planned or SeasonStatus.Active ? season : OperationalPlanErrors.SeasonClosed;
    }

    /// <summary>A Closed or Cancelled season freezes its plans.</summary>
    public static async Task<Result> SeasonStillOpenAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid seasonId, CancellationToken ct) =>
        await db.Seasons.ApplyKitchenScope(kitchenContext).AnyAsync(s => s.Id == seasonId && (s.Status == SeasonStatus.Planned || s.Status == SeasonStatus.Active), ct)
            ? Result.Success()
            : OperationalPlanErrors.SeasonClosed;

    public static async Task<Result<Meal>> ActiveMealAsync(KitchenDbContext db, Guid mealId, CancellationToken ct)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == mealId, ct);
        return meal is null ? MealErrors.NotFound : meal.IsActive ? meal : LineErrors.MealInactive;
    }
}

// ---------------------------------------------------------------- reads

internal sealed class GetSeasonPlanningHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetSeasonPlanningQuery, SeasonPlanning>
{
    public async Task<Result<SeasonPlanning>> HandleAsync(GetSeasonPlanningQuery query, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.SeasonId, ct);
        if (season is null)
        {
            return SeasonErrors.NotFound;
        }

        IReadOnlyList<MealPlanRow> rows = await new PlanningReader(db, kitchenContext)
            .MealPlansAsync(db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).Where(m => m.SeasonId == season.Id), ct);
        List<MealPlanRow> ordered = [.. rows.OrderBy(r => r.MealPlan.MealNameAr, StringComparer.Ordinal).ThenBy(r => r.MealPlan.Id)];
        return new SeasonPlanning(season.Id, season.Status.ToString(), Totals([.. ordered.Select(r => r.MealPlan.Figures)]), ordered);
    }

    /// <summary>The season's §8 totals from its meal plans' figures - the planning view and the season report (K10) share it.</summary>
    public static SeasonPlanTotals Totals(IReadOnlyList<MealPlanFigures> f)
    {
        int? target = f.Count > 0 && f.All(x => x.Target is not null) ? f.Sum(x => x.Target!.Value) : f.Any(x => x.Target is not null) ? f.Sum(x => x.Target ?? 0) : null;
        return new SeasonPlanTotals(target, f.Sum(x => x.PlannedTotal), f.Sum(x => x.Actual), f.Sum(x => x.Unplanned), f.Sum(x => x.Open), f.Sum(x => x.Missed), f.Sum(x => x.Committed));
    }
}

internal sealed class GetMealPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetMealPlanQuery, MealPlanRow>
{
    public async Task<Result<MealPlanRow>> HandleAsync(GetMealPlanQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<MealPlanRow> rows = await new PlanningReader(db, kitchenContext)
            .MealPlansAsync(db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).Where(m => m.Id == query.Id), ct);
        return rows.Count == 0 ? MealPlanErrors.NotFound : rows[0];
    }
}

internal sealed class GetMealPlanHistoryHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetMealPlanHistoryQuery, IReadOnlyList<PlanHistoryItem>>
{
    public async Task<Result<IReadOnlyList<PlanHistoryItem>>> HandleAsync(GetMealPlanHistoryQuery query, CancellationToken ct = default)
    {
        if (!await db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).AnyAsync(m => m.Id == query.Id, ct))
        {
            return MealPlanErrors.NotFound;
        }

        return await db.SeasonMealPlanHistory.AsNoTracking().Where(h => h.MealPlanId == query.Id).OrderBy(h => h.AtUtc).ThenBy(h => h.Id)
            .Select(h => new PlanHistoryItem(h.AtUtc, h.EmployeeId, h.Action, null, null, h.OldTarget, h.NewTarget, h.Reason))
            .ToListAsync(ct);
    }
}

internal sealed class GetOperationalPlansValidator : AbstractValidator<GetOperationalPlansQuery>
{
    public GetOperationalPlansValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out OperationalPlanStatus _)).WithMessage("حالة الخطة غير صالحة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.To >= q.From).WithMessage("نهاية الفترة يجب أن تكون بعد بدايتها.");
    }
}

internal sealed class GetOperationalPlansHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetOperationalPlansQuery, IReadOnlyList<OperationalPlanSummary>>
{
    public async Task<Result<IReadOnlyList<OperationalPlanSummary>>> HandleAsync(GetOperationalPlansQuery query, CancellationToken ct = default)
    {
        IQueryable<OperationalPlan> plans = db.OperationalPlans.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            plans = plans.Where(p => p.KitchenId == k);
        }

        if (query.SeasonId is { } s)
        {
            plans = plans.Where(p => p.SeasonId == s);
        }

        if (query.MealId is { } m)
        {
            plans = plans.Where(p => p.MealId == m);
        }

        if (EnumInput.TryParseDefined(query.Status, out OperationalPlanStatus status))
        {
            plans = plans.Where(p => p.Status == status);
        }

        if (query.From is { } from)
        {
            plans = plans.Where(p => p.ToDate >= from);
        }

        if (query.To is { } to)
        {
            plans = plans.Where(p => p.FromDate <= to);
        }

        IReadOnlyList<OperationalPlanDetail> rows = await new PlanningReader(db, kitchenContext)
            .PlansAsync(plans.OrderBy(p => p.FromDate).ThenBy(p => p.Number), withLines: false, ct);
        return rows.Select(r => r.Plan).ToList();
    }
}

internal sealed class GetOperationalPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetOperationalPlanQuery, OperationalPlanDetail>
{
    public async Task<Result<OperationalPlanDetail>> HandleAsync(GetOperationalPlanQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<OperationalPlanDetail> rows = await new PlanningReader(db, kitchenContext)
            .PlansAsync(db.OperationalPlans.ApplyKitchenScope(kitchenContext).Where(p => p.Id == query.Id), withLines: true, ct);
        return rows.Count == 0 ? OperationalPlanErrors.NotFound : rows[0];
    }
}

internal sealed class GetOperationalPlanHistoryHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetOperationalPlanHistoryQuery, IReadOnlyList<PlanHistoryItem>>
{
    public async Task<Result<IReadOnlyList<PlanHistoryItem>>> HandleAsync(GetOperationalPlanHistoryQuery query, CancellationToken ct = default)
    {
        if (!await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AnyAsync(p => p.Id == query.Id, ct))
        {
            return OperationalPlanErrors.NotFound;
        }

        List<OperationalPlanHistory> rows = await db.OperationalPlanHistory.AsNoTracking().Where(h => h.PlanId == query.Id)
            .OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);
        return rows.Select(h => new PlanHistoryItem(h.AtUtc, h.EmployeeId, "Status", h.FromStatus?.ToString(), h.ToStatus.ToString(), null, null, h.Note)).ToList();
    }
}

internal sealed class GetScheduleValidator : AbstractValidator<GetScheduleQuery>
{
    public GetScheduleValidator() =>
        RuleFor(q => q).Must(q => q.To >= q.From && q.To.DayNumber - q.From.DayNumber <= 366).WithMessage("فترة الجدول غير صالحة (حتى سنة).");
}

/// <summary>OP-10 / RP-11: lines by date across meals.</summary>
internal sealed class GetScheduleHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetScheduleQuery, IReadOnlyList<ScheduleItem>>
{
    public async Task<Result<IReadOnlyList<ScheduleItem>>> HandleAsync(GetScheduleQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionLine> lines = db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.PlannedDate >= query.From && l.PlannedDate <= query.To);
        if (query.KitchenId is { } k)
        {
            lines = lines.Where(l => l.KitchenId == k);
        }

        if (query.SeasonId is { } s)
        {
            lines = lines.Where(l => l.SeasonId == s);
        }

        var rows = await (
                from l in lines
                join r in db.ProductionRequests on l.RequestId equals r.Id
                join m in db.Meals on l.MealId equals m.Id
                join p in db.OperationalPlans on l.OperationalPlanId equals p.Id into pj
                from p in pj.DefaultIfEmpty()
                orderby l.PlannedDate, m.NameAr, l.Number
                select new { l.Id, l.Number, l.RequestId, RequestNumber = r.Number, l.PlannedDate, l.MealId, m.NameAr, l.PlannedServings, l.ProducedServings, l.Status, l.OperationalPlanId, PlanNumber = p == null ? null : p.Number })
            .AsNoTracking().ToListAsync(ct);
        return rows.Select(x => new ScheduleItem(
            x.Id, x.Number, x.RequestId, x.RequestNumber, x.PlannedDate, x.MealId, x.NameAr, x.PlannedServings, x.ProducedServings, x.Status.ToString(),
            x.OperationalPlanId, x.PlanNumber)).ToList();
    }
}

// ---------------------------------------------------------------- meal plans

internal sealed class CreateMealPlanValidator : AbstractValidator<CreateMealPlanCommand>
{
    public CreateMealPlanValidator()
    {
        RuleFor(c => c.SeasonId).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.Target).InclusiveBetween(1, PlanningRules.MaxQty).When(c => c.Target is not null).WithMessage("المستهدف يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>MP-1/MP-2 by hand (with a target). Unique per season + meal (409 <c>MealPlan.Exists</c>).</summary>
internal sealed class CreateMealPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateMealPlanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealPlanCommand command, CancellationToken ct = default)
    {
        Result<Season> season = await PlanningRules.OpenSeasonAsync(db, kitchenContext, command.SeasonId, ct);
        if (season.IsFailure)
        {
            return season.Error;
        }

        Result<Meal> meal = await PlanningRules.ActiveMealAsync(db, command.MealId, ct);
        if (meal.IsFailure)
        {
            return meal.Error;
        }

        if (await db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).AnyAsync(m => m.SeasonId == command.SeasonId && m.MealId == command.MealId, ct))
        {
            return MealPlanErrors.Exists;
        }

        Result<SeasonMealPlan> created = MealPlans.New(db, season.Value!, command.MealId, command.Target, isAuto: false, command.Notes,
            PlanningRules.Employee(currentUser), time.GetUtcNow().UtcDateTime);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class SetMealPlanTargetValidator : AbstractValidator<SetMealPlanTargetCommand>
{
    public SetMealPlanTargetValidator()
    {
        RuleFor(c => c.Target).InclusiveBetween(1, PlanningRules.MaxQty).When(c => c.Target is not null).WithMessage("المستهدف يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب تغيير المستهدف مطلوب.").MaximumLength(500);
    }
}

/// <summary>MP-3 (D3): any value, even below the actual or the committed quantity - the read shows it as over target.</summary>
internal sealed class SetMealPlanTargetHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<SetMealPlanTargetCommand>
{
    public async Task<Result> HandleAsync(SetMealPlanTargetCommand command, CancellationToken ct = default)
    {
        SeasonMealPlan? mp = await db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(m => m.Id == command.Id, ct);
        if (mp is null)
        {
            return MealPlanErrors.NotFound;
        }

        Result open = await PlanningRules.OpenSeasonAsync(db, kitchenContext, mp.SeasonId, ct);
        if (open.IsFailure)
        {
            return open;
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            return MealPlanErrors.ReasonRequired;
        }

        int? old = mp.Target;
        Result set = mp.SetTarget(command.Target, null);
        if (set.IsFailure)
        {
            return set;
        }

        db.SeasonMealPlanHistory.Add(SeasonMealPlanHistory.Record(
            mp.Id, "TargetChanged", old, command.Target, command.Reason.Trim(), PlanningRules.Employee(currentUser), time.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------------------------------------------------------- operational plans

internal sealed class CreateOperationalPlanValidator : AbstractValidator<CreateOperationalPlanCommand>
{
    public CreateOperationalPlanValidator()
    {
        RuleFor(c => c.SeasonId).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الخطة مطلوب.").MaximumLength(200);
        RuleFor(c => c.PlannedQty).InclusiveBetween(1, PlanningRules.MaxQty).WithMessage("الكمية المخططة يجب أن تكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c).Must(c => c.ToDate >= c.FromDate).WithMessage("تاريخ نهاية الخطة يجب أن يكون في يوم بدايتها أو بعده.");
        RuleFor(c => c.Description).MaximumLength(1000);
    }
}

/// <summary>OP-1: under the meal's meal plan, created automatically when missing (MP-2).</summary>
internal sealed class CreateOperationalPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CreateOperationalPlanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateOperationalPlanCommand command, CancellationToken ct = default)
    {
        Result<Season> season = await PlanningRules.OpenSeasonAsync(db, kitchenContext, command.SeasonId, ct);
        if (season.IsFailure)
        {
            return season.Error;
        }

        // The write handler names its kitchen gate itself (AMS0002 per method; OpenSeasonAsync already passed it).
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.Value!.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result<Meal> meal = await PlanningRules.ActiveMealAsync(db, command.MealId, ct);
        if (meal.IsFailure)
        {
            return meal.Error;
        }

        Guid? employee = PlanningRules.Employee(currentUser);
        DateTime now = time.GetUtcNow().UtcDateTime;
        Result<SeasonMealPlan> mp = await MealPlans.EnsureAsync(db, season.Value!, command.MealId, employee, now, ct);
        if (mp.IsFailure)
        {
            return mp.Error;
        }

        string number = await DocumentNumbering.NextAsync(db, "kop_number_seq", "KOP", 6, ct);
        Result<OperationalPlan> plan = OperationalPlan.Create(
            number, season.Value!.KitchenId, season.Value.Id, mp.Value!.Id, command.MealId, command.NameAr, command.PlannedQty, command.FromDate, command.ToDate,
            command.Description);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        db.OperationalPlans.Add(plan.Value!);
        db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Value!.Id, null, plan.Value.Status, null, employee, now));
        await db.SaveChangesAsync(ct);
        return plan.Value.Id;
    }
}

internal sealed class UpdateOperationalPlanValidator : AbstractValidator<UpdateOperationalPlanCommand>
{
    public UpdateOperationalPlanValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الخطة مطلوب.").MaximumLength(200);
        RuleFor(c => c.PlannedQty).InclusiveBetween(1, PlanningRules.MaxQty).WithMessage("الكمية المخططة يجب أن تكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c).Must(c => c.ToDate >= c.FromDate).WithMessage("تاريخ نهاية الخطة يجب أن يكون في يوم بدايتها أو بعده.");
        RuleFor(c => c.Description).MaximumLength(1000);
    }
}

/// <summary>Loads an operational plan for a write: in scope (404), its kitchen writable, its season still open (409).</summary>
internal static class PlanLoad
{
    public static async Task<Result<OperationalPlan>> ForWriteAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid id, CancellationToken ct)
    {
        OperationalPlan? plan = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (plan is null)
        {
            return OperationalPlanErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result open = await PlanningRules.SeasonStillOpenAsync(db, kitchenContext, plan.SeasonId, ct);
        return open.IsFailure ? open.Error : plan;
    }
}

/// <summary>OP-6.</summary>
internal sealed class UpdateOperationalPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<UpdateOperationalPlanCommand>
{
    public async Task<Result> HandleAsync(UpdateOperationalPlanCommand command, CancellationToken ct = default)
    {
        Result<OperationalPlan> loaded = await PlanLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        OperationalPlan plan = loaded.Value!;
        Result updated = plan.Update(command.NameAr, command.PlannedQty, command.FromDate, command.ToDate, command.Description);
        if (updated.IsFailure)
        {
            return updated;
        }

        db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(
            plan.Id, plan.Status, plan.Status, $"عُدّلت: {plan.PlannedQty} حصة، {CsvFormat.Date(plan.FromDate)} - {CsvFormat.Date(plan.ToDate)}",
            PlanningRules.Employee(currentUser), time.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>OP-3: Draft → Approved; a plan whose linked lines already produced goes straight on to InProgress.</summary>
internal sealed class ApproveOperationalPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<ApproveOperationalPlanCommand>
{
    public async Task<Result> HandleAsync(ApproveOperationalPlanCommand command, CancellationToken ct = default)
    {
        Result<OperationalPlan> loaded = await PlanLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        OperationalPlan plan = loaded.Value!;
        Result approved = plan.Approve();
        if (approved.IsFailure)
        {
            return approved;
        }

        Guid? employee = PlanningRules.Employee(currentUser);
        DateTime now = time.GetUtcNow().UtcDateTime;
        db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Id, OperationalPlanStatus.Draft, plan.Status, null, employee, now));
        if (await db.ProductionLines.ApplyKitchenScope(kitchenContext).AnyAsync(l => l.OperationalPlanId == plan.Id && l.ApprovedAtUtc != null, ct))
        {
            plan.MarkInProgress();
            db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Id, OperationalPlanStatus.Approved, plan.Status, null, employee, now));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelOperationalPlanValidator : AbstractValidator<CancelOperationalPlanCommand>
{
    public CancelOperationalPlanValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب إلغاء الخطة مطلوب.").MaximumLength(500);
}

/// <summary>OP-8: by hand, with a reason; what was produced stays, the rest is missed.</summary>
internal sealed class CancelOperationalPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<CancelOperationalPlanCommand>
{
    public async Task<Result> HandleAsync(CancelOperationalPlanCommand command, CancellationToken ct = default)
    {
        Result<OperationalPlan> loaded = await PlanLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        OperationalPlan plan = loaded.Value!;
        // KV2-RV (25): a run confirm or delete re-evaluates the plan under the readiness lock - the cancel reads the produced
        // quantity under the same lock, so a run landing meanwhile is never left out of the plan's missed figure.
        await KitchenReadinessLock.AcquireAsync(db, plan.KitchenId, ct);
        await db.Entry(plan).ReloadAsync(ct);
        OperationalPlanStatus from = plan.Status;
        int actual = (await PlanEvaluator.ActualAsync(db, [plan.Id], ct)).GetValueOrDefault(plan.Id);
        Result cancelled = plan.Cancel(command.Reason, actual, OrganizationCalendar.Today(time));
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(
            plan.Id, from, plan.Status, command.Reason.Trim(), PlanningRules.Employee(currentUser), time.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetMissedReasonValidator : AbstractValidator<SetMissedReasonCommand>
{
    public SetMissedReasonValidator()
    {
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined(r, out MissedReason _)).WithMessage("سبب الفائت غير صالح.");
        RuleFor(c => c.Text).MaximumLength(500);
    }
}

/// <summary>§8.3: the optional reason category + text on a Closed or Cancelled plan.</summary>
internal sealed class SetMissedReasonHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<SetMissedReasonCommand>
{
    public async Task<Result> HandleAsync(SetMissedReasonCommand command, CancellationToken ct = default)
    {
        Result<OperationalPlan> loaded = await PlanLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded;
        }

        OperationalPlan plan = loaded.Value!;
        EnumInput.TryParseDefined(command.Reason, out MissedReason reason);
        Result set = plan.SetMissedReason(reason, command.Text);
        if (set.IsFailure)
        {
            return set;
        }

        db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(
            plan.Id, plan.Status, plan.Status, $"سبب الفائت: {KitchenLabels.Missed(reason.ToString())}{(plan.MissedReasonText is null ? string.Empty : " - " + plan.MissedReasonText)}",
            PlanningRules.Employee(currentUser), time.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------------------------------------------------------- D7 (Development-only route)

/// <summary>D7: the plan-end evaluation as of a date - the daily job's own logic, driven by the Development-only route.</summary>
internal sealed class RunPlanEndHandler(KitchenDbContext db, TimeProvider time) : ICommandHandler<RunPlanEndCommand, int>
{
    public async Task<Result<int>> HandleAsync(RunPlanEndCommand command, CancellationToken ct = default) =>
        await PlanEvaluator.EndDueAsync(db, command.AsOf, seasonId: null, force: false, time.GetUtcNow().UtcDateTime, ct);
}
