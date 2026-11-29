using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using Finance.Application.Features.SponsorMonth;
using Finance.Application.Features.Sponsorships;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Programs;

/// <summary>SE-3: what the order handlers share - the order lock, the line builder and the funding plan.</summary>
internal static class ProgramOrderRules
{
    /// <summary>Takes the order row <c>FOR UPDATE</c> before any tracked read of it, then loads it in the caller's funds.</summary>
    public static async Task<Result<ProgramOrder>> LockAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, Guid orderId, CancellationToken ct)
    {
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"ProgramOrders\" WHERE \"Id\" = {orderId} FOR UPDATE")
            .ToListAsync(ct);
        ProgramOrder? order = await db.ProgramOrders.ApplyFundScope(fundContext)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.ProgramId == programId, ct);
        return order is null ? Result.Failure<ProgramOrder>(ProgramErrors.OrderNotFound) : Result.Success(order);
    }

    /// <summary>One picked row, resolved and checked.</summary>
    public sealed record Row(SupportEntry? Entry, ProgramEnrollment Enrollment, DateOnly? Due, Guid? NeedLineId, decimal? Amount,
        ProgramItem? Item, decimal? Quantity);

    /// <summary>Builds the order's lines and charges from <paramref name="rows"/> under the funding plan - every row must be
    /// fundable, or the whole order is refused (<c>Program.OrderRowHeld</c>). Cash: the late-sponsor rule
    /// (<see cref="ProgramFunding.PlanCash"/>). Goods: the warehouse must hold the quantity; the unit value is the program
    /// price, else the item's moving-average rate.</summary>
    public static async Task<Result> BuildLinesAsync(
        FinanceDbContext db, IStockAvailabilityReader stock, SupportProgram program, ProgramOrder order, IReadOnlyList<Row> rows,
        CancellationToken ct)
    {
        var keys = rows.Where(r => r.Item is not null).Select(r => new StockKey(r.Item!.ItemId, r.Item.WarehouseId)).Distinct().ToList();
        ProgramFunding funding = await ProgramFunding.LoadAsync(db, program, stock, keys, ct);
        foreach (Row r in rows)
        {
            if (order.Kind == SupportKind.Cash)
            {
                CashPlan? plan = funding.PlanCash(r.Enrollment.Id, r.Amount ?? 0m);
                if (plan is null)
                {
                    return ProgramErrors.OrderRowHeld;
                }

                Result<ProgramOrderLine> line = ProgramOrderLine.Cash(
                    order, r.Enrollment, r.Entry?.Id, r.Due, r.NeedLineId, r.Amount ?? 0m, plan.Funding, plan.PoolPart, plan.Debt)
                    .AddTo(db.ProgramOrderLines);
                if (line.IsFailure)
                {
                    return line.Error;
                }

                foreach ((ProgramSponsor sponsor, decimal amount, decimal debt) in plan.Charges)
                {
                    Result<ProgramOrderCharge> charge = ProgramOrderCharge.Create(line.Value!, sponsor, amount, debt).AddTo(db.ProgramOrderCharges);
                    if (charge.IsFailure)
                    {
                        return charge.Error;
                    }
                }
            }
            else
            {
                ProgramItem item = r.Item!;
                if (!funding.PlanGoods(item.ItemId, item.WarehouseId, r.Quantity ?? 0m))
                {
                    return ProgramErrors.OrderRowHeld;
                }

                Result<ProgramOrderLine> line = ProgramOrderLine.Goods(
                    order, r.Enrollment, r.Entry?.Id, r.Due, r.NeedLineId, item, r.Quantity ?? 0m,
                    item.Price ?? funding.Rate(item.ItemId, item.WarehouseId)).AddTo(db.ProgramOrderLines);
                if (line.IsFailure)
                {
                    return line.Error;
                }
            }
        }

        return Result.Success();
    }

    public static string KindAr(SupportKind kind) => kind == SupportKind.Cash ? "نقدي" : "عيني";
}

