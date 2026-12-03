using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Contracts.Funds;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KOC (owner, 2026-12-02): «تكاليف أخرى» of a production request. Each cost is paid from the Kitchen fund: adding one enqueues
/// <see cref="KitchenOtherCostRecorded"/> and Finance records a Draft expense with the cost's pre-assigned <c>ExpenseId</c>. What an
/// edit or a remove may do depends on that expense (<see cref="OtherCostRules.StateOf"/>): a Draft follows the cost, a Pending one
/// is only cancelled, a paid one locks the cost, a rejected / cancelled / reversed one is sent again with a new expense.
/// </summary>
internal static class OtherCostRules
{
    public const int NameSuggestions = 20;

    internal enum PaymentState
    {
        Recording,
        Draft,
        Pending,
        Paid,
        Dead,
    }

    public static PaymentState StateOf(KitchenCostExpenseRef? expense) => expense switch
    {
        null => PaymentState.Recording,
        { Reversed: true } => PaymentState.Dead,
        { Status: "Draft" } => PaymentState.Draft,
        { Status: "PendingApproval" } => PaymentState.Pending,
        { Status: "Approved" } => PaymentState.Paid,
        _ => PaymentState.Dead,
    };

    public static string StatusName(KitchenCostExpenseRef? expense) => expense switch
    {
        null => "Recording",
        { Reversed: true } => "Reversed",
        _ => expense.Status,
    };

#pragma warning disable AMS0002 // KOC: the request id comes from a request the caller loaded through ApplyKitchenScope.
    public static async Task<bool> IsCancelledAsync(KitchenDbContext db, Guid requestId, CancellationToken ct)
    {
        List<ProductionLineStatus> statuses = await db.ProductionLines.AsNoTracking().Where(l => l.RequestId == requestId).Select(l => l.Status).ToListAsync(ct);
        return ProductionRules.Derive([.. statuses.Select(s => (s, 0))]) == ProductionRequestStatus.Cancelled;
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // KOC: the request id comes from a request the caller loaded through ApplyKitchenScope.
    /// <summary>A line of this request that is not cancelled, or none (the whole request).</summary>
    public static async Task<Result> CheckLineAsync(KitchenDbContext db, Guid requestId, Guid? lineId, CancellationToken ct)
    {
        if (lineId is not { } id)
        {
            return Result.Success();
        }

        bool ok = await db.ProductionLines.AsNoTracking().AnyAsync(l => l.Id == id && l.RequestId == requestId && l.Status != ProductionLineStatus.Cancelled, ct);
        return ok ? Result.Success() : ProductionRequestErrors.OtherCostLineInvalid;
    }
#pragma warning restore AMS0002

    /// <summary>The cost row locked <c>FOR UPDATE</c>, then read tracked (a live cost of this request only).</summary>
    public static async Task<Result<ProductionRequestOtherCost>> LockAsync(KitchenDbContext db, Guid requestId, Guid costId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM kit.\"ProductionRequestOtherCosts\" WHERE \"Id\" = {costId} FOR UPDATE", ct);
        ProductionRequestOtherCost? cost = await db.ProductionRequestOtherCosts
            .FirstOrDefaultAsync(c => c.Id == costId && c.RequestId == requestId && c.RemovedAtUtc == null, ct);
        return cost is null ? ProductionRequestErrors.OtherCostNotFound : cost;
    }

    public static KitchenOtherCostRecorded Recorded(ProductionRequestOtherCost cost, ProductionRequest request, TimeProvider time) =>
        new(Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, request.KitchenId, request.SeasonId, request.Id, request.Number,
            cost.NameAr, cost.Total, OrganizationCalendar.Today(time), cost.Note);
}

internal sealed class AddRequestOtherCostValidator : OtherCostValidatorBase<AddRequestOtherCostCommand>
{
    public AddRequestOtherCostValidator()
        : base(c => c.NameAr, c => c.UnitAmount, c => c.Quantity, c => c.Note) =>
        // KPW: a new cost belongs to a production line (meal cost = materials + other costs ÷ servings).
        RuleFor(c => c.LineId).NotNull().WithMessage("اختر بند الإنتاج الذي تخصه التكلفة.");
}

