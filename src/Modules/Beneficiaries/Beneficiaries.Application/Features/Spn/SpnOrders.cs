using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using BuildingBlocks.Web.Files;
using Finance.Contracts;
using Finance.Contracts.Events;
using Finance.Contracts.Funds;
using Finance.Contracts.Parties;
using Finance.Contracts.Transactions;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

// ---------- validators ----------

internal sealed class GetSpnDueValidator : AbstractValidator<GetSpnDueQuery>
{
    public GetSpnDueValidator()
    {
        RuleFor(x => x.Kind).Must(k => k is null || SpnRules.TryParse(k, out OrderKind _)).WithMessage("نوع الصرف غير صحيح.");
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).When(x => x.From is not null && x.To is not null)
            .WithMessage("تاريخ النهاية لا يسبق البداية.");
    }
}

internal sealed class CreateSpnOrderValidator : AbstractValidator<CreateSpnOrderCommand>
{
    public CreateSpnOrderValidator()
    {
        RuleFor(x => x.SponsorshipId).NotEmpty().WithMessage("اختر الكفالة.");
        RuleFor(x => x.Kind).Must(k => SpnRules.TryParse(k, out OrderKind _)).WithMessage("نوع الصرف غير صحيح.");
        RuleFor(x => x.Rows).NotEmpty().WithMessage("اختر بندًا واحدًا على الأقل.");
        RuleFor(x => x.Rows).Must(r => r is null || r.Count <= 500).WithMessage("الأمر 500 بند على الأكثر.");
        RuleFor(x => x.Rows).Must(r => r is null || r.Select(p => (p.AssignmentId, p.Day)).Distinct().Count() == r.Count)
            .WithMessage("بند مكرر في الأمر.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class CancelSpnOrderValidator : AbstractValidator<CancelSpnOrderCommand>
{
    public CancelSpnOrderValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("اذكر سبب الإلغاء.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

internal sealed class ConfirmSpnOrderLineValidator : AbstractValidator<ConfirmSpnOrderLineCommand>
{
    public ConfirmSpnOrderLineValidator() =>
        RuleFor(x => x.Note).MaximumLength(500).WithMessage("الملاحظة 500 حرف على الأكثر.");
}

internal sealed class GetSpnOrdersValidator : AbstractValidator<GetSpnOrdersQuery>
{
    public GetSpnOrdersValidator()
    {
        RuleFor(x => x.Status).Must(s => s is null || SpnRules.TryParse(s, out OrderStatus _)).WithMessage("حالة الأمر غير صحيحة.");
        RuleFor(x => x.Kind).Must(k => k is null || SpnRules.TryParse(k, out OrderKind _)).WithMessage("نوع الصرف غير صحيح.");
        this.ApplyOptionalPagingRules(x => x.Page, x => x.PageSize);
    }
}

// ---------- the due list ----------

/// <summary>The due list (computed on read): funding is decided fund-wide (<see cref="SpnDisbursement"/>), then narrowed to the
/// sponsorship / kind / date filters. Due on or before today only.</summary>
internal sealed class GetSpnDueHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSpnDueQuery, SpnDueList>
{
    public async Task<Result<SpnDueList>> HandleAsync(GetSpnDueQuery query, CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly to = SpnDisbursement.ClampTo(query.To, today);
        List<Guid> funds;
        if (query.SponsorshipId is { } sponsorshipId)
        {
            Guid? fund = await db.Sponsorships.AsNoTracking().Where(s => s.Id == sponsorshipId).Select(s => (Guid?)s.FundId).FirstOrDefaultAsync(ct);
            if (fund is null)
            {
                return SponsorErrors.SponsorshipNotFound;
            }

            funds = [fund.Value];
        }
        else
        {
            funds = query.FundId is { } fundId
                ? [fundId]
                : await db.Sponsorships.AsNoTracking().Where(s => s.Status == SponsorshipStatus.Active).Select(s => s.FundId).Distinct().ToListAsync(ct);
        }

        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        List<SpnDueFunded> funded = await SpnDisbursement.LoadAsync(db, funds, to, today, settings.GraceDays, ct);
        IEnumerable<SpnDueFunded> picked = funded;
        if (query.SponsorshipId is { } only)
        {
            picked = picked.Where(r => r.Due.SponsorshipId == only);
        }

        if (query.From is { } from)
        {
            picked = picked.Where(r => r.Due.Day >= from);
        }

        if (query.Kind is not null && SpnRules.TryParse(query.Kind, out OrderKind kind))
        {
            picked = picked.Where(r => r.Kind == kind);
        }

        List<SpnDueFunded> rows = [.. picked];
        int total = rows.Count;
        List<SpnDueFunded> shown = [.. rows.Take(SpnDisbursement.MaxRows)];
        List<SpnDueRow> mapped = await SpnOrderReads.DueRowsAsync(db, suppliers, currentUser, shown, ct);
        return new SpnDueList(
            to, total, rows.Where(r => r.Kind == OrderKind.Cash && !r.IsHeld).Sum(r => r.Due.Amount),
            rows.Where(r => r.IsHeld).Sum(r => r.Due.Amount), mapped, rows.Sum(r => r.Due.Amount));
    }
}

// ---------- commands ----------

/// <summary>Prepares an order from picked due rows of one Active sponsorship. Lock order: sponsorship row → the fund key
/// (so two preparations of one fund can't both spend the same balance on paper); the unique live-line index is the
/// backstop. The funding is recomputed now - a row that is no longer due, already taken, held, or of the other kind is
/// refused.</summary>
internal sealed class CreateSpnOrderHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateSpnOrderCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSpnOrderCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "Sponsorships", [command.SponsorshipId], ct);
        Sponsorship? sponsorship = await db.Sponsorships.AsNoTracking().FirstOrDefaultAsync(s => s.Id == command.SponsorshipId, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        if (sponsorship.Status != SponsorshipStatus.Active)
        {
            return sponsorship.Status == SponsorshipStatus.Closed ? SponsorErrors.SponsorshipClosed : SponsorErrors.SponsorshipNotActive;
        }

        SpnRules.TryParse(command.Kind, out OrderKind kind);
        await AdvisoryLock.AcquireXactAsync(db, [SpnFunds.KeyFor(sponsorship.FundId)], ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        List<SpnDueFunded> funded = await SpnDisbursement.LoadAsync(db, [sponsorship.FundId], today, today, settings.GraceDays, ct);
        var byKey = funded.Where(r => r.Due.SponsorshipId == sponsorship.Id)
            .ToDictionary(r => (r.Due.AssignmentId!.Value, r.Due.Day));
        HashSet<(Guid, DateOnly)> taken = [.. (await db.OrderLines.AsNoTracking()
            .Where(l => l.IsLiveLine && l.SponsorshipId == sponsorship.Id).Select(l => new { l.AssignmentId, l.DueDate }).ToListAsync(ct))
            .Select(x => (x.AssignmentId, x.DueDate))];

        List<SpnDueFunded> rows = [];
        foreach (SpnDuePick pick in command.Rows)
        {
            if (taken.Contains((pick.AssignmentId, pick.Day)))
            {
                return SponsorErrors.DueTaken;
            }

            if (!byKey.TryGetValue((pick.AssignmentId, pick.Day), out SpnDueFunded? row))
            {
                return SponsorErrors.DueNotFound;
            }

            if (row.Kind != kind)
            {
                return SponsorErrors.OrderMixedKinds;
            }

            if (row.IsHeld)
            {
                return SponsorErrors.LineHeld;
            }

            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            return SponsorErrors.OrderEmpty;
        }

        if (rows.Count > 500)
        {
            return SponsorErrors.OrderTooLarge;
        }

        Guid employee = SpnRules.Employee(currentUser);
        string number = await DocumentNumbering.NextAsync(db, "spn", DisbursementOrder.NumberSequence, DisbursementOrder.NumberPrefix, 6, ct);
        Result<DisbursementOrder> created = DisbursementOrder.Create(
            number, sponsorship.Id, sponsorship.FundId, kind, rows.Sum(r => r.Due.Amount), command.Notes, employee);
        if (created.IsFailure)
        {
            return created.Error;
        }

        DisbursementOrder order = created.Value!;
        db.DisbursementOrders.Add(order);
        foreach (SpnDueFunded row in rows)
        {
            SpnDue due = row.Due;
            Result<OrderLine> line = OrderLine.Create(
                order.Id, due.AssignmentId!.Value, due.NeedId!.Value, sponsorship.Id, due.FamilyId, due.RecipientSupplierId, due.BeneficiaryId, due.Day,
                kind == OrderKind.Goods ? due.Quantity : null, kind == OrderKind.Goods ? due.ItemId : null,
                kind == OrderKind.Goods ? due.WarehouseId : null, due.Amount, row.FundedBy!.Value, due.MemberId);
            if (line.IsFailure)
            {
                return line.Error;
            }

            db.OrderLines.Add(line.Value!);
        }

        SpnRules.Record(db, SpnSubject.Order, order.Id, sponsorship.Id, null, "prepared",
            $"أُعدّ أمر الصرف {number} ({rows.Count} بند، {order.Total:0.##})", employee, timeProvider);
        await db.SaveChangesAsync(ct);
        return order.Id;
    }
}

internal sealed class CancelSpnOrderHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelSpnOrderCommand>
{
    public async Task<Result> HandleAsync(CancelSpnOrderCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "DisbursementOrders", [command.Id], ct);
        DisbursementOrder? order = await db.DisbursementOrders.FirstOrDefaultAsync(o => o.Id == command.Id, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        Result cancelled = order.Cancel(command.Reason);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        foreach (OrderLine line in await db.OrderLines.Where(l => l.OrderId == order.Id).ToListAsync(ct))
        {
            line.Release();
        }

        Guid employee = SpnRules.Employee(currentUser);
        SpnRules.Record(db, SpnSubject.Order, order.Id, order.SponsorshipId, null, "cancelled",
            $"أُلغي أمر الصرف {order.Number}: {command.Reason.Trim()}", employee, timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>APPROVALS-REMOVED: «تنفيذ» a Prepared order in one action (SponsorOrders.Prepare); an order approved before
/// the change executes the same way. Executes the order. Cash: under the fund key, the fund balance (received − spent) must cover the total.
/// Goods: one Draft stock issue per (family, person, warehouse) is asked of Inventory (outbox, idempotent per group).</summary>
internal sealed class ExecuteSpnOrderHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IPartyBalanceReader partyBalances,
    ISponsorshipPosting posting, ISupplierDirectory suppliers)
    : ICommandHandler<ExecuteSpnOrderCommand>
{
    public async Task<Result> HandleAsync(ExecuteSpnOrderCommand command, CancellationToken ct)
    {
        // PTY decision 14: an account picked = post the expense at once, which needs Finance.Transactions.Submit.
        if (command.AccountId is not null && !currentUser.HasPermission(FinancePermissions.Transactions.Submit))
        {
            return SponsorErrors.PostNotPermitted;
        }

        OrderChargeChoice choice;
        switch (command.Choice?.Trim())
        {
            case null or "" or "Own":
                choice = OrderChargeChoice.Own;
                break;
            case "AssociationPaysRest":
                choice = OrderChargeChoice.AssociationPaysRest;
                break;
            default:
                return SponsorErrors.ChargeChoiceInvalid;
        }

        if (choice == OrderChargeChoice.AssociationPaysRest)
        {
            if (!currentUser.HasPermission(BeneficiariesPermissions.SponsorOrders.ChargeAssociation))
            {
                return SponsorErrors.ChargeAssociationNotPermitted;
            }

            if (string.IsNullOrWhiteSpace(command.Reason))
            {
                return SponsorErrors.ChargeReasonRequired;
            }
        }

        await SpnRules.LockAsync(db, "DisbursementOrders", [command.Id], ct);
        DisbursementOrder? order = await db.DisbursementOrders.FirstOrDefaultAsync(o => o.Id == command.Id, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        if (order.Status is not (OrderStatus.Prepared or OrderStatus.Approved))
        {
            return SponsorErrors.OrderNotApproved;
        }

        Guid employee = SpnRules.Employee(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        if (order.Status == OrderStatus.Prepared)
        {
            Result approved = order.Approve(employee, now);
            if (approved.IsFailure)
            {
                return approved;
            }
        }

        await AdvisoryLock.AcquireXactAsync(db, [SpnFunds.KeyFor(order.FundId)], ct);
        decimal balance = 0;
        SpnChargePlan? plan = null;
        List<OrderLine> live = [];
        if (order.Kind == OrderKind.Cash)
        {
            // PTY phase 2 (decisions 12-13): the money comes from the sponsors' pockets in this fund, never from the fund
            // as a whole. A shortfall is refused here; phase 3 lets the user have the association pay the rest.
            live = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id && l.IsLiveLine).ToListAsync(ct);

            // PTY rule 10: no new money out of an inactive sponsor or a closed party account - refused before any charge.
            Result payers = await CheckPayersAsync(order.SponsorshipId, ct);
            if (payers.IsFailure)
            {
                return payers;
            }

            plan = await SpnCharges.PlanAsync(db, partyBalances, order, live, ct,
                withAssociation: choice == OrderChargeChoice.AssociationPaysRest);
            if (plan.Shortfall > 0)
            {
                if (choice == OrderChargeChoice.Own)
                {
                    return SponsorErrors.PocketsInsufficient(plan.Shortfall, plan.Available);
                }

                // PTY phase 3 (decision 12): the association's money in this same fund pays the rest. Posted at once, a fund that
                // lacks it is Finance's question (association_docs#157: the general fund may add it) - unless orders waiting to be
                // posted hold some of the money: Finance can't see that, and theirs would be spent.
                if (plan.AssociationAccountId is null
                    || plan.Shortfall > plan.AssociationAvailable && (command.AccountId is null || plan.AssociationHeld > 0))
                {
                    return SponsorErrors.AssociationInsufficient(plan.Shortfall, plan.AssociationAvailable);
                }
            }
            else
            {
                choice = OrderChargeChoice.Own;
            }

            balance = plan.Available + (choice == OrderChargeChoice.AssociationPaysRest ? Math.Max(plan.AssociationAvailable, plan.Shortfall) : 0);
        }
        else
        {
            choice = OrderChargeChoice.Own;
        }

        if (order.Kind == OrderKind.Goods)
        {
            List<OrderLine> lines = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id).ToListAsync(ct);
            DateOnly today = OrganizationCalendar.Today(timeProvider);
            foreach (IGrouping<(Guid? FamilyId, Guid? RecipientSupplierId, Guid? BeneficiaryId, Guid Warehouse), OrderLine> group
                in lines.GroupBy(l => (l.FamilyId, l.RecipientSupplierId, l.BeneficiaryId, Warehouse: l.WarehouseId!.Value)))
            {
                List<ProgramGoodsIssueLine> items = [.. group.GroupBy(l => l.ItemId!.Value)
                    .Select(g => new ProgramGoodsIssueLine(g.Key, g.Sum(l => l.Quantity ?? 0)))];
                db.Outbox().Enqueue(new ProgramGoodsIssueRequested(
                    Guid.CreateVersion7(), timeProvider.GetUtcNow(), order.SponsorshipId, order.Id, order.Number,
                    SpnDisbursement.IssueGroup(order.Id, group.Key.FamilyId, group.Key.RecipientSupplierId, group.Key.BeneficiaryId, group.Key.Warehouse),
                    group.Key.FamilyId ?? Guid.Empty, group.Key.BeneficiaryId, group.Key.Warehouse, today, items, SpnDisbursement.IssueRefType,
                    group.Key.RecipientSupplierId));
            }
        }

        Result executed = order.Execute(employee, balance, choice,
            choice == OrderChargeChoice.AssociationPaysRest ? command.Reason : null, now);
        if (executed.IsFailure)
        {
            return executed;
        }

        if (order.Kind == OrderKind.Cash)
        {
            // INT-1: the cash paid out reaches Finance as a Draft expense on the same fund (account chosen there).
            var lineById = live.ToDictionary(l => l.Id);
            List<SponsorOrderCharge> charges = [];
            foreach (SpnDraw draw in plan!.Draws)
            {
                OrderLine line = lineById[draw.OrderLineId];
                Result<OrderCharge> charge = OrderCharge.Create(order.Id, line.Id, OrderPayerKind.Member, draw.SupplierId,
                    draw.AccountId, order.FundId, draw.SponsorshipId, draw.Amount, line.FamilyId, line.RecipientSupplierId);
                if (charge.IsFailure)
                {
                    return charge.Error;
                }

                OrderCharge added = charge.Value!;
                db.OrderCharges.Add(added);
                charges.Add(new SponsorOrderCharge(line.Id, draw.SupplierId, draw.SponsorshipId, added.Amount));
            }

            if (choice == OrderChargeChoice.AssociationPaysRest)
            {
                foreach ((Guid lineId, decimal rest) in plan.Uncovered.OrderBy(u => u.Key))
                {
                    OrderLine line = lineById[lineId];
                    Result<OrderCharge> charge = OrderCharge.Create(order.Id, line.Id, OrderPayerKind.Association, null,
                        plan.AssociationAccountId!.Value, order.FundId, null, rest, line.FamilyId, line.RecipientSupplierId);
                    if (charge.IsFailure)
                    {
                        return charge.Error;
                    }

                    OrderCharge added = charge.Value!;
                    db.OrderCharges.Add(added);
                    charges.Add(new SponsorOrderCharge(line.Id, null, null, added.Amount));
                }
            }

            List<SponsorOrderPayee> payees = [.. live.Where(l => l.FamilyId is not null && l.Amount > 0)
                .Select(l => new SponsorOrderPayee(l.Id, l.FamilyId!.Value, l.Amount))];
            List<Guid?> families = [.. live.Select(l => l.FamilyId).Distinct()];
            List<Guid?> recipients = [.. live.Select(l => l.RecipientSupplierId).Distinct()];
            string sponsorshipNumber = await db.Sponsorships.Where(s => s.Id == order.SponsorshipId).Select(s => s.Number).FirstAsync(ct);
            var executedEvent = new SponsorOrderExecuted(Guid.CreateVersion7(), timeProvider.GetUtcNow(), order.Id, order.Number,
                order.SponsorshipId, sponsorshipNumber, order.FundId, order.Total, OrganizationCalendar.Today(timeProvider),
                families.Count == 1 ? families[0] : null, recipients.Count == 1 ? recipients[0] : null, live.Count)
            {
                Charges = charges,
                Payees = payees,
            };
            if (command.AccountId is { } accountId)
            {
                // Decision 14: posted in this same transaction - a refusal (short account or fund) fails the whole execute.
                Result<Guid> posted = await posting.PostOrderAsync(db, executedEvent, accountId, employee,
                    command.Consent is { } c ? new FundConsent(c.Missing, c.FromGeneral, c.GeneralBelowZero) : null, ct);
                if (posted.IsFailure)
                {
                    return posted.Error;
                }
            }

            db.Outbox().Enqueue(executedEvent);
        }

        SpnRules.Record(db, SpnSubject.Order, order.Id, order.SponsorshipId, null, "executed", $"نُفّذ أمر الصرف {order.Number}", employee, timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>PTY rule 10: every active sponsor of the order's sponsorship (the ones its charges may draw on) must be active,
    /// and his party account (if opened) not closed. A confirmed payment from an inactive sponsor is kept (a Finance Draft);
    /// an execute, which spends, is refused.</summary>
    private async Task<Result> CheckPayersAsync(Guid sponsorshipId, CancellationToken ct)
    {
        Guid[] supplierIds = [.. await db.SponsorshipMembers.AsNoTracking()
            .Where(m => m.SponsorshipId == sponsorshipId && m.Status == MemberStatus.Active)
            .Select(m => m.SupplierId).Distinct().ToListAsync(ct)];
        if (supplierIds.Length == 0)
        {
            return Result.Success();
        }

        if ((await suppliers.GetAsync(supplierIds, ct)).Any(s => !s.IsActive))
        {
            return SponsorErrors.SponsorInactive;
        }

        return (await partyBalances.GetSponsorAccountsAsync(supplierIds, ct)).Any(a => a.Closed)
            ? SponsorErrors.SponsorAccountClosed
            : Result.Success();
    }
}

/// <summary>Confirms one line of an Executed order: delivered (a proof file) or not received (a note). A goods line waits for
/// its stock issue to be submitted. The order completes when every line is confirmed.</summary>
internal sealed class ConfirmSpnOrderLineHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IFileStorage fileStorage, IProgramIssueReader issues)
    : ICommandHandler<ConfirmSpnOrderLineCommand>
{
    private static readonly string[] Allowed = [".jpg", ".jpeg", ".png", ".pdf"];

    public async Task<Result> HandleAsync(ConfirmSpnOrderLineCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "DisbursementOrders", [command.OrderId], ct);
        DisbursementOrder? order = await db.DisbursementOrders.FirstOrDefaultAsync(o => o.Id == command.OrderId, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        if (order.Status != OrderStatus.Executed)
        {
            return SponsorErrors.OrderNotExecuted;
        }

        OrderLine? line = await db.OrderLines.FirstOrDefaultAsync(l => l.Id == command.LineId && l.OrderId == order.Id, ct);
        if (line is null)
        {
            return SponsorErrors.LineNotFound;
        }

        if (line.Delivery != DeliveryStatus.Pending)
        {
            return SponsorErrors.LineConfirmed;
        }

        if (order.Kind == OrderKind.Goods)
        {
            Guid group = SpnDisbursement.IssueGroup(order.Id, line.FamilyId, line.RecipientSupplierId, line.BeneficiaryId, line.WarehouseId!.Value);
            ProgramIssueRef? issue = (await issues.GetByTypeAsync(SpnDisbursement.IssueRefType, [group], ct)).FirstOrDefault();
            if (issue?.Status != "Submitted")
            {
                return SponsorErrors.IssueNotSubmitted;
            }
        }

        Guid employee = SpnRules.Employee(currentUser);
        PendingFileWrite? pending = null;
        Guid? fileId = null;
        string? fileName = null;
        if (command.Delivered)
        {
            if (command.Content is null || command.FileName is null)
            {
                return SponsorErrors.ProofRequired;
            }

            string extension = Path.GetExtension(command.FileName).ToLowerInvariant();
            if (!Allowed.Contains(extension) || !FileSignatures.Matches(extension, command.Content))
            {
                return SponsorErrors.ProofRequired;
            }

            pending = await fileStorage.WriteTempAsync("Spn", "OrderLine", line.Id, extension, command.Content, ct);
            fileId = Guid.Parse(Path.GetFileNameWithoutExtension(pending.Value.RelativePath));
            fileName = Path.GetFileName(command.FileName);
        }

        Result confirmed = line.Confirm(command.Delivered, fileId, fileName, command.Note, employee, timeProvider.GetUtcNow().UtcDateTime);
        if (confirmed.IsFailure)
        {
            if (pending is not null)
            {
                await fileStorage.DeleteAsync(pending.Value, ct);
            }

            return confirmed;
        }

        bool allDone = !await db.OrderLines.AnyAsync(l => l.OrderId == order.Id && l.Id != line.Id && l.Delivery == DeliveryStatus.Pending, ct);
        if (allDone)
        {
            order.Complete();
        }

        SpnRules.Record(db, SpnSubject.Order, order.Id, order.SponsorshipId, line.FamilyId, command.Delivered ? "delivered" : "not-received",
            command.Delivered ? $"سُلّم بند من أمر الصرف {order.Number}" : $"لم يُستلم بند من أمر الصرف {order.Number}: {command.Note?.Trim()}",
            employee, timeProvider, line.RecipientSupplierId);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            if (pending is not null)
            {
                await fileStorage.DeleteAsync(pending.Value, ct);
            }

            throw;
        }

        if (pending is not null)
        {
            fileStorage.Commit(pending.Value);
        }

        return Result.Success();
    }
}

// ---------- reads ----------

internal sealed class GetSpnOrdersHandler(BeneficiariesDbContext db, IFundDirectory funds, ICurrentUser currentUser, IPartyBalanceReader partyBalances)
    : IQueryHandler<GetSpnOrdersQuery, IReadOnlyList<SpnOrderSummary>>
{
    public async Task<Result<IReadOnlyList<SpnOrderSummary>>> HandleAsync(GetSpnOrdersQuery query, CancellationToken ct)
    {
        IQueryable<DisbursementOrder> rows = db.DisbursementOrders.AsNoTracking();
        if (query.SponsorshipId is { } sponsorshipId)
        {
            rows = rows.Where(o => o.SponsorshipId == sponsorshipId);
        }

        if (query.FundId is { } fundId)
        {
            rows = rows.Where(o => o.FundId == fundId);
        }

        if (query.Status is not null && SpnRules.TryParse(query.Status, out OrderStatus status))
        {
            rows = rows.Where(o => o.Status == status);
        }

        if (query.Kind is not null && SpnRules.TryParse(query.Kind, out OrderKind kind))
        {
            rows = rows.Where(o => o.Kind == kind);
        }

        PagedList<DisbursementOrder> page = await rows.OrderByDescending(o => o.CreatedAtUtc).ThenByDescending(o => o.Number).ThenBy(o => o.Id)
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        List<SpnOrderSummary> items = await SpnOrderReads.SummariesAsync(db, funds, currentUser, partyBalances, page, ct);
        return new PagedList<SpnOrderSummary>(items, page.TotalCount);
    }
}

internal sealed class GetSpnOrderHandler(
    BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, IProductDirectory products, IWarehouseDirectory warehouses,
    IProgramIssueReader issues, ICurrentUser currentUser, IPartyBalanceReader partyBalances)
    : IQueryHandler<GetSpnOrderQuery, SpnOrderDetail>
{
    public async Task<Result<SpnOrderDetail>> HandleAsync(GetSpnOrderQuery query, CancellationToken ct)
    {
        DisbursementOrder? order = await db.DisbursementOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.Id, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        SpnOrderSummary summary = (await SpnOrderReads.SummariesAsync(db, funds, currentUser, partyBalances, [order], ct))[0];
        List<OrderLine> lines = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id)
            .OrderBy(l => l.DueDate).ThenBy(l => l.Id).ToListAsync(ct);
        Guid[] needIds = [.. lines.Select(l => l.NeedId).Distinct()];
        Dictionary<Guid, SpnNeedRef> needs = await db.SponsorNeeds.AsNoTracking().Where(n => needIds.Contains(n.Id))
            .Select(n => new SpnNeedRef(n.Id, n.Number, n.TitleAr)).ToDictionaryAsync(n => n.Id, ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, needIds, ct);
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(db, suppliers, lines.Select(l => (l.FamilyId, l.RecipientSupplierId)), ct);
        Dictionary<Guid, string> people = await SpnOrderReads.PeopleAsync(db, lines.Select(l => l.BeneficiaryId), ct);
        Dictionary<Guid, string> members = await SpnOrderReads.MemberNamesAsync(db, suppliers, lines.Select(l => l.MemberId), ct);
        Guid[] itemIds = [.. lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct()];
        Dictionary<Guid, string> itemNames = itemIds.Length == 0 ? [] : (await products.GetAsync(itemIds, ct)).ToDictionary(p => p.Id, p => p.NameAr);
        Dictionary<Guid, string> warehouseNames = order.Kind == OrderKind.Goods
            ? (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr)
            : [];
        Dictionary<Guid, ProgramIssueRef> issueOf = [];
        if (order.Kind == OrderKind.Goods && order.IsSpent)
        {
            var groupOf = lines.ToDictionary(
                l => l.Id, l => SpnDisbursement.IssueGroup(order.Id, l.FamilyId, l.RecipientSupplierId, l.BeneficiaryId, l.WarehouseId!.Value));
            var refs = (await issues.GetByTypeAsync(SpnDisbursement.IssueRefType, [.. groupOf.Values.Distinct()], ct)).ToDictionary(r => r.GroupId);
            issueOf = groupOf.Where(g => refs.ContainsKey(g.Value)).ToDictionary(g => g.Key, g => refs[g.Value]);
        }

        List<SpnOrderLineItem> items = [.. lines.Select(l =>
        {
            SpnNeedRef? need = needs.GetValueOrDefault(l.NeedId);
            ProgramIssueRef? issue = issueOf.GetValueOrDefault(l.Id);
            return new SpnOrderLineItem(
                l.Id, l.AssignmentId, l.NeedId, need?.Number, need is null ? null : hidden.Contains(need.Id) ? SpnReads.HiddenTitle : need.TitleAr, l.FamilyId, recipients.FamilyNumber(l.FamilyId), recipients.FamilyName(l.FamilyId), l.BeneficiaryId,
                l.BeneficiaryId is { } b ? people.GetValueOrDefault(b) : null, l.DueDate, l.Amount, l.Quantity, l.ItemId,
                l.ItemId is { } i ? itemNames.GetValueOrDefault(i) : null, l.WarehouseId,
                l.WarehouseId is { } w ? warehouseNames.GetValueOrDefault(w) : null, l.FundedBy.ToString(), l.MemberId,
                l.MemberId is { } m ? members.GetValueOrDefault(m) : null, l.Delivery.ToString(), l.ProofFileName, l.DeliveryNote, l.ConfirmedBy,
                l.ConfirmedAtUtc, issue?.Number, issue?.Status, recipients.Of(l.FamilyId, l.RecipientSupplierId));
        })];
        return new SpnOrderDetail(summary, order.Notes, order.FundBalanceAtExecution, items);
    }
}

internal sealed class GetSpnOrderLineProofHandler(BeneficiariesDbContext db, IFileStorage fileStorage)
    : IQueryHandler<GetSpnOrderLineProofQuery, SpnProofFile>
{
    public async Task<Result<SpnProofFile>> HandleAsync(GetSpnOrderLineProofQuery query, CancellationToken ct)
    {
        OrderLine? line = await db.OrderLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == query.LineId && l.OrderId == query.OrderId, ct);
        if (line?.ProofFileId is not { } fileId || line.ProofFileName is null)
        {
            return SponsorErrors.LineNotFound;
        }

        string extension = Path.GetExtension(line.ProofFileName).ToLowerInvariant();
        string fullPath = fileStorage.ResolveFullPath(Path.Combine("Spn", "OrderLine", line.Id.ToString(), $"{fileId}{extension}"));
        if (!File.Exists(fullPath))
        {
            return SponsorErrors.LineNotFound;
        }

        return new SpnProofFile(line.ProofFileName, FileSignatures.ContentTypeFor(extension), fullPath);
    }
}

internal static class SpnOrderReads
{
    public static async Task<Dictionary<Guid, (string Number, string NameAr)>> FamiliesAsync(
        BeneficiariesDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        Guid[] all = [.. ids.Distinct()];
        return all.Length == 0
            ? []
            : (await db.Families.AsNoTracking().Where(f => all.Contains(f.Id)).Select(f => new { f.Id, f.FamilyNumber, f.NameAr }).ToListAsync(ct))
                .ToDictionary(f => f.Id, f => (f.FamilyNumber, f.NameAr));
    }

    public static async Task<Dictionary<Guid, string>> PeopleAsync(BeneficiariesDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] all = [.. ids.Where(i => i is not null).Select(i => i!.Value).Distinct()];
        return all.Length == 0
            ? []
            : await db.Beneficiaries.AsNoTracking().Where(b => all.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
    }

    public static async Task<Dictionary<Guid, string>> MemberNamesAsync(
        BeneficiariesDbContext db, ISupplierDirectory suppliers, IEnumerable<Guid?> memberIds, CancellationToken ct)
    {
        Guid[] all = [.. memberIds.Where(i => i is not null).Select(i => i!.Value).Distinct()];
        if (all.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, Guid> supplierOf = await db.SponsorshipMembers.AsNoTracking().Where(m => all.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.SupplierId, ct);
        var names = (await suppliers.GetAsync([.. supplierOf.Values.Distinct()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        return supplierOf.Where(p => names.ContainsKey(p.Value)).ToDictionary(p => p.Key, p => names[p.Value]);
    }

    public static async Task<List<SpnDueRow>> DueRowsAsync(
        BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser,
        IReadOnlyList<SpnDueFunded> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] spsIds = [.. rows.Select(r => r.Due.SponsorshipId).Distinct()];
        Dictionary<Guid, SpnNeedRef> sponsorships = await db.Sponsorships.AsNoTracking().Where(s => spsIds.Contains(s.Id))
            .Select(s => new SpnNeedRef(s.Id, s.Number, s.NameAr)).ToDictionaryAsync(s => s.Id, ct);
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(db, suppliers, rows.Select(r => (r.Due.FamilyId, r.Due.RecipientSupplierId)), ct);
        Dictionary<Guid, string> people = await PeopleAsync(db, rows.Select(r => r.Due.BeneficiaryId), ct);
        Dictionary<Guid, string> members = await MemberNamesAsync(db, suppliers, rows.Select(r => r.Due.MemberId), ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, rows.Select(r => r.Due.NeedId!.Value), ct);
        return [.. rows.Select(r =>
        {
            SpnDue d = r.Due;
            SpnNeedRef sps = sponsorships[d.SponsorshipId];
            return new SpnDueRow(
                d.SponsorshipId, sps.Number, sps.TitleAr, r.FundId, d.AssignmentId!.Value, d.NeedId!.Value, d.NeedNumber, SpnReportRules.Title(d, hidden), d.FamilyId,
                recipients.FamilyNumber(d.FamilyId), recipients.FamilyName(d.FamilyId), d.BeneficiaryId, d.BeneficiaryId is { } b ? people.GetValueOrDefault(b) : null, d.Day,
                r.Kind.ToString(), d.Amount, r.Kind == OrderKind.Goods ? d.Quantity : null, r.Kind == OrderKind.Goods ? d.ItemId : null,
                r.Kind == OrderKind.Goods ? d.WarehouseId : null, d.MemberId, d.MemberId is { } m ? members.GetValueOrDefault(m) : null,
                r.FundedBy?.ToString() ?? "Held", d.IsCashAlternative, recipients.Of(d.FamilyId, d.RecipientSupplierId));
        })];
    }

    /// <summary>PTY close-out B: <c>FinanceState</c> of an executed (or completed) cash order's expense - one state read for the page;
    /// null before execution and for a goods order (no Finance document).</summary>
    public static async Task<List<SpnOrderSummary>> SummariesAsync(
        BeneficiariesDbContext db, IFundDirectory funds, ICurrentUser currentUser, IPartyBalanceReader partyBalances,
        IReadOnlyList<DisbursementOrder> orders, CancellationToken ct)
    {
        if (orders.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. orders.Select(o => o.Id)];
        var counts = await db.OrderLines.AsNoTracking().Where(l => ids.Contains(l.OrderId))
            .GroupBy(l => l.OrderId).Select(g => new { g.Key, Lines = g.Count(), Confirmed = g.Count(l => l.Delivery != DeliveryStatus.Pending) })
            .ToDictionaryAsync(x => x.Key, ct);
        Guid[] spsIds = [.. orders.Select(o => o.SponsorshipId).Distinct()];
        var sponsorships = await db.Sponsorships.AsNoTracking().Where(s => spsIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Number, s.NameAr }).ToDictionaryAsync(s => s.Id, ct);
        var fundNames = (await funds.GetAsync([.. orders.Select(o => o.FundId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.NameAr);
        bool executor = currentUser.HasPermission(BeneficiariesPermissions.SponsorOrders.Prepare);
        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states = await SpnFinanceStates.ReadAsync(
            partyBalances,
            orders.Where(o => o.Kind == OrderKind.Cash && o.Status is OrderStatus.Executed or OrderStatus.Completed).Select(o => o.Id),
            ct);
        return [.. orders.Select(o =>
        {
            var sps = sponsorships.GetValueOrDefault(o.SponsorshipId);
            var count = counts.GetValueOrDefault(o.Id);
            return new SpnOrderSummary(
                o.Id, o.Number, o.SponsorshipId, sps?.Number ?? "—", sps?.NameAr ?? "—", o.FundId, fundNames.GetValueOrDefault(o.FundId),
                o.Kind.ToString(), o.Status.ToString(), o.Total, count?.Lines ?? 0, count?.Confirmed ?? 0, o.PreparedBy, o.CreatedAtUtc,
                o.ApprovedBy, o.ApprovedAtUtc, o.ExecutedBy, o.ExecutedAtUtc, o.CancelReason,
                executor && o.Status == OrderStatus.Prepared, SpnFinanceStates.Name(states, o.Id));
        })];
    }
}

/// <summary>An id with its number and Arabic name (a need or a sponsorship).</summary>
internal sealed record SpnNeedRef(Guid Id, string Number, string TitleAr);
