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
using CostRow = Kitchen.Domain.Lines.LineOtherCost;
using CostView = Kitchen.Contracts.Production.LineOtherCost;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// PNK (owner, 2026-12-04): «تكاليف أخرى» of a production line, paid from the line's own fund. Adding one enqueues
/// <see cref="KitchenOtherCostRecorded"/> (with the line's <c>FundId</c>) and Finance records a Draft expense with the cost's
/// pre-assigned <c>ExpenseId</c>. What an edit or a remove may do depends on that expense (<see cref="StateOf"/>): a Draft follows
/// the cost, a Pending one is only cancelled, a paid one locks the cost, a rejected / cancelled / reversed one is sent again.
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

    /// <summary>The line, tracked, through the kitchen gate (404).</summary>
    public static async Task<Result<ProductionLine>> LineAsync(KitchenDbContext db, Guid lineId, CancellationToken ct)
    {
        ProductionLine? line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == lineId, ct);
        return line is null ? LineErrors.NotFound : line;
    }

    /// <summary>The cost row locked <c>FOR UPDATE</c>, then read tracked (a live cost of this line only).</summary>
    public static async Task<Result<CostRow>> LockAsync(KitchenDbContext db, Guid lineId, Guid costId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM kit.\"LineOtherCosts\" WHERE \"Id\" = {costId} FOR UPDATE", ct);
        CostRow? cost = await db.LineOtherCosts.FirstOrDefaultAsync(c => c.Id == costId && c.LineId == lineId && c.RemovedAtUtc == null, ct);
        return cost is null ? LineErrors.OtherCostNotFound : cost;
    }

    public static KitchenOtherCostRecorded Recorded(CostRow cost, ProductionLine line, TimeProvider time) =>
        new(Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, Guid.Empty, null, line.Id, line.Number,
            cost.NameAr, cost.Total, OrganizationCalendar.Today(time), cost.Note, line.FundId);

    public static Guid? By(ICurrentUser currentUser) => Guid.TryParse(currentUser.UserId, out Guid e) ? e : null;
}

internal sealed class AddLineOtherCostValidator : OtherCostValidatorBase<AddLineOtherCostCommand>
{
    public AddLineOtherCostValidator()
        : base(c => c.NameAr, c => c.UnitAmount, c => c.Quantity, c => c.Note)
    {
    }
}

internal sealed class UpdateLineOtherCostValidator : OtherCostValidatorBase<UpdateLineOtherCostCommand>
{
    public UpdateLineOtherCostValidator()
        : base(c => c.NameAr, c => c.UnitAmount, c => c.Quantity, c => c.Note)
    {
    }
}

internal sealed class RemoveLineOtherCostValidator : AbstractValidator<RemoveLineOtherCostCommand>
{
    public RemoveLineOtherCostValidator() =>
        RuleFor(c => c.Reason).MaximumLength(450).WithMessage("السبب أطول من 450 حرفًا.");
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
            .MaximumLength(CostRow.NameMaxLength).WithMessage("اسم التكلفة أطول من 120 حرفًا.");
        RuleFor(unitAmount).GreaterThan(0).LessThanOrEqualTo(CostRow.MaxAmount)
            .WithMessage("المبلغ يجب أن يكون أكبر من صفر ولا يتجاوز 10,000,000.")
            .PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
        RuleFor(quantity).GreaterThan(0).LessThanOrEqualTo(1_000_000m)
            .WithMessage("الكمية يجب أن تكون أكبر من صفر ولا تتجاوز 1,000,000.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بثلاث خانات عشرية على الأكثر.");
        Func<T, decimal> amount = unitAmount.Compile();
        Func<T, decimal> qty = quantity.Compile();
        RuleFor(c => c).Must(c => amount(c) * qty(c) <= CostRow.MaxAmount)
            .WithName("Total").WithMessage("الإجمالي لا يتجاوز 10,000,000.");
        RuleFor(note).MaximumLength(CostRow.NoteMaxLength).WithMessage("الملاحظة أطول من 500 حرف.");
    }
}