internal sealed class UpdateRequestOtherCostValidator : OtherCostValidatorBase<UpdateRequestOtherCostCommand>
{
    public UpdateRequestOtherCostValidator()
        : base(c => c.NameAr, c => c.UnitAmount, c => c.Quantity, c => c.Note)
    {
    }
}

internal abstract class OtherCostValidatorBase<T> : AbstractValidator<T>
{
    protected OtherCostValidatorBase(
        System.Linq.Expressions.Expression<Func<T, string>> name,
        System.Linq.Expressions.Expression<Func<T, decimal>> unitAmount,
        System.Linq.Expressions.Expression<Func<T, decimal>> quantity,
        System.Linq.Expressions.Expression<Func<T, string?>> note)
    {
        RuleFor(name).NotEmpty().WithMessage("اكتب اسم التكلفة.")
            .MaximumLength(ProductionRequestOtherCost.NameMaxLength).WithMessage("اسم التكلفة أطول من 120 حرفًا.");
        RuleFor(unitAmount).GreaterThan(0).LessThanOrEqualTo(ProductionRequestOtherCost.MaxAmount)
            .WithMessage("المبلغ يجب أن يكون أكبر من صفر ولا يتجاوز 10,000,000.")
            .PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
        RuleFor(quantity).GreaterThan(0).LessThanOrEqualTo(1_000_000m)
            .WithMessage("الكمية يجب أن تكون أكبر من صفر ولا تتجاوز 1,000,000.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بثلاث خانات عشرية على الأكثر.");
        Func<T, decimal> amount = unitAmount.Compile();
        Func<T, decimal> qty = quantity.Compile();
        RuleFor(c => c).Must(c => amount(c) * qty(c) <= ProductionRequestOtherCost.MaxAmount)
            .WithName("Total").WithMessage("الإجمالي لا يتجاوز 10,000,000.");
        RuleFor(note).MaximumLength(ProductionRequestOtherCost.NoteMaxLength).WithMessage("الملاحظة أطول من 500 حرف.");
    }
}

/// <summary>KOC: <c>GET /api/kitchen/production-requests/{id}/other-costs</c> (Production.View) - the live costs, newest first, with
/// each one's payment state read from the Kitchen fund; money only with <c>Kitchen.Costing.View</c>.</summary>
internal sealed class GetRequestOtherCostsHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader fund, ICurrentUser currentUser)
    : IQueryHandler<GetRequestOtherCostsQuery, IReadOnlyList<RequestOtherCost>>
{
    public async Task<Result<IReadOnlyList<RequestOtherCost>>> HandleAsync(GetRequestOtherCostsQuery query, CancellationToken ct = default)
    {
        bool exists = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AnyAsync(r => r.Id == query.RequestId, ct);
        if (!exists)
        {
            return ProductionRequestErrors.NotFound;
        }

        var rows = await (
            from c in db.ProductionRequestOtherCosts.AsNoTracking()
            where c.RequestId == query.RequestId && c.RemovedAtUtc == null
            join l in db.ProductionLines.AsNoTracking() on c.LineId equals (Guid?)l.Id into lj
            from l in lj.DefaultIfEmpty()
            join m in db.Meals.AsNoTracking() on l.MealId equals m.Id into mj
            from m in mj.DefaultIfEmpty()
            orderby c.AtUtc descending, c.Id descending
            select new { Cost = c, LineNumber = l == null ? null : l.Number, LineName = l == null ? null : (l.NameAr ?? m.NameAr) })
            .ToListAsync(ct);

        IReadOnlyList<KitchenCostExpenseRef> expenses = rows.Count == 0 ? [] : await fund.GetCostExpensesAsync([.. rows.Select(r => r.Cost.ExpenseId)], ct);
        var byId = expenses.ToDictionary(e => e.Id);
        bool money = currentUser.HasPermission(KitchenPermissions.Costing.View);
        return rows.Select(r =>
        {
            KitchenCostExpenseRef? e = byId.GetValueOrDefault(r.Cost.ExpenseId);
            return new RequestOtherCost(
                r.Cost.Id, r.Cost.LineId, r.LineNumber, r.LineName, r.Cost.NameAr,
                money ? r.Cost.UnitAmount : null, r.Cost.Quantity, money ? r.Cost.Total : null, r.Cost.Note,
                r.Cost.ExpenseId, e?.Number, OtherCostRules.StatusName(e), e?.NeedsReview ?? false, r.Cost.ByEmployeeId, r.Cost.AtUtc);
        }).ToList();
    }
}

