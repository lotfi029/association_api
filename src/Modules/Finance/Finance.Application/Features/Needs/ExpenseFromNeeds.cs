using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Results;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Needs;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Needs;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Needs;

/// <summary>NWF N3: the bulk cap (bar: at most 200 needs per call, 400 above it) and distinct ids - Inventory's rules.</summary>
internal sealed class ExpenseFromNeedsValidator : AbstractValidator<ExpenseFromNeedsCommand>
{
    public const int MaxNeeds = 200;

    public ExpenseFromNeedsValidator()
    {
        RuleFor(c => c.NeedIds).NotEmpty().WithMessage("اختر احتياجًا واحدًا على الأقل.");
        RuleFor(c => c.NeedIds).Must(l => l is null || l.Count <= MaxNeeds).WithMessage("مئتا احتياج على الأكثر في الطلب الواحد.");
        RuleFor(c => c.NeedIds).Must(l => l is null || l.Distinct().Count() == l.Count).WithMessage("الاحتياجات مكررة في الطلب.");
        RuleFor(c => c.NeedIds).Must(l => l is null || l.All(id => id != Guid.Empty)).WithMessage("معرّف احتياج غير صالح.");
    }
}

/// <summary>
/// NWF N3 (04, D23/D24): POST /api/finance/expenses/from-needs - «تنفيذ» of money needs. The orchestration is Inventory's
/// (<c>NeedPress</c>), copied because a module never calls another's application code: the route permission
/// (Finance.Transactions.Create) is the endpoint's; the caller must also read needs (Inventory.Beneficiaries.View, or Needs.ViewMoney for money needs only; else 403). The
/// needs are read through <see cref="INeedDirectory"/> (health-sensitive ones only with Members.Health); one the caller can't
/// see is refused as Need.NotFound with no number. One unit per (family, account, expense category), each in its own DI
/// scope and transaction, so a refused unit leaves the others made. This handler writes nothing.
/// <para>Every unit pays from the needs' fund (<see cref="NeedsFund"/>). When the units would post, they are planned first, and a fund that
/// lacks money for their total is asked about once (409 <c>Finance.FundShort</c>) before the first of them; each payment then takes its own
/// part (association_docs#157).</para>
/// </summary>
internal sealed class ExpenseFromNeedsHandler(
    IServiceScopeFactory scopes, INeedDirectory directory, ICurrentUser user, FinanceDbContext db, IFundContext fundContext)
    : ICommandHandler<ExpenseFromNeedsCommand, NeedExpenseResult>
{
    public async Task<Result<NeedExpenseResult>> HandleAsync(ExpenseFromNeedsCommand command, CancellationToken ct = default)
    {
        bool all = user.HasPermission(BeneficiariesPermissions.Beneficiaries.View);
        if (!all && !user.HasPermission(BeneficiariesPermissions.Needs.ViewMoney))
        {
            return Result.Failure<NeedExpenseResult>(NeedExpenseErrors.BeneficiariesViewRequired);
        }

        IReadOnlyList<NeedRef> visible = [.. (await directory.GetAsync(command.NeedIds, NeedExpenseUnitHandler.CanSeeHealth(user), ct))
            .Select(n => NeedExpenseUnitHandler.Chosen(command.Accounts, n))];
        if (!all)
        {
            visible = [.. visible.Where(n => n.Kind == NeedKindNames.Finance)]; // a stock need is "not found", with no number
        }

        // A need with no account or category still gets a unit (Guid.Empty), so the unit's checks answer it (Incomplete).
        List<NeedExpenseUnitCommand> units = [.. visible
            .GroupBy(n => (n.FamilyId, Account: n.AccountId ?? Guid.Empty, Category: n.ExpenseCategoryId ?? Guid.Empty))
            .OrderBy(g => g.Key.FamilyId).ThenBy(g => g.Key.Account).ThenBy(g => g.Key.Category)
            .Select(g => new NeedExpenseUnitCommand(g.Key.FamilyId, g.Key.Account, g.Key.Category, [.. g.Select(n => n.Id)], command.Accounts))];
        FundConsentBudget consent = new(command.Consent);
        bool posts = user.HasPermission(FinancePermissions.Transactions.Submit);
        NeedExpenseResult? plan = command.Preview || posts ? await RunAsync(command, visible, units, new NeedExpensePreview(), consent, ct) : null;
        var fund = Result.Success();
        if (posts && plan!.Planned!.Sum(p => p.Amount) is > 0 and decimal total)
        {
            fund = await FundCover.CheckTotalAsync(db, fundContext, await ModuleFund.IdAsync(db, FundModule.Needs, ct), total, consent, ct);
        }

        if (command.Preview)
        {
            return plan! with { FundShort = fund.IsFailure ? fund.Error.Extensions : null };
        }

        return fund.IsFailure ? Result.Failure<NeedExpenseResult>(fund.Error) : await RunAsync(command, visible, units, null, consent, ct);
    }

    private async Task<NeedExpenseResult> RunAsync(
        ExpenseFromNeedsCommand command, IReadOnlyList<NeedRef> visible, List<NeedExpenseUnitCommand> units, NeedExpensePreview? preview,
        FundConsentBudget consent, CancellationToken ct)
    {
        List<NeedExpensePlan> planned = [];
        List<NeedExpenseDocument> made = [];
        List<NeedExpenseRefusal> refused =
            [.. command.NeedIds.Where(id => visible.All(n => n.Id != id)).Select(id => NeedExpenseUnitHandler.Refuse(id, null, NeedExpenseErrors.NotFound))];
        foreach (NeedExpenseUnitCommand unit in units)
        {
            decimal left = consent.Left;
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            ICommandHandler<NeedExpenseUnitCommand, NeedExpenseResult> handler =
                scope.ServiceProvider.GetRequiredService<ICommandHandler<NeedExpenseUnitCommand, NeedExpenseResult>>();
            Result<NeedExpenseResult> done = await handler.HandleAsync(unit with { Preview = preview, Consent = consent }, ct);
            if (done.IsSuccess)
            {
                made.AddRange(done.Value!.Made);
                refused.AddRange(done.Value.Refused);
                planned.AddRange(done.Value.Planned ?? []);
                continue;
            }

            consent.RestoreTo(left);

            // The unit rolled back whole (e.g. Finance.InsufficientBalance at the post): nothing was made, its needs stay Draft.
            refused.AddRange(unit.NeedIds.Select(id => NeedExpenseUnitHandler.Refuse(id, visible.FirstOrDefault(n => n.Id == id)?.Number, done.Error)));
        }

        List<Guid> order = [.. command.NeedIds];
        return new NeedExpenseResult(
            [.. made.OrderBy(d => d.Number, StringComparer.Ordinal)],
            [.. refused.OrderBy(r => order.IndexOf(r.NeedId))])
        { Planned = preview is null ? null : planned };
    }
}