/// <summary>SE-3: «أمر صرف» from the due list. Finance.Programs.Orders. Program row first (every order on one program queues
/// there, so two orders can't take the same row or the same pool). Each row is a listed occurrence of an Active entry of an
/// Active enrollment, not on another live order (the unique index is the backstop), and of the order's kind.</summary>
internal sealed class CreateProgramOrderHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IStockAvailabilityReader stock)
    : ICommandHandler<CreateProgramOrderCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProgramOrderCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result inScope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, program.FundId, ct);
        if (inScope.IsFailure)
        {
            return inScope.Error;
        }

        if (program.Status != ProgramStatus.Active)
        {
            return ProgramErrors.ProgramNotActive;
        }

        if (!EnumInput.TryParseDefined(command.Kind, out SupportKind kind))
        {
            return DomainErrors.ValueInvalid;
        }

        IReadOnlyList<OrderRowInput> picked = command.Rows ?? [];
        if (picked.Count == 0)
        {
            return ProgramErrors.OrderEmpty;
        }

        if (picked.Count > ProgramOrder.MaxLines)
        {
            return ProgramErrors.OrderTooLarge;
        }

        if (picked.Select(p => (p.EntryId, p.DueDate)).Distinct().Count() != picked.Count)
        {
            return ProgramErrors.OrderRowInvalid;
        }

        Guid[] entryIds = [.. picked.Select(p => p.EntryId).Distinct()];
        Dictionary<Guid, SupportEntry> entries = await db.SupportEntries.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(s => entryIds.Contains(s.Id) && s.ProgramId == program.Id).ToDictionaryAsync(s => s.Id, ct);
        Guid[] enrollmentIds = [.. entries.Values.Select(s => s.EnrollmentId).Distinct()];
        Dictionary<Guid, ProgramEnrollment> enrollments = await db.ProgramEnrollments.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(e => enrollmentIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        Guid[] itemIds = [.. entries.Values.Where(s => s.ProgramItemId is not null).Select(s => s.ProgramItemId!.Value).Distinct()];
        Dictionary<Guid, ProgramItem> items = await db.ProgramItems.AsNoTracking()
            .Where(i => itemIds.Contains(i.Id) && i.ProgramId == program.Id && i.IsActive).ToDictionaryAsync(i => i.Id, ct);
        var takenRows = await db.ProgramOrderLines.AsNoTracking()
            .Where(l => l.IsActive && l.SupportEntryId != null && entryIds.Contains(l.SupportEntryId.Value))
            .Select(l => new { Entry = l.SupportEntryId!.Value, Due = l.DueDate!.Value }).ToListAsync(ct);
        var taken = takenRows.Select(t => (t.Entry, t.Due)).ToHashSet();
        DateOnly today = ProgramRules.Today(clock);

        var rows = new List<ProgramOrderRules.Row>(picked.Count);
        foreach (OrderRowInput p in picked.OrderBy(p => p.DueDate).ThenBy(p => p.EntryId))
        {
            if (!entries.TryGetValue(p.EntryId, out SupportEntry? entry) || entry.Status != SupportEntryStatus.Active)
            {
                return ProgramErrors.OrderRowInvalid;
            }

            if (entry.Kind != kind)
            {
                return ProgramErrors.OrderKindMismatch;
            }

            if (!enrollments.TryGetValue(entry.EnrollmentId, out ProgramEnrollment? enrollment) || enrollment.Status != EnrollmentStatus.Active)
            {
                return ProgramErrors.EnrollmentNotActive;
            }

            bool occurs = SupportSchedule.Occurrences(entry.Frequency, entry.StartDate, entry.EndDate, p.DueDate, p.DueDate).Contains(p.DueDate);
            if (!occurs || p.DueDate.AddDays(-program.LeadTimeDays) > today)
            {
                return ProgramErrors.OrderRowInvalid;
            }

            if (taken.Contains((entry.Id, p.DueDate)))
            {
                return ProgramErrors.OrderRowTaken;
            }

            ProgramItem? item = null;
            if (kind == SupportKind.Goods && (entry.ProgramItemId is not Guid itemId || !items.TryGetValue(itemId, out item)))
            {
                return ProgramErrors.ItemNotFound;
            }

            rows.Add(new ProgramOrderRules.Row(entry, enrollment, p.DueDate, entry.NeedLineId, entry.Amount, item, entry.Quantity));
        }

        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "pgo", "PGO", ct);
        Result<ProgramOrder> created = ProgramOrder.Create(number, program.Id, program.FundId, kind, false, null, by, now).AddTo(db.ProgramOrders);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Result built = await ProgramOrderRules.BuildLinesAsync(db, stock, program, created.Value!, rows, ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        ProgramRules.Record(db, program.Id, ProgramEventKind.OrderPrepared, created.Value!.Id,
            $"{number} - {ProgramOrderRules.KindAr(kind)}، {rows.Count} بند", by, clock);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class CreateProgramOrderValidator : AbstractValidator<CreateProgramOrderCommand>
{
    public CreateProgramOrderValidator()
    {
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined(k, out SupportKind _)).WithMessage("نوع الأمر غير صحيح.");
        RuleForEach(c => c.Rows).ChildRules(r => r.RuleFor(x => x.EntryId).NotEmpty().WithMessage("اختر بند الدعم."));
    }
}