/// <summary>KOC: <c>POST /api/kitchen/production-requests/{id}/other-costs</c> (Costing.Manage) - adds a cost and asks the Kitchen
/// fund for its Draft expense. Allowed while the request is not cancelled, also after production (labour is often known later).</summary>
internal sealed class AddRequestOtherCostHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<AddRequestOtherCostCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddRequestOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionRequest> loaded = await RequestPriceRules.LoadAsync(db, kitchenContext, command.RequestId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionRequest request = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        if (await OtherCostRules.IsCancelledAsync(db, request.Id, ct))
        {
            return ProductionRequestErrors.OtherCostRequestCancelled;
        }

        Result line = await OtherCostRules.CheckLineAsync(db, request.Id, command.LineId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        Guid? by = Guid.TryParse(currentUser.UserId, out Guid e) ? e : null;
        Result<ProductionRequestOtherCost> created = ProductionRequestOtherCost.Create(
            request.Id, command.LineId, command.NameAr, command.UnitAmount, command.Quantity, command.Note, by, time.GetUtcNow().UtcDateTime);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProductionRequestOtherCost cost = created.Value!;
        db.ProductionRequestOtherCosts.Add(cost);
        db.Outbox().Enqueue(OtherCostRules.Recorded(cost, request, time));
        await db.SaveChangesAsync(ct);
        return cost.Id;
    }
}