/// <summary><c>GET /api/kitchen/production-lines/{id}/other-costs</c> (Production.View) - the line's live costs, newest first, each
/// with its payment state; money only with <c>Kitchen.Costing.View</c>.</summary>
internal sealed class GetLineOtherCostsHandler(KitchenDbContext db, IKitchenFundReader fund, ICurrentUser currentUser)
    : IQueryHandler<GetLineOtherCostsQuery, IReadOnlyList<CostView>>
{
    public async Task<Result<IReadOnlyList<CostView>>> HandleAsync(GetLineOtherCostsQuery query, CancellationToken ct = default)
    {
        var line = await db.ProductionLines.AsNoTracking()
            .Where(l => l.Id == query.LineId)
            .Select(l => new { l.Id, l.Number, Name = l.NameAr ?? db.Meals.Where(m => m.Id == l.MealId).Select(m => m.NameAr).FirstOrDefault() })
            .FirstOrDefaultAsync(ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        List<CostRow> rows = await db.LineOtherCosts.AsNoTracking()
            .Where(c => c.LineId == line.Id && c.RemovedAtUtc == null)
            .OrderByDescending(c => c.AtUtc).ThenByDescending(c => c.Id)
            .ToListAsync(ct);

        IReadOnlyList<KitchenCostExpenseRef> expenses = rows.Count == 0 ? [] : await fund.GetCostExpensesAsync([.. rows.Select(r => r.ExpenseId)], ct);
        var byId = expenses.ToDictionary(e => e.Id);
        bool money = currentUser.HasPermission(KitchenPermissions.Costing.View);
        return rows.Select(c =>
        {
            KitchenCostExpenseRef? e = byId.GetValueOrDefault(c.ExpenseId);
            return new CostView(
                c.Id, c.LineId, line.Number, line.Name, c.NameAr,
                money ? c.UnitAmount : null, c.Quantity, money ? c.Total : null, c.Note,
                c.ExpenseId, e?.Number, OtherCostRules.StatusName(e), e?.NeedsReview ?? false, c.ByEmployeeId, c.AtUtc);
        }).ToList();
    }
}

/// <summary><c>POST /api/kitchen/production-lines/{id}/other-costs</c> (Costing.Manage) - adds a cost and asks the line's fund for
/// its Draft expense. Allowed while the line is not cancelled (labour is often known after production); the line needs a fund.</summary>
internal sealed class AddLineOtherCostHandler(KitchenDbContext db, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<AddLineOtherCostCommand, Guid>
{
    public Task<Result<Guid>> HandleAsync(AddLineOtherCostCommand command, CancellationToken ct = default) =>
        KitchenRequestOnce.RunAsync(
            db, currentUser, time, KitchenSteps.LineOtherCost, command.RequestKey, command with { RequestKey = null }, () => SaveAsync(command, ct),
            null, ct);

    private async Task<Result<Guid>> SaveAsync(AddLineOtherCostCommand command, CancellationToken ct)
    {
        Result<ProductionLine> loaded = await OtherCostRules.LineAsync(db, command.LineId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionLine line = loaded.Value!;
        if (line.Status == ProductionLineStatus.Cancelled)
        {
            return LineErrors.OtherCostLineCancelled;
        }

        if (line.FundId is null)
        {
            return LineErrors.OtherCostNoFund;
        }

        Result<CostRow> created = CostRow.Create(
            line.Id, command.NameAr, command.UnitAmount, command.Quantity, command.Note, OtherCostRules.By(currentUser), time.GetUtcNow().UtcDateTime);
        if (created.IsFailure)
        {
            return created.Error;
        }

        CostRow cost = created.Value!;
        db.LineOtherCosts.Add(cost);
        db.Outbox().Enqueue(OtherCostRules.Recorded(cost, line, time));
        await db.SaveChangesAsync(ct);
        return cost.Id;
    }
}

/// <summary><c>PUT /api/kitchen/production-lines/{id}/other-costs/{costId}</c> (Costing.Manage). A Draft expense follows the change;
/// a Pending or paid one refuses it (409); a rejected, cancelled or reversed one is sent again as a new expense.</summary>
internal sealed class UpdateLineOtherCostHandler(
    KitchenDbContext db, IKitchenFundReader fund, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<UpdateLineOtherCostCommand>
{
    public async Task<Result> HandleAsync(UpdateLineOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionLine> loaded = await OtherCostRules.LineAsync(db, command.LineId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionLine line = loaded.Value!;
        Result<CostRow> locked = await OtherCostRules.LockAsync(db, line.Id, command.CostId, ct);
        if (locked.IsFailure)
        {
            return locked.Error;
        }

        if (line.Status == ProductionLineStatus.Cancelled)
        {
            return LineErrors.OtherCostLineCancelled;
        }

        CostRow cost = locked.Value!;
        IReadOnlyList<KitchenCostExpenseRef> expenses = await fund.GetCostExpensesAsync([cost.ExpenseId], ct);
        OtherCostRules.PaymentState state = OtherCostRules.StateOf(expenses.FirstOrDefault());
        switch (state)
        {
            case OtherCostRules.PaymentState.Recording:
                return LineErrors.OtherCostPaymentRecording;
            case OtherCostRules.PaymentState.Pending:
                return LineErrors.OtherCostPaymentPending;
            case OtherCostRules.PaymentState.Paid:
                return LineErrors.OtherCostPaid;
            case OtherCostRules.PaymentState.Dead when line.FundId is null:
                return LineErrors.OtherCostNoFund;
        }

        Result set = cost.Set(command.NameAr, command.UnitAmount, command.Quantity, command.Note, OtherCostRules.By(currentUser), time.GetUtcNow().UtcDateTime);
        if (set.IsFailure)
        {
            return set;
        }

        if (state == OtherCostRules.PaymentState.Draft)
        {
            // No fund: the line's did not change here, and Finance may have moved the Draft to another one.
            db.Outbox().Enqueue(new KitchenOtherCostChanged(
                Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, line.Number, cost.NameAr, cost.Total, cost.Note, FundId: null));
        }
        else
        {
            cost.NewExpense();
            db.Outbox().Enqueue(OtherCostRules.Recorded(cost, line, time));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>DELETE /api/kitchen/production-lines/{id}/other-costs/{costId}</c> (Costing.Manage) - a soft remove (BR-007). A
/// Draft or Pending expense is cancelled with it; a paid one refuses (409); a rejected, cancelled or reversed one needs nothing.</summary>
internal sealed class RemoveLineOtherCostHandler(
    KitchenDbContext db, IKitchenFundReader fund, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<RemoveLineOtherCostCommand>
{
    public async Task<Result> HandleAsync(RemoveLineOtherCostCommand command, CancellationToken ct = default)
    {
        Result<ProductionLine> loaded = await OtherCostRules.LineAsync(db, command.LineId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionLine line = loaded.Value!;
        Result<CostRow> locked = await OtherCostRules.LockAsync(db, line.Id, command.CostId, ct);
        if (locked.IsFailure)
        {
            return locked.Error;
        }

        CostRow cost = locked.Value!;
        IReadOnlyList<KitchenCostExpenseRef> expenses = await fund.GetCostExpensesAsync([cost.ExpenseId], ct);
        OtherCostRules.PaymentState state = OtherCostRules.StateOf(expenses.FirstOrDefault());
        if (state == OtherCostRules.PaymentState.Recording)
        {
            return LineErrors.OtherCostPaymentRecording;
        }

        if (state == OtherCostRules.PaymentState.Paid)
        {
            return LineErrors.OtherCostPaid;
        }

        cost.Remove(OtherCostRules.By(currentUser), time.GetUtcNow().UtcDateTime);
        if (state is OtherCostRules.PaymentState.Draft or OtherCostRules.PaymentState.Pending)
        {
            string? reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
            db.Outbox().Enqueue(new KitchenOtherCostRemoved(Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, line.Number, reason));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>GET /api/kitchen/other-cost-names?search</c> (Production.View) - names used before, most used first.</summary>
internal sealed class GetOtherCostNamesHandler(KitchenDbContext db) : IQueryHandler<GetOtherCostNamesQuery, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(GetOtherCostNamesQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionLine> lines = db.ProductionLines.AsNoTracking();
        IQueryable<CostRow> costs = db.LineOtherCosts.AsNoTracking().Where(c => lines.Any(l => l.Id == c.LineId));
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