/// <summary>
/// NWF N3: one expense from one (family, account, category) group, in its own transaction (the command decorator). Lock
/// order (06, S3): the family's link key (shared, as every family-linked write takes it), then the needs' keys (sorted),
/// then Finance's own order (document → … → accounts, inside <see cref="TransactionSubmit"/>). Under the keys each need is
/// read again and checked: Draft, a money need, an active family, still on the planned family and group, complete, no live
/// expense. Then the expense is made (payee the family, dated today, the sum of the amounts) with one
/// <c>TransactionNeeds</c> row per need; with Finance.Transactions.Submit it is posted through the one «ترحيل» path
/// (<see cref="TransactionSubmit.SubmitAndPostAsync"/>), otherwise it stays Draft (D24). A failed post rolls back the unit:
/// nothing is created and the needs stay Draft.
/// </summary>
internal sealed class NeedExpenseUnitHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers,
    IFamilyDirectory families, INeedDirectory directory)
    : ICommandHandler<NeedExpenseUnitCommand, NeedExpenseResult>
{
    public static bool CanSeeHealth(ICurrentUser user) => user.HasPermission(BeneficiariesPermissions.Members.Health);

    /// <summary>The need with the confirmation's account in place of its own.</summary>
    public static NeedRef Chosen(IReadOnlyDictionary<Guid, Guid>? accounts, NeedRef need) =>
        accounts is not null && accounts.TryGetValue(need.Id, out Guid account) ? need.WithAccount(account) : need;

    public static NeedExpenseRefusal Refuse(Guid needId, string? number, Error error) =>
        new(needId, number, error.Code, error.LocalizedMessage(), error.Extensions);

    public async Task<Result<NeedExpenseResult>> HandleAsync(NeedExpenseUnitCommand unit, CancellationToken ct = default)
    {
        bool health = CanSeeHealth(user);
        await AdvisoryLock.AcquireSharedXactAsync(db, [FamilyLinkLock.KeyFor(unit.FamilyId)], ct);
        await AdvisoryLock.AcquireXactAsync(db, NeedLocks.Keys(unit.NeedIds), ct);
        IReadOnlyList<NeedRef> needs = [.. (await directory.GetAsync(unit.NeedIds, health, ct)).Select(n => Chosen(unit.Accounts, n))];
        List<NeedExpenseLink> links = await NeedExpenseLinks.ForNeedsAsync(db, unit.NeedIds, ct);

        List<NeedExpenseRefusal> refused = [];
        List<NeedRef> ready = [];
        foreach (Guid id in unit.NeedIds)
        {
            NeedRef? need = needs.FirstOrDefault(n => n.Id == id);
            Error? problem = need is null ? NeedExpenseErrors.NotFound : Check(unit, need, links);
            if (problem is not null)
            {
                refused.Add(Refuse(id, need?.Number, problem));
                continue;
            }

            ready.Add(need!);
        }

        if (ready.Count == 0)
        {
            return new NeedExpenseResult([], refused);
        }

        ready = [.. ready.OrderBy(n => n.Number, StringComparer.Ordinal)];
        HashSet<Guid> sensitive = [];
        if (health)
        {
            HashSet<Guid> plain = [.. (await directory.GetAsync([.. ready.Select(n => n.Id)], includeSensitive: false, ct)).Select(n => n.Id)];
            sensitive = [.. ready.Where(n => !plain.Contains(n.Id)).Select(n => n.Id)];
        }

        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, unit.AccountId, ct);
        if (account.IsFailure)
        {
            return Result.Failure<NeedExpenseResult>(account.Error);
        }

        DateOnly today = OrganizationCalendar.Today(time);
        Result<DocumentPlace> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
            db, fundContext, time, new TransactionRefs(suppliers, families), TransactionType.Expense,
            today, unit.AccountId, await ModuleFund.IdAsync(db, FundModule.Needs, ct), unit.CategoryId, null, null, null, unit.FamilyId, allowReservedCategory: false, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<NeedExpenseResult>(checkd.Error);
        }

        // With «ترحيل» the balance must cover the expense: the needs it covers are paid, oldest first, and only the others are
        // left out. The post checks again under the account's lock.
        bool posts = user.HasPermission(FinancePermissions.Transactions.Submit);
        if (posts)
        {
            decimal left = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
                .Where(a => a.Id == unit.AccountId).Select(a => a.Balance).FirstAsync(ct)
                - await TransactionRules.PendingOutflowAsync(db, unit.AccountId, Guid.Empty, ct)
                - (unit.Preview?.Spent.GetValueOrDefault(unit.AccountId) ?? 0);
            List<NeedRef> covered = [];
            foreach (NeedRef need in ready)
            {
                if (need.Amount!.Value > left)
                {
                    refused.Add(Refuse(need.Id, need.Number, FinanceErrors.InsufficientBalance));
                    continue;
                }

                left -= need.Amount.Value;
                covered.Add(need);
            }

            if (covered.Count == 0)
            {
                return new NeedExpenseResult([], refused);
            }

            ready = covered;
        }

        if (unit.Preview is { } preview)
        {
            return await PlanAsync(unit, preview, ready, refused, posts, ct);
        }

        string[] numbers = [.. ready.Where(n => !sensitive.Contains(n.Id)).Select(n => n.Number)];
        var caller = Guid.Parse(user.UserId!);
        string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
        Result<FinancialTransaction> created = FinancialTransaction.NewExpense(
            number, today, ready.Sum(n => n.Amount!.Value), unit.AccountId, checkd.Value!.FundId, checkd.Value!.FundKind, unit.CategoryId,
            null, null, unit.FamilyId, null, Clip(string.Join("، ", numbers), 100), Notes(numbers), caller, TransactionSource.Needs).AddTo(db.FinancialTransactions);
        if (created.IsFailure)
        {
            return Result.Failure<NeedExpenseResult>(created.Error);
        }

        FinancialTransaction expense = created.Value!;
        foreach (NeedRef need in ready)
        {
            Result<TransactionNeed> link = TransactionNeed.Create(expense.Id, need.Id, need.Amount!.Value, caller).AddTo(db.TransactionNeeds);
            if (link.IsFailure)
            {
                return Result.Failure<NeedExpenseResult>(link.Error);
            }
        }

        await db.SaveChangesAsync(ct);
        if (posts)
        {
            // The «ترحيل» path's own lock, then the one money path (balance, submit, TransactionApproval).
            await TransactionLock.LockAsync(db, expense.Id, ct);
            Result posted = await TransactionSubmit.SubmitAndPostAsync(db, fundContext, time, suppliers, families, expense, caller,
                unit.Consent ?? new FundConsentBudget(null), ct);
            if (posted.IsFailure)
            {
                return Result.Failure<NeedExpenseResult>(posted.Error);
            }

            await db.SaveChangesAsync(ct);
        }

        return new NeedExpenseResult(
            [new NeedExpenseDocument(NeedDocTypes.Expense, expense.Id, expense.Number, expense.Status.ToString(), [.. ready.Select(n => n.Id)])],
            refused);
    }

    /// <summary>A preview's answer for this unit: the account's balance less what the preview already planned to pay from it.
    /// Nothing is written.</summary>
    private async Task<Result<NeedExpenseResult>> PlanAsync(
        NeedExpenseUnitCommand unit, NeedExpensePreview preview, List<NeedRef> ready, List<NeedExpenseRefusal> refused, bool posts, CancellationToken ct)
    {
        decimal amount = ready.Sum(n => n.Amount!.Value);
        var account = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.Id == unit.AccountId).Select(a => new { a.NameAr, a.Balance }).FirstAsync(ct);
        decimal before = account.Balance - preview.Spent.GetValueOrDefault(unit.AccountId);
        if (posts)
        {
            preview.Spent[unit.AccountId] = preview.Spent.GetValueOrDefault(unit.AccountId) + amount;
        }

        string category = await db.TransactionCategories.AsNoTracking().Where(c => c.Id == unit.CategoryId).Select(c => c.NameAr).FirstAsync(ct);
        return new NeedExpenseResult([], refused)
        {
            Planned = [new NeedExpensePlan(NeedDocTypes.Expense, unit.AccountId, account.NameAr, category, posts, amount,
                before, before - amount, [.. ready.Select(n => n.Id)])],
        };
    }

    /// <summary>The checks under the keys (04 "Rules Finance enforces").</summary>
    private static Error? Check(NeedExpenseUnitCommand unit, NeedRef need, List<NeedExpenseLink> links)
    {
        if (need.Status != NeedStatusNames.Draft)
        {
            return NeedExpenseErrors.NotDraft;
        }

        if (need.Kind != NeedKindNames.Finance)
        {
            return NeedExpenseErrors.KindMismatch;
        }

        if (!need.FamilyActive)
        {
            return NeedExpenseErrors.FamilyInactive;
        }

        if (need.FamilyId != unit.FamilyId)
        {
            return NeedExpenseErrors.Moved;
        }

        if (need.Missing.Count > 0 || need.Amount is not > 0)
        {
            return NeedExpenseErrors.Incomplete(need.Number, string.Join("، ", need.Missing.DefaultIfEmpty("المبلغ")));
        }

        if (need.AccountId != unit.AccountId || need.ExpenseCategoryId != unit.CategoryId)
        {
            return NeedExpenseErrors.Changed;
        }

        string[] live = [.. links.Where(l => l.NeedId == need.Id && NeedExpenseLinks.IsLive(l)).Select(l => l.Number).Order(StringComparer.Ordinal)];
        return live.Length > 0 ? NeedExpenseErrors.HasLiveDocument(string.Join("، ", live)) : null;
    }

    private static string? Notes(string[] numbers) =>
        numbers.Length == 0 ? null : Clip($"من الاحتياجات: {string.Join("، ", numbers)}", 1000);

    private static string? Clip(string text, int max) =>
        text.Length == 0 ? null : text.Length <= max ? text : text[..(max - 1)] + "…";
}