/// <summary>KOC: <c>PUT /api/kitchen/production-requests/{id}/other-costs/{costId}</c> (Costing.Manage). A Draft expense follows the
/// change; a Pending or paid one refuses it (409); a rejected, cancelled or reversed one is sent again as a new expense.</summary>
internal sealed class UpdateRequestOtherCostHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader fund, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<UpdateRequestOtherCostCommand>
{
    public async Task<Result> HandleAsync(UpdateRequestOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionRequest> loaded = await RequestPriceRules.LoadAsync(db, kitchenContext, command.RequestId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionRequest request = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result<ProductionRequestOtherCost> locked = await OtherCostRules.LockAsync(db, request.Id, command.CostId, ct);
        if (locked.IsFailure)
        {
            return locked.Error;
        }

        if (await OtherCostRules.IsCancelledAsync(db, request.Id, ct))
        {
            return ProductionRequestErrors.OtherCostRequestCancelled;
        }

        Result line = await OtherCostRules.CheckLineAsync(db, request.Id, command.LineId, ct);
        if (line.IsFailure)
        {
            return line;
        }

        ProductionRequestOtherCost cost = locked.Value!;
        IReadOnlyList<KitchenCostExpenseRef> expenses = await fund.GetCostExpensesAsync([cost.ExpenseId], ct);
        OtherCostRules.PaymentState state = OtherCostRules.StateOf(expenses.FirstOrDefault());
        switch (state)
        {
            case OtherCostRules.PaymentState.Recording:
                return ProductionRequestErrors.OtherCostPaymentRecording;
            case OtherCostRules.PaymentState.Pending:
                return ProductionRequestErrors.OtherCostPaymentPending;
            case OtherCostRules.PaymentState.Paid:
                return ProductionRequestErrors.OtherCostPaid;
        }

        Guid? by = Guid.TryParse(currentUser.UserId, out Guid e) ? e : null;
        Result set = cost.Set(command.LineId, command.NameAr, command.UnitAmount, command.Quantity, command.Note, by, time.GetUtcNow().UtcDateTime);
        if (set.IsFailure)
        {
            return set;
        }

        if (state == OtherCostRules.PaymentState.Draft)
        {
            db.Outbox().Enqueue(new KitchenOtherCostChanged(
                Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, request.Number, cost.NameAr, cost.Total, cost.Note));
        }
        else
        {
            cost.NewExpense();
            db.Outbox().Enqueue(OtherCostRules.Recorded(cost, request, time));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KOC: <c>DELETE /api/kitchen/production-requests/{id}/other-costs/{costId}</c> (Costing.Manage) - a soft remove (BR-007).
/// A Draft or Pending expense is cancelled with it; a paid one refuses (409); a rejected, cancelled or reversed one needs nothing.</summary>
internal sealed class RemoveRequestOtherCostHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader fund, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<RemoveRequestOtherCostCommand>
{
    public async Task<Result> HandleAsync(RemoveRequestOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionRequest> loaded = await RequestPriceRules.LoadAsync(db, kitchenContext, command.RequestId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionRequest request = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result<ProductionRequestOtherCost> locked = await OtherCostRules.LockAsync(db, request.Id, command.CostId, ct);
        if (locked.IsFailure)
        {
            return locked.Error;
        }

        ProductionRequestOtherCost cost = locked.Value!;
        IReadOnlyList<KitchenCostExpenseRef> expenses = await fund.GetCostExpensesAsync([cost.ExpenseId], ct);
        OtherCostRules.PaymentState state = OtherCostRules.StateOf(expenses.FirstOrDefault());
        if (state == OtherCostRules.PaymentState.Recording)
        {
            return ProductionRequestErrors.OtherCostPaymentRecording;
        }

        if (state == OtherCostRules.PaymentState.Paid)
        {
            return ProductionRequestErrors.OtherCostPaid;
        }

        Guid? by = Guid.TryParse(currentUser.UserId, out Guid e) ? e : null;
        cost.Remove(by, time.GetUtcNow().UtcDateTime);
        if (state is OtherCostRules.PaymentState.Draft or OtherCostRules.PaymentState.Pending)
        {
            string? reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
            db.Outbox().Enqueue(new KitchenOtherCostRemoved(Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, request.Number, reason));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RemoveRequestOtherCostValidator : AbstractValidator<RemoveRequestOtherCostCommand>
{
    public RemoveRequestOtherCostValidator() =>
        RuleFor(c => c.Reason).MaximumLength(450).WithMessage("السبب أطول من 450 حرفًا.");
}

/// <summary>KOC: <c>GET /api/kitchen/other-cost-names?kitchenId&amp;search</c> (Production.View) - names used before in the caller's
/// kitchens, most used first, for the name box's suggestions.</summary>
internal sealed class GetOtherCostNamesHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetOtherCostNamesQuery, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(GetOtherCostNamesQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionRequest> requests = db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking();
        if (query.KitchenId is { } kitchenId)
        {
            requests = requests.Where(r => r.KitchenId == kitchenId);
        }

        IQueryable<ProductionRequestOtherCost> costs = db.ProductionRequestOtherCosts.AsNoTracking()
            .Where(c => requests.Any(r => r.Id == c.RequestId));
        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            costs = costs.Where(c => EF.Functions.ILike(c.NameAr, pattern, LikePattern.EscapeChar));
        }

        List<string> names = await costs.GroupBy(c => c.NameAr)
            .Select(g => new { Name = g.Key, Uses = g.Count() })
            .OrderByDescending(g => g.Uses).ThenBy(g => g.Name)
            .Take(OtherCostRules.NameSuggestions)
            .Select(g => g.Name)
            .ToListAsync(ct);
        return names;
    }
}
