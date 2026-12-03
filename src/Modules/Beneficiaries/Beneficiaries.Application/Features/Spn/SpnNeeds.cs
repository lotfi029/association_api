using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

// ---------- input rules ----------

internal sealed class SpnNeedInputValidator : AbstractValidator<SpnNeedInput>
{
    public SpnNeedInputValidator()
    {
        RuleFor(x => x.TitleAr).NotEmpty().WithMessage("عنوان الاحتياج مطلوب.").MaximumLength(200).WithMessage("العنوان 200 حرف على الأكثر.");
        RuleFor(x => x.Kind).Must(v => SpnRules.TryParse<SponsorNeedKind>(v, out _)).WithMessage("النوع مرة واحدة أو متكرر.");
        RuleFor(x => x.Nature).Must(v => SpnRules.TryParse<SponsorNeedNature>(v, out _)).WithMessage("الطبيعة نقدي أو عيني.");
        RuleFor(x => x.PriceSource).Must(v => SpnRules.TryParse<PriceSource>(v, out _)).WithMessage("مصدر السعر يدوي أو المخزون.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class SpnCostInputValidator : AbstractValidator<SpnCostInput>
{
    public SpnCostInputValidator()
    {
        RuleFor(x => x.Quantity).InclusiveBetween(0.001m, 1_000_000m).When(x => x.Quantity is not null).WithMessage("الكمية بين 0.001 و1000000.");
        RuleFor(x => x.UnitPrice).InclusiveBetween(0m, 10_000_000m).When(x => x.UnitPrice is not null).WithMessage("سعر الوحدة بين 0 و10000000.");
        RuleFor(x => x.Amount).InclusiveBetween(0.01m, 10_000_000m).When(x => x.Amount is not null).WithMessage("المبلغ بين 0.01 و10000000.");
    }
}

internal sealed class CreateSpnNeedValidator : AbstractValidator<CreateSpnNeedCommand>
{
    public CreateSpnNeedValidator()
    {
        RuleFor(x => x.Need).NotNull().SetValidator(new SpnNeedInputValidator());
        RuleFor(x => x.Cost!).SetValidator(new SpnCostInputValidator()).When(x => x.Cost is not null);
        RuleFor(x => x.CashAlternative!).SetValidator(new SpnCostInputValidator()).When(x => x.CashAlternative is not null);
    }
}

internal sealed class UpdateSpnNeedValidator : AbstractValidator<UpdateSpnNeedCommand>
{
    public UpdateSpnNeedValidator()
    {
        RuleFor(x => x.Need).NotNull().SetValidator(new SpnNeedInputValidator());
        RuleFor(x => x.Cost!).SetValidator(new SpnCostInputValidator()).When(x => x.Cost is not null);
        RuleFor(x => x.CashAlternative!).SetValidator(new SpnCostInputValidator()).When(x => x.CashAlternative is not null);
    }
}

internal sealed record SpnNeedFields(
    Guid? BeneficiaryId, Guid? NeedLineId, string TitleAr, SponsorNeedKind Kind, SponsorNeedNature Nature, Guid? DurationTypeId,
    DateOnly DueDate, DateOnly? EndDate, Guid? ItemId, Guid? WarehouseId, PriceSource PriceSource, string? Notes);

/// <summary>SPN: the checks a need's fields pass at create and edit (recipient, person, need line, duration, item). The
/// recipient is a family or (SPN-R) a sponsor; a sponsor need has no person and no need line.</summary>
internal sealed class SpnNeedChecks(
    BeneficiariesDbContext db, IFamilyDirectory families, INeedLineDirectory needLines, ICurrentUser currentUser, IProductDirectory products,
    ISupplierDirectory suppliers)
{
    /// <param name="recipientIsNew">True at create: a sponsor recipient must be active then; a draft edit keeps an inactive one (A3).</param>
    public async Task<Result<SpnNeedFields>> CheckAsync(
        Guid? familyId, Guid? recipientSupplierId, SpnNeedInput input, bool recipientIsNew, CancellationToken ct)
    {
        if (familyId is null == recipientSupplierId is null)
        {
            return SponsorErrors.RecipientRequired;
        }

        if (recipientSupplierId is { } supplierId)
        {
            if (input.BeneficiaryId is not null || input.NeedLineId is not null)
            {
                return SponsorErrors.SponsorRecipientNoPerson;
            }

            Result recipient = await SpnSponsors.CheckRecipientAsync(suppliers, supplierId, recipientIsNew, ct);
            if (recipient.IsFailure)
            {
                return recipient.Error;
            }
        }
        else
        {
            Guid family = familyId!.Value;
            FamilyLinkState link = await FamilyLinkGuard.CheckAsync(db, families, family, ct);
            if (link == FamilyLinkState.NotFound)
            {
                return SponsorErrors.FamilyNotFound;
            }

            if (link != FamilyLinkState.Ok)
            {
                return SponsorErrors.FamilyInactive;
            }

            if (input.BeneficiaryId is { } person
                && await BeneficiaryLinkGuard.CheckAsync(db, families, person, family, ct) != BeneficiaryLinkState.Ok)
            {
                return SponsorErrors.BeneficiaryNotInFamily;
            }

            if (input.NeedLineId is { } line && await needLines.CheckAsync(line, family, currentUser.HasHealth(), ct) != NeedLineCheck.Ok)
            {
                return SponsorErrors.NeedLineNotFound;
            }
        }

        SpnRules.TryParse(input.Kind, out SponsorNeedKind kind);
        SpnRules.TryParse(input.Nature, out SponsorNeedNature nature);
        SpnRules.TryParse(input.PriceSource, out PriceSource priceSource);
        if (kind == SponsorNeedKind.Repeating)
        {
            if (input.DurationTypeId is not { } durationId)
            {
                return SponsorErrors.DurationTypeNotFound;
            }

            DurationType? duration = await db.DurationTypes.AsNoTracking().FirstOrDefaultAsync(d => d.Id == durationId, ct);
            if (duration is null)
            {
                return SponsorErrors.DurationTypeNotFound;
            }

            if (!duration.IsActive)
            {
                return SponsorErrors.DurationTypeInactive;
            }
        }

        if (nature == SponsorNeedNature.Goods)
        {
            if (input.ItemId is not { } itemId || input.WarehouseId is null)
            {
                return SponsorErrors.ItemRequired;
            }

            ProductRef? item = (await products.GetAsync([itemId], ct)).FirstOrDefault();
            if (item is null || !item.IsActive)
            {
                return SponsorErrors.ItemNotFound;
            }
        }

        return new SpnNeedFields(
            input.BeneficiaryId, input.NeedLineId, input.TitleAr, kind, nature, kind == SponsorNeedKind.Repeating ? input.DurationTypeId : null,
            input.DueDate, input.EndDate, nature == SponsorNeedNature.Goods ? input.ItemId : null,
            nature == SponsorNeedNature.Goods ? input.WarehouseId : null, priceSource, input.Notes);
    }
}

// ---------- commands ----------

internal sealed class CreateSpnNeedHandler(
    BeneficiariesDbContext db, IFamilyDirectory families, INeedLineDirectory needLines, ICurrentUser currentUser, IProductDirectory products,
    IStockAvailabilityReader stock, ISupplierDirectory suppliers, TimeProvider timeProvider) : ICommandHandler<CreateSpnNeedCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSpnNeedCommand command, CancellationToken ct)
    {
        Result<SpnNeedFields> fields = await new SpnNeedChecks(db, families, needLines, currentUser, products, suppliers)
            .CheckAsync(command.FamilyId, command.RecipientSupplierId, command.Need, true, ct);
        if (fields.IsFailure)
        {
            return fields.Error;
        }

        Guid employee = SpnRules.Employee(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        SpnNeedFields f = fields.Value!;
        string number = await DocumentNumbering.NextAsync(db, "spn", SponsorNeed.NumberSequence, SponsorNeed.NumberPrefix, 6, ct);
        Result<SponsorNeed> created = SponsorNeed.Create(
            number, command.FamilyId, command.RecipientSupplierId, f.BeneficiaryId, f.NeedLineId, f.TitleAr, f.Kind, f.Nature, f.DurationTypeId, f.DueDate, f.EndDate,
            f.ItemId, f.WarehouseId, f.PriceSource, f.Notes, employee).AddTo(db.SponsorNeeds);
        if (created.IsFailure)
        {
            return created.Error;
        }

        SponsorNeed need = created.Value!;
        foreach ((SpnCostInput? input, NeedCostKind kind) in new[] { (command.Cost, NeedCostKind.Cost), (command.CashAlternative, NeedCostKind.CashAlternative) })
        {
            if (input is null)
            {
                continue;
            }

            Result<NeedCost> cost = await SpnRules.BuildCostAsync(need, input, kind, need.DueDate, null, employee, now, products, stock, ct);
            if (cost.IsFailure)
            {
                return cost.Error;
            }

            db.NeedCosts.Add(cost.Value!);
        }

        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "created", "أُنشئ الاحتياج", employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return need.Id;
    }
}

internal sealed class UpdateSpnNeedHandler(
    BeneficiariesDbContext db, IFamilyDirectory families, INeedLineDirectory needLines, ICurrentUser currentUser, IProductDirectory products,
    IStockAvailabilityReader stock, ISupplierDirectory suppliers, TimeProvider timeProvider) : ICommandHandler<UpdateSpnNeedCommand>
{
    private const string ReplacedNote = "استُبدل في المسودة";

    public async Task<Result> HandleAsync(UpdateSpnNeedCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorNeeds", [command.Id], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        if (need.Status != SponsorNeedStatus.Draft)
        {
            return SponsorErrors.NeedNotDraft;
        }

        Result<SpnNeedFields> fields = await new SpnNeedChecks(db, families, needLines, currentUser, products, suppliers)
            .CheckAsync(need.FamilyId, need.RecipientSupplierId, command.Need, false, ct);
        if (fields.IsFailure)
        {
            return fields.Error;
        }

        SpnNeedFields f = fields.Value!;
        bool shapeChanged = need.Nature != f.Nature || need.ItemId != f.ItemId || need.WarehouseId != f.WarehouseId || need.PriceSource != f.PriceSource;
        Result updated = need.Update(
            f.BeneficiaryId, f.NeedLineId, f.TitleAr, f.Kind, f.Nature, f.DurationTypeId, f.DueDate, f.EndDate, f.ItemId, f.WarehouseId,
            f.PriceSource, f.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        Guid employee = SpnRules.Employee(currentUser);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<NeedCost> proposed = await db.NeedCosts.Where(c => c.NeedId == need.Id && c.Status == ChangeStatus.Proposed).ToListAsync(ct);
        foreach ((SpnCostInput? input, NeedCostKind kind) in new[] { (command.Cost, NeedCostKind.Cost), (command.CashAlternative, NeedCostKind.CashAlternative) })
        {
            bool drop = input is not null
                || kind == NeedCostKind.Cost && shapeChanged
                || kind == NeedCostKind.CashAlternative && need.Nature == SponsorNeedNature.Cash;
            if (drop)
            {
                foreach (NeedCost row in proposed.Where(c => c.Kind == kind))
                {
                    row.Decide(false, employee, ReplacedNote, now);
                }
            }

            if (input is null)
            {
                continue;
            }

            Result<NeedCost> cost = await SpnRules.BuildCostAsync(need, input, kind, need.DueDate, null, employee, now, products, stock, ct);
            if (cost.IsFailure)
            {
                return cost.Error;
            }

            db.NeedCosts.Add(cost.Value!);
        }

        // A draft's costs follow its first due date.
        foreach (NeedCost row in proposed.Where(c => c.Status == ChangeStatus.Proposed && c.EffectiveFrom != need.DueDate))
        {
            db.Entry(row).Property(nameof(NeedCost.EffectiveFrom)).CurrentValue = need.DueDate;
        }

        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "updated", "عُدّل الاحتياج", employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SubmitSpnNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SubmitSpnNeedCommand, string>
{
    public async Task<Result<string>> HandleAsync(SubmitSpnNeedCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorNeeds", [command.Id], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        List<NeedCost> proposed = await db.NeedCosts.Where(c => c.NeedId == need.Id && c.Status == ChangeStatus.Proposed).ToListAsync(ct);
        if (need.Status == SponsorNeedStatus.Draft && !proposed.Any(c => c.Kind == NeedCostKind.Cost))
        {
            return SponsorErrors.NeedNoCost;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result submitted = need.Submit(employee);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "submitted", "أُرسل للاعتماد", employee, timeProvider, need.RecipientSupplierId);
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        if (settings.ApprovalLimit > 0 && proposed.All(c => c.Amount <= settings.ApprovalLimit))
        {
            DateTime now = timeProvider.GetUtcNow().UtcDateTime;
            need.Approve(employee, now);
            foreach (NeedCost cost in proposed)
            {
                cost.Decide(true, employee, "اعتماد تلقائي (ضمن حد الاعتماد)", now);
            }

            SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "approved", "اعتُمد تلقائيًا (ضمن حد الاعتماد)", employee, timeProvider, need.RecipientSupplierId);
        }

        await db.SaveChangesAsync(ct);
        return need.Status.ToString();
    }
}

internal sealed class ApproveSpnNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ApproveSpnNeedCommand>
{
    public async Task<Result> HandleAsync(ApproveSpnNeedCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorNeeds", [command.Id], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        if (need.Status != SponsorNeedStatus.PendingApproval)
        {
            return SponsorErrors.NeedNotPending;
        }

        Guid employee = SpnRules.Employee(currentUser);
        if (need.CreatedBy == employee || need.SubmittedBy == employee)
        {
            return SponsorErrors.SelfApproval;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        need.Approve(employee, now);
        foreach (NeedCost cost in await db.NeedCosts.Where(c => c.NeedId == need.Id && c.Status == ChangeStatus.Proposed).ToListAsync(ct))
        {
            cost.Decide(true, employee, command.Note, now);
        }

        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "approved", command.Note ?? "اعتُمد الاحتياج", employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReturnSpnNeedValidator : AbstractValidator<ReturnSpnNeedCommand>
{
    public ReturnSpnNeedValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

/// <summary>Back to Draft: the approver rejecting it, or the person who submitted it withdrawing it.</summary>
internal sealed class ReturnSpnNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReturnSpnNeedCommand>
{
    public async Task<Result> HandleAsync(ReturnSpnNeedCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorNeeds", [command.Id], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        Guid employee = SpnRules.Employee(currentUser);
        if (need.SubmittedBy != employee && !currentUser.HasPermission(BeneficiariesPermissions.SponsorNeeds.Approve))
        {
            return SponsorErrors.NeedNotFound;
        }

        Result returned = need.ReturnToDraft();
        if (returned.IsFailure)
        {
            return returned;
        }

        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "returned", $"أُعيد للمسودة: {command.Reason.Trim()}", employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class EndSpnNeedValidator : AbstractValidator<EndSpnNeedCommand>
{
    public EndSpnNeedValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

internal sealed class EndSpnNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<EndSpnNeedCommand>
{
    public async Task<Result> HandleAsync(EndSpnNeedCommand command, CancellationToken ct)
    {
        if (command.On < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        await SpnRules.LockAsync(db, "SponsorNeeds", [command.Id], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result ended = await SpnLifecycle.EndNeedAsync(db, need, command.On, command.Reason, employee, timeProvider, ct);
        if (ended.IsFailure)
        {
            return ended;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ProposeSpnCostValidator : AbstractValidator<ProposeSpnCostCommand>
{
    public ProposeSpnCostValidator()
    {
        RuleFor(x => x.Kind).Must(v => SpnRules.TryParse<NeedCostKind>(v, out _)).WithMessage("نوع التكلفة تكلفة أو بديل نقدي.");
        RuleFor(x => x.Cost).NotNull().SetValidator(new SpnCostInputValidator());
        RuleFor(x => x.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
    }
}

internal sealed class ProposeSpnCostHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, IStockAvailabilityReader stock, TimeProvider timeProvider)
    : ICommandHandler<ProposeSpnCostCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(ProposeSpnCostCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorNeeds", [command.NeedId], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.NeedId, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        if (need.Status is not (SponsorNeedStatus.Approved or SponsorNeedStatus.Sponsored))
        {
            return need.IsClosed ? SponsorErrors.NeedClosed : SponsorErrors.NeedNotApproved;
        }

        SpnRules.TryParse(command.Kind, out NeedCostKind kind);
        List<NeedCost> costs = await db.NeedCosts.Where(c => c.NeedId == need.Id).ToListAsync(ct);
        if (costs.Any(c => c.Status == ChangeStatus.Proposed))
        {
            return SponsorErrors.CostPending;
        }

        if (command.EffectiveFrom < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast; // a price change applies to coming dues only
        }

        DateOnly? last = costs.Where(c => c.Kind == kind && c.Status == ChangeStatus.Approved).Select(c => (DateOnly?)c.EffectiveFrom).Max();
        if (last is { } l && command.EffectiveFrom <= l)
        {
            return SponsorErrors.CostBeforeLast;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result<NeedCost> cost = await SpnRules.BuildCostAsync(
            need, command.Cost, kind, command.EffectiveFrom, command.Reason, employee, timeProvider.GetUtcNow().UtcDateTime, products, stock, ct);
        if (cost.IsFailure)
        {
            return cost.Error;
        }

        db.NeedCosts.Add(cost.Value!);
        string what = kind == NeedCostKind.Cost ? "التكلفة" : "البديل النقدي";
        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "cost-proposed",
            $"اقتُرح تغيير {what} إلى {cost.Value!.Amount:0.##} من {command.EffectiveFrom.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}: {command.Reason.Trim()}", employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return cost.Value.Id;
    }
}

internal sealed class DecideSpnCostHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<DecideSpnCostCommand>
{
    public async Task<Result> HandleAsync(DecideSpnCostCommand command, CancellationToken ct)
    {
        NeedCost? probe = await db.NeedCosts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == command.CostId, ct);
        if (probe is null)
        {
            return SponsorErrors.CostNotFound;
        }

        await SpnRules.LockAsync(db, "SponsorNeeds", [probe.NeedId], ct);
        NeedCost cost = await db.NeedCosts.FirstAsync(c => c.Id == command.CostId, ct);
        SponsorNeed need = await db.SponsorNeeds.FirstAsync(n => n.Id == cost.NeedId, ct);
        if (need.IsClosed)
        {
            return SponsorErrors.NeedClosed;
        }

        if (need.Status is SponsorNeedStatus.Draft or SponsorNeedStatus.PendingApproval)
        {
            return SponsorErrors.CostNotProposed;
        }

        Guid employee = SpnRules.Employee(currentUser);
        if (cost.ProposedBy == employee)
        {
            return SponsorErrors.SelfApproval;
        }

        if (command.Approve && cost.EffectiveFrom < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast; // approved too late: dues already passed stay at their price - propose again
        }

        Result decided = cost.Decide(command.Approve, employee, command.Note, timeProvider.GetUtcNow().UtcDateTime);
        if (decided.IsFailure)
        {
            return decided;
        }

        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, command.Approve ? "cost-approved" : "cost-rejected",
            (command.Approve ? "اعتُمد تغيير التكلفة" : "رُفض تغيير التكلفة") + (string.IsNullOrWhiteSpace(command.Note) ? "" : $": {command.Note.Trim()}"),
            employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- reads ----------

internal sealed class GetSpnNeedsValidator : AbstractValidator<GetSpnNeedsQuery>
{
    public GetSpnNeedsValidator()
    {
        RuleFor(x => x.Status).Must(v => v is null || SpnRules.TryParse<SponsorNeedStatus>(v, out _)).WithMessage("الحالة غير صحيحة.");
        RuleFor(x => x.Nature).Must(v => v is null || SpnRules.TryParse<SponsorNeedNature>(v, out _)).WithMessage("الطبيعة غير صحيحة.");
        RuleFor(x => x.Search).MaximumLength(100);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

internal sealed class GetSpnNeedsHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, INeedLineDirectory needLines, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSpnNeedsQuery, IReadOnlyList<SpnNeedSummary>>
{
    public async Task<Result<IReadOnlyList<SpnNeedSummary>>> HandleAsync(GetSpnNeedsQuery query, CancellationToken ct)
    {
        IQueryable<SponsorNeed> needs = db.SponsorNeeds.AsNoTracking();
        if (query.FamilyId is { } familyId)
        {
            needs = needs.Where(n => n.FamilyId == familyId);
        }

        if (query.SupplierId is { } supplierId)
        {
            needs = needs.Where(n => n.RecipientSupplierId == supplierId);
        }

        if (query.Status is not null && SpnRules.TryParse(query.Status, out SponsorNeedStatus status))
        {
            needs = needs.Where(n => n.Status == status);
        }

        if (query.Nature is not null && SpnRules.TryParse(query.Nature, out SponsorNeedNature nature))
        {
            needs = needs.Where(n => n.Nature == nature);
        }

        if (query.Unassigned == true)
        {
            needs = needs.Where(n => n.Status == SponsorNeedStatus.Approved);
        }

        if (query.SponsorshipId is { } spsId)
        {
            needs = needs.Where(n => db.NeedAssignments.Any(a => a.NeedId == n.Id && a.SponsorshipId == spsId && a.Status == AssignmentStatus.Active));
        }

        if (LikePattern.Contains(query.Search) is { } like)
        {
            // Without Members.Health a title tied to a need line is never matched (it may be a medical line's - fail closed).
            bool health = currentUser.HasHealth();
            needs = needs.Where(n => EF.Functions.ILike(n.Number, like, LikePattern.EscapeChar)
                || (health || n.NeedLineId == null) && EF.Functions.ILike(n.TitleAr, like, LikePattern.EscapeChar)
                || db.Families.Any(f => f.Id == n.FamilyId
                    && (EF.Functions.ILike(f.FamilyNumber, like, LikePattern.EscapeChar) || EF.Functions.ILike(f.NameAr, like, LikePattern.EscapeChar))));
        }

        PagedList<SponsorNeed> page = await needs.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id)
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        List<SpnNeedSummary> rows = await SpnReads.NeedSummariesAsync(db, suppliers, needLines, currentUser, page, OrganizationCalendar.Today(timeProvider), ct);
        return new PagedList<SpnNeedSummary>(rows, page.TotalCount);
    }
}

internal sealed class GetSpnNeedHandler(
    BeneficiariesDbContext db, INeedLineDirectory needLines, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSpnNeedQuery, SpnNeedDetail>
{
    public async Task<Result<SpnNeedDetail>> HandleAsync(GetSpnNeedQuery query, CancellationToken ct)
    {
        SponsorNeed? need = await db.SponsorNeeds.AsNoTracking().FirstOrDefaultAsync(n => n.Id == query.Id, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        SpnNeedSummary summary = (await SpnReads.NeedSummariesAsync(db, suppliers, needLines, currentUser, [need], today, ct))[0];
        List<NeedCost> costs = await db.NeedCosts.AsNoTracking().Where(c => c.NeedId == need.Id)
            .OrderBy(c => c.EffectiveFrom).ThenBy(c => c.ProposedAtUtc).ThenBy(c => c.Id).ToListAsync(ct);
        List<NeedAssignment> assignments = await db.NeedAssignments.AsNoTracking().Where(a => a.NeedId == need.Id)
            .OrderByDescending(a => a.FromDate).ThenByDescending(a => a.Id).ToListAsync(ct);
        List<SpnEvent> events = await db.SpnEvents.AsNoTracking()
            .Where(e => e.Subject == SpnSubject.Need && e.SubjectId == need.Id
                || e.Subject == SpnSubject.Assignment && assignments.Select(a => a.Id).Contains(e.SubjectId))
            .OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Take(200).ToListAsync(ct);
        Guid employee = SpnRules.Employee(currentUser);
        bool canApprove = need.Status == SponsorNeedStatus.PendingApproval
            && currentUser.HasPermission(BeneficiariesPermissions.SponsorNeeds.Approve)
            && need.CreatedBy != employee && need.SubmittedBy != employee;
        bool hidden = summary.TitleAr == SpnReads.HiddenTitle && need.TitleAr != SpnReads.HiddenTitle;
        return new SpnNeedDetail(
            summary, need.NeedLineId, need.PriceSource.ToString(), hidden ? null : need.Notes, need.CreatedBy, need.SubmittedBy, need.ApprovedBy,
            need.ApprovedAtUtc, need.EndReason, need.EndedOn, [.. costs.Select(SpnReads.Cost)],
            await SpnReads.AssignmentsAsync(db, suppliers, needLines, currentUser, assignments, today, ct), [.. events.Select(SpnReads.Event)],
            canApprove);
    }
}

internal sealed class GetSpnPendingHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, INeedLineDirectory needLines, ICurrentUser currentUser)
    : IQueryHandler<GetSpnPendingQuery, IReadOnlyList<SpnPendingItem>>
{
    public async Task<Result<IReadOnlyList<SpnPendingItem>>> HandleAsync(GetSpnPendingQuery query, CancellationToken ct)
    {
        List<SponsorNeed> submitted = await db.SponsorNeeds.AsNoTracking().Where(n => n.Status == SponsorNeedStatus.PendingApproval)
            .OrderBy(n => n.UpdatedAtUtc).ThenBy(n => n.Id).Take(500).ToListAsync(ct);
        List<NeedCost> changes = await db.NeedCosts.AsNoTracking()
            .Where(c => c.Status == ChangeStatus.Proposed
                && db.SponsorNeeds.Any(n => n.Id == c.NeedId && (n.Status == SponsorNeedStatus.Approved || n.Status == SponsorNeedStatus.Sponsored)))
            .OrderBy(c => c.ProposedAtUtc).ThenBy(c => c.Id).Take(500).ToListAsync(ct);
        Guid[] changeNeedIds = [.. changes.Select(c => c.NeedId).Distinct()];
        List<SponsorNeed> changedNeeds = await db.SponsorNeeds.AsNoTracking().Where(n => changeNeedIds.Contains(n.Id)).ToListAsync(ct);
        List<SponsorNeed> all = [.. submitted, .. changedNeeds];
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(db, suppliers, all.Select(n => (n.FamilyId, n.RecipientSupplierId)), ct);
        Guid[] submittedIds = [.. submitted.Select(n => n.Id)];
        ILookup<Guid, NeedCost> submittedCosts = (await db.NeedCosts.AsNoTracking()
            .Where(c => submittedIds.Contains(c.NeedId) && c.Status == ChangeStatus.Proposed && c.Kind == NeedCostKind.Cost).ToListAsync(ct)).ToLookup(c => c.NeedId);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(needLines, currentUser, all, ct);
        Guid employee = SpnRules.Employee(currentUser);
        bool approver = currentUser.HasPermission(BeneficiariesPermissions.SponsorNeeds.Approve);
        string Title(SponsorNeed n) => hidden.Contains(n.Id) ? SpnReads.HiddenTitle : n.TitleAr;

        List<SpnPendingItem> items = [.. submitted.Select(n => new SpnPendingItem(
            n.Id, n.Number, recipients.Label(n.FamilyId, n.RecipientSupplierId), Title(n), null, null,
            submittedCosts[n.Id].FirstOrDefault()?.Amount, n.DueDate, null, n.SubmittedBy ?? n.CreatedBy, n.UpdatedAtUtc ?? n.CreatedAtUtc,
            approver && n.CreatedBy != employee && n.SubmittedBy != employee, recipients.Of(n.FamilyId, n.RecipientSupplierId)))];
        var needOf = changedNeeds.ToDictionary(n => n.Id);
        items.AddRange(changes.Select(c =>
        {
            SponsorNeed n = needOf[c.NeedId];
            return new SpnPendingItem(
                n.Id, n.Number, recipients.Label(n.FamilyId, n.RecipientSupplierId), Title(n), c.Id, c.Kind.ToString(), c.Amount,
                c.EffectiveFrom, c.Reason, c.ProposedBy, c.ProposedAtUtc, approver && c.ProposedBy != employee,
                recipients.Of(n.FamilyId, n.RecipientSupplierId));
        }));
        return items;
    }
}