/// <summary>SE-3: «أمر طارئ» - one row outside the schedule, for an Active enrollment, with a reason. Funded by the same plan.</summary>
internal sealed class CreateEmergencyOrderHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IStockAvailabilityReader stock,
    INeedLineDirectory needLines, IProductDirectory products) : ICommandHandler<CreateEmergencyOrderCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateEmergencyOrderCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result inScope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, program.FundId, ct);
        if (inScope.IsFailure)
        {
            return inScope.Error;
        }

        if (program.Status != ProgramStatus.Active)
        {
            return ProgramErrors.ProgramNotActive;
        }

        if (!EnumInput.TryParseDefined(command.Kind, out SupportKind kind))
        {
            return DomainErrors.ValueInvalid;
        }

        Result<ProgramEnrollment> found = await SupportEntryRules.EnrollmentAsync(db, fundContext, program.Id, command.EnrollmentId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramEnrollment enrollment = found.Value!;
        if (enrollment.Status != EnrollmentStatus.Active)
        {
            return ProgramErrors.EnrollmentNotActive;
        }

        Result body = await SupportEntryRules.BodyAsync(db, products, program, kind, command.ProgramItemId, command.Quantity, ct);
        if (body.IsFailure)
        {
            return body.Error;
        }

        Result line = await SupportEntryRules.NeedLineAsync(needLines, currentUser, command.NeedLineId, enrollment.FamilyId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        ProgramItem? item = kind == SupportKind.Goods
            ? await db.ProgramItems.AsNoTracking().FirstAsync(i => i.Id == command.ProgramItemId, ct)
            : null;
        if (kind == SupportKind.Cash ? command.Amount is not > 0 : command.Quantity is not > 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "pgo", "PGO", ct);
        Result<ProgramOrder> created = ProgramOrder.Create(number, program.Id, program.FundId, kind, true, command.Reason, by, now)
            .AddTo(db.ProgramOrders);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var row = new ProgramOrderRules.Row(
            null, enrollment, null, command.NeedLineId, kind == SupportKind.Cash ? command.Amount : null, item,
            kind == SupportKind.Goods ? command.Quantity : null);
        Result built = await ProgramOrderRules.BuildLinesAsync(db, stock, program, created.Value!, [row], ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        ProgramRules.Record(db, program.Id, ProgramEventKind.OrderPrepared, created.Value!.Id,
            $"{number} - أمر طارئ {ProgramOrderRules.KindAr(kind)}: {created.Value!.Reason}", by, clock);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class CreateEmergencyOrderValidator : AbstractValidator<CreateEmergencyOrderCommand>
{
    public CreateEmergencyOrderValidator()
    {
        RuleFor(c => c.EnrollmentId).NotEmpty().WithMessage("اختر المستفيد المسجّل.");
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined(k, out SupportKind _)).WithMessage("نوع الأمر غير صحيح.");
        RuleFor(c => c.Amount).PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Quantity).PrecisionScale(18, 3, true).WithMessage("الكمية بثلاث خانات عشرية على الأكثر.");
        RuleFor(c => c.Reason).NotEmpty().WithMessage("اكتب سبب الأمر الطارئ.").MaximumLength(500);
    }
}

/// <summary>SE-3: approval (maker-checker - never the preparer). Finance.Programs.Approve. Program row → order row
/// <c>FOR UPDATE</c>. Cash: one PendingApproval expense per line, paid to the family from one account of the program's fund,
/// whose free money (balance − pending outflow) must cover the whole order. Goods: the unit values may be corrected, then one
/// <see cref="ProgramGoodsIssueRequested"/> per (family, person, warehouse) - Inventory creates the Draft stock issues.</summary>
internal sealed class ApproveProgramOrderHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, ISupplierDirectory suppliers,
    IFamilyDirectory families, IKitchenDirectory kitchens, IKitchenSeasonReader seasons) : ICommandHandler<ApproveProgramOrderCommand>
{
    public async Task<Result> HandleAsync(ApproveProgramOrderCommand command, CancellationToken ct)
    {
        await ProgramRules.LockAsync(db, command.ProgramId, ct);
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result<ProgramOrder> found = await ProgramOrderRules.LockAsync(db, fundContext, program.Id, command.OrderId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramOrder order = found.Value!;
        List<ProgramOrderLine> lines = await db.ProgramOrderLines.Where(l => l.OrderId == order.Id && l.IsActive)
            .OrderBy(l => l.DueDate).ThenBy(l => l.Id).ToListAsync(ct);
        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateOnly today = ProgramRules.Today(clock);

        Result approved = order.Approve(by, now, order.Kind == SupportKind.Cash ? command.AccountId : null);
        if (approved.IsFailure)
        {
            return approved;
        }

        Result made = order.Kind == SupportKind.Cash
            ? await CashAsync(command, program, order, lines, by, now, today, ct)
            : Goods(command, program, order, lines, today);
        if (made.IsFailure)
        {
            return made;
        }

        ProgramRules.Record(db, program.Id, ProgramEventKind.OrderApproved, order.Id,
            $"{order.Number} - {lines.Count} بند، {lines.Sum(l => l.Value):0.00}", by, clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result> CashAsync(
        ApproveProgramOrderCommand command, SupportProgram program, ProgramOrder order, List<ProgramOrderLine> lines, Guid by,
        DateTime now, DateOnly today, CancellationToken ct)
    {
        if (command.AccountId is not Guid accountId || command.CategoryId is not Guid categoryId)
        {
            return ProgramErrors.AccountRequired;
        }

        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result<ResolvedAccount> checkedAccount = await TransactionRules.CheckIncomeOrExpenseAsync(
            db, fundContext, clock, new TransactionRefs(suppliers, families, kitchens, seasons), TransactionType.Expense, today, accountId,
            categoryId, method, null, null, null, null, null, false, ct);
        if (checkedAccount.IsFailure)
        {
            return checkedAccount.Error;
        }

        ResolvedAccount a = checkedAccount.Value!;
        if (a.FundId != program.FundId)
        {
            return ProgramErrors.AccountFundMismatch;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, a.FundId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        decimal balance = await db.FinancialAccounts.AsNoTracking().Where(x => x.Id == a.Id).Select(x => x.Balance).FirstAsync(ct);
        decimal free = balance - await TransactionRules.PendingOutflowAsync(db, a.Id, Guid.Empty, ct);
        if (lines.Sum(l => l.Value) > free)
        {
            return FinanceErrors.InsufficientBalance;
        }

        foreach (ProgramOrderLine line in lines)
        {
            string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
            Result<FinancialTransaction> expense = FinancialTransaction.NewExpense(
                number, today, line.Value, a.Id, a.FundId, a.FundKind, categoryId, method, null, line.FamilyId, null, order.Number,
                $"{program.NameAr} - {order.Number}", null, null, null, null, by);
            if (expense.IsFailure)
            {
                return expense.Error;
            }

            FinancialTransaction doc = expense.Value!;
            Result marked = doc.MarkProgramPayout(program.Id, line.Id);
            if (marked.IsFailure)
            {
                return marked.Error;
            }

            Result submitted = doc.Submit(by, now);
            if (submitted.IsFailure)
            {
                return submitted.Error;
            }

            db.FinancialTransactions.Add(doc);
            line.LinkTransaction(doc.Id);
        }

        return Result.Success();
    }

    private Result Goods(ApproveProgramOrderCommand command, SupportProgram program, ProgramOrder order, List<ProgramOrderLine> lines, DateOnly today)
    {
        var byId = lines.ToDictionary(l => l.Id);
        foreach (LineValueInput v in command.UnitValues ?? [])
        {
            if (!byId.TryGetValue(v.LineId, out ProgramOrderLine? line))
            {
                return ProgramErrors.LineNotFound;
            }

            Result set = line.SetUnitValue(v.UnitValue);
            if (set.IsFailure)
            {
                return set;
            }
        }

        foreach (IGrouping<(Guid FamilyId, Guid? BeneficiaryId, Guid WarehouseId), ProgramOrderLine> group in lines
                     .GroupBy(l => (l.FamilyId, l.BeneficiaryId, WarehouseId: l.WarehouseId!.Value)))
        {
            var groupId = Guid.CreateVersion7();
            foreach (ProgramOrderLine line in group)
            {
                line.LinkIssueGroup(groupId);
            }

            List<ProgramGoodsIssueLine> issueLines = [.. group.GroupBy(l => l.ItemId!.Value)
                .Select(g => new ProgramGoodsIssueLine(g.Key, g.Sum(l => l.Quantity ?? 0m)))];
            db.Outbox().Enqueue(new ProgramGoodsIssueRequested(
                Guid.CreateVersion7(), clock.GetUtcNow(), program.Id, order.Id, order.Number, groupId, group.Key.FamilyId,
                group.Key.BeneficiaryId, group.Key.WarehouseId, today, issueLines));
        }

        return Result.Success();
    }
}

internal sealed class ApproveProgramOrderValidator : AbstractValidator<ApproveProgramOrderCommand>
{
    public ApproveProgramOrderValidator() => RuleForEach(c => c.UnitValues).ChildRules(v => v.RuleFor(x => x.UnitValue).GreaterThanOrEqualTo(0).PrecisionScale(18, 6, true).WithMessage("سعر الوحدة غير صحيح."));
}

/// <summary>SE-3: a Prepared order is cancelled with a reason; its lines and charges go inactive, freeing their rows and the
/// pool. Finance.Programs.Orders.</summary>
internal sealed class CancelProgramOrderHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CancelProgramOrderCommand>
{
    public async Task<Result> HandleAsync(CancelProgramOrderCommand command, CancellationToken ct)
    {
        await ProgramRules.LockAsync(db, command.ProgramId, ct);
        Result<ProgramOrder> found = await ProgramOrderRules.LockAsync(db, fundContext, command.ProgramId, command.OrderId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramOrder order = found.Value!;
        var by = Guid.Parse(currentUser.UserId!);
        Result cancelled = order.Cancel(by, clock.GetUtcNow().UtcDateTime, command.Reason);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        List<ProgramOrderLine> lines = await db.ProgramOrderLines.Where(l => l.OrderId == order.Id && l.IsActive).ToListAsync(ct);
        Guid[] lineIds = [.. lines.Select(l => l.Id)];
        List<ProgramOrderCharge> charges = await db.ProgramOrderCharges.Where(c => lineIds.Contains(c.LineId) && c.IsActive).ToListAsync(ct);
        lines.ForEach(l => l.Release());
        charges.ForEach(c => c.Release());
        ProgramRules.Record(db, order.ProgramId, ProgramEventKind.OrderCancelled, order.Id, $"{order.Number}: {order.CancelReason}", by, clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelProgramOrderValidator : AbstractValidator<CancelProgramOrderCommand>
{
    public CancelProgramOrderValidator() =>
        RuleFor(c => c.Reason).NotEmpty().WithMessage("اكتب سبب الإلغاء.").MaximumLength(500);
}

/// <summary>SE-3: delivery confirmation of one line of an Approved order. Delivered needs a proof file (checked like a
/// transaction attachment) and the line paid - its expense Approved and not reversed, or its stock issue Submitted;
/// NotReceived needs a note. When every line is confirmed the order completes. Finance.Programs.Orders.</summary>
internal sealed class ConfirmOrderLineHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IFileStorage fileStorage,
    IProgramIssueReader issues) : ICommandHandler<ConfirmOrderLineCommand>
{
    public async Task<Result> HandleAsync(ConfirmOrderLineCommand command, CancellationToken ct)
    {
        Result<ProgramOrder> found = await ProgramOrderRules.LockAsync(db, fundContext, command.ProgramId, command.OrderId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramOrder order = found.Value!;
        if (order.Status != ProgramOrderStatus.Approved)
        {
            return ProgramErrors.OrderInvalidTransition;
        }

        ProgramOrderLine? line = await db.ProgramOrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId && l.OrderId == order.Id && l.IsActive, ct);
        if (line is null)
        {
            return ProgramErrors.LineNotFound;
        }

        if (!EnumInput.TryParseDefined(command.State, out DeliveryState state) || state == DeliveryState.Pending)
        {
            return DomainErrors.ValueInvalid;
        }

        if (line.Delivery != DeliveryState.Pending)
        {
            return ProgramErrors.LineConfirmed;
        }

        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (state == DeliveryState.NotReceived)
        {
            Result confirmed = line.Confirm(state, command.Note, by, now, null, null, null);
            if (confirmed.IsFailure)
            {
                return confirmed;
            }

            return await FinishAsync(order, line, by, ct, pending: null);
        }

        if (command.Content is not { Length: > 0 })
        {
            return ProgramErrors.ProofRequired;
        }

        Result paid = await PaidAsync(line, ct);
        if (paid.IsFailure)
        {
            return paid;
        }

        string extension = Path.GetExtension(command.FileName ?? string.Empty).ToLowerInvariant();
        Result valid = await AttachmentRules.ValidateAsync(db, extension, command.Content, ct);
        if (valid.IsFailure)
        {
            return valid;
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Finance", "ProgramOrderLine", line.Id, extension, command.Content, ct);
        Result delivered = line.Confirm(
            state, command.Note, by, now, pending.RelativePath, Path.GetFileName(command.FileName!), FileSignatures.ContentTypeFor(extension));
        if (delivered.IsFailure)
        {
            await fileStorage.DeleteAsync(pending, ct);
            return delivered;
        }

        return await FinishAsync(order, line, by, ct, pending);
    }

    private async Task<Result> PaidAsync(ProgramOrderLine line, CancellationToken ct)
    {
        if (line.Kind == SupportKind.Cash)
        {
            bool approved = line.TransactionId is Guid t && await db.FinancialTransactions.ApplyFundScope(fundContext).AsNoTracking()
                .AnyAsync(x => x.Id == t && x.Status == TransactionStatus.Approved && x.ReversedByTransactionId == null, ct);
            return approved ? Result.Success() : Result.Failure(ProgramErrors.NotPaidYet);
        }

        if (line.IssueGroupId is not Guid group)
        {
            return ProgramErrors.NotPaidYet;
        }

        IReadOnlyList<ProgramIssueRef> refs = await issues.GetAsync([group], ct);
        return refs.Any(r => r.Status == "Submitted") ? Result.Success() : Result.Failure(ProgramErrors.NotPaidYet);
    }

    private async Task<Result> FinishAsync(ProgramOrder order, ProgramOrderLine line, Guid by, CancellationToken ct, PendingFileWrite? pending)
    {
        ProgramRules.Record(db, order.ProgramId,
            line.Delivery == DeliveryState.Delivered ? ProgramEventKind.LineDelivered : ProgramEventKind.LineNotReceived, line.Id,
            line.Delivery == DeliveryState.Delivered ? $"{order.Number} - سُلّم" : $"{order.Number} - لم يُستلم: {line.DeliveryNote}", by, clock);
        bool anyPending = await db.ProgramOrderLines.AnyAsync(
            l => l.OrderId == order.Id && l.IsActive && l.Id != line.Id && l.Delivery == DeliveryState.Pending, ct);
        if (!anyPending)
        {
            Result completed = order.Complete(clock.GetUtcNow().UtcDateTime);
            if (completed.IsFailure)
            {
                return completed;
            }

            ProgramRules.Record(db, order.ProgramId, ProgramEventKind.OrderCompleted, order.Id, order.Number, by, clock);
        }

        bool saved = false;
        try
        {
            await db.SaveChangesAsync(ct);
            saved = true;
        }
        finally
        {
            if (pending is not null)
            {
                if (saved)
                {
                    fileStorage.Commit((PendingFileWrite)pending);
                }
                else
                {
                    await fileStorage.DeleteAsync((PendingFileWrite)pending, ct);
                }
            }
        }

        return Result.Success();
    }
}

/// <summary>SE-3: a sponsor's contribution to a program - an Income in the program's fund under the «كفالات» category,
/// submitted for approval (approval is where it starts to count). The sponsor must hold a commitment on the program.
/// Finance.Programs.Manage.</summary>
internal sealed class RecordProgramContributionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, TimeProvider clock)
    : ICommandHandler<RecordProgramContributionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RecordProgramContributionCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result sponsor = await SponsorMonthChecks.SponsorAsync(suppliers, command.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor.Error;
        }

        bool onProgram = await db.ProgramSponsors.AnyAsync(s => s.ProgramId == program.Id && s.SponsorSupplierId == command.SupplierId, ct);
        if (!onProgram)
        {
            return ProgramErrors.SponsorNotOnProgram;
        }

        if (command.Date > OrganizationCalendar.Today(clock))
        {
            return FinanceErrors.FutureDate;
        }

        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, command.AccountId, ct);
        if (account.IsFailure)
        {
            return account.Error;
        }

        ResolvedAccount a = account.Value!;
        if (!a.IsActive)
        {
            return FinanceErrors.AccountInactive;
        }

        if (!a.FundIsActive)
        {
            return FinanceErrors.FundInactive;
        }

        if (a.FundId != program.FundId)
        {
            return ProgramErrors.AccountFundMismatch;
        }

        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result methodCheck = TransactionRules.CheckPaymentMethod(method, a.Type);
        if (methodCheck.IsFailure)
        {
            return methodCheck.Error;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, a.FundId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result<(Guid FundId, Guid CategoryId)> fc = await SponsorshipChecks.FundAndCategoryAsync(db, fundContext, a.FundId, null, ct);
        if (fc.IsFailure)
        {
            return fc.Error;
        }

        var recorder = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
        Result<FinancialTransaction> income = FinancialTransaction.NewIncome(
            number, command.Date, command.Amount, a.Id, a.FundId, a.FundKind, fc.Value.CategoryId, method, command.SupplierId, null,
            command.Reference, command.Notes ?? program.NameAr, null, null, null, recorder);
        if (income.IsFailure)
        {
            return income.Error;
        }

        FinancialTransaction doc = income.Value!;
        Result marked = doc.MarkProgramContribution(program.Id);
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        Result submitted = doc.Submit(recorder, now);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        db.FinancialTransactions.Add(doc);
        ProgramRules.Record(db, program.Id, ProgramEventKind.ContributionRecorded, doc.Id, $"{number} - {command.Amount:0.00}", recorder, clock);
        await db.SaveChangesAsync(ct);
        return doc.Id;
    }
}

internal sealed class RecordProgramContributionValidator : AbstractValidator<RecordProgramContributionCommand>
{
    public RecordProgramContributionValidator()
    {
        RuleFor(c => c.SupplierId).NotEmpty().WithMessage("اختر الكافل.");
        RuleFor(c => c.AccountId).NotEmpty().WithMessage("اختر الحساب.");
        RuleFor(c => c.Amount).GreaterThan(0).PrecisionScale(18, 2, true).WithMessage("أدخل مبلغًا أكبر من صفر.");
        RuleFor(c => c.Reference).MaximumLength(100);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}
