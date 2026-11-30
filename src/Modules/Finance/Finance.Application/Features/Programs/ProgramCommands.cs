using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Programs;

/// <summary>SE-1: the program's own fields, shared by create and update (the domain re-checks every rule).</summary>
internal static class ProgramInput
{
    public static void Rules<T>(AbstractValidator<T> v, Func<T, string> name, Func<T, string?> description, Func<T, string?> notes,
        Func<T, int?> leadTime, Func<T, int?> target, Func<T, decimal?> budget, Func<T, decimal?> maxIncome)
    {
        v.RuleFor(x => name(x)).NotEmpty().WithMessage("اسم البرنامج مطلوب.").MaximumLength(SupportProgram.NameMax)
            .OverridePropertyName("NameAr");
        v.RuleFor(x => description(x)).MaximumLength(SupportProgram.TextMax).OverridePropertyName("Description");
        v.RuleFor(x => notes(x)).MaximumLength(SupportProgram.TextMax).OverridePropertyName("Notes");
        v.RuleFor(x => leadTime(x)).InclusiveBetween(0, SupportProgram.MaxLeadTimeDays).When(x => leadTime(x) is not null)
            .WithMessage("مدة الإشعار المسبق بين 0 و90 يومًا.").OverridePropertyName("LeadTimeDays");
        v.RuleFor(x => target(x)).InclusiveBetween(1, 100_000).When(x => target(x) is not null)
            .WithMessage("عدد الأسر المستهدف غير صحيح.").OverridePropertyName("TargetFamilies");
        v.RuleFor(x => budget(x)).InclusiveBetween(0m, 100_000_000m).When(x => budget(x) is not null)
            .WithMessage("الميزانية الشهرية غير صحيحة.").OverridePropertyName("MonthlyBudget");
        v.RuleFor(x => maxIncome(x)).InclusiveBetween(0m, 100_000_000m).When(x => maxIncome(x) is not null)
            .WithMessage("حد الدخل غير صحيح.").OverridePropertyName("MaxMonthlyIncome");
    }

    /// <summary>Program names are unique org-wide (whatever fund), so this one read is deliberately not fund-scoped: it
    /// answers yes/no and returns nothing of the other program.</summary>
#pragma warning disable AMS0002 // org-wide uniqueness check; returns a bool only
    public static async Task<Result> NameFreeAsync(FinanceDbContext db, string nameAr, Guid? exceptId, CancellationToken ct)
    {
        string name = nameAr.Trim();
        bool taken = await db.Programs.AnyAsync(p => p.NameAr == name && p.Id != exceptId, ct);
        return taken ? Result.Failure(ProgramErrors.NameTaken) : Result.Success();
    }
#pragma warning restore AMS0002

    /// <summary>The fund in the caller's scope (404) and active (409).</summary>
    public static async Task<Result> FundUsableAsync(FinanceDbContext db, IFundContext fundContext, Guid fundId, CancellationToken ct)
    {
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Fund fund = await db.Funds.AsNoTracking().FirstAsync(f => f.Id == fundId, ct);
        return fund.IsActive ? Result.Success() : Result.Failure(FinanceErrors.FundInactive);
    }
}

internal sealed class CreateProgramHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CreateProgramCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProgramCommand command, CancellationToken ct)
    {
        Result fund = await ProgramInput.FundUsableAsync(db, fundContext, command.FundId, ct);
        if (fund.IsFailure)
        {
            return fund.Error;
        }

        Result name = await ProgramInput.NameFreeAsync(db, command.NameAr, null, ct);
        if (name.IsFailure)
        {
            return name.Error;
        }

        // The new program's fund, named here as the gate every write names (AMS0002 checks per method).
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, command.FundId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Guid? by = ProgramRules.UserId(currentUser);
        string number = await DocumentNumbering.NextAsync(db, "prg", "PRG", ct);
        Result<SupportProgram> created = SupportProgram.Create(
            number, command.NameAr, command.Description, command.FundId, command.StartDate, command.EndDate, command.SupportsCash,
            command.SupportsGoods, command.AllowsCashSubstitution, command.LeadTimeDays ?? SupportProgram.DefaultLeadTimeDays,
            command.TargetFamilies, command.MonthlyBudget, command.EligibleCaseTypeIds, command.EligiblePriorityIds,
            command.MaxMonthlyIncome, isDefault: false, command.Notes, by ?? Guid.Empty);
        if (created.IsFailure)
        {
            return created.Error;
        }

        SupportProgram program = created.Value!;
        db.Programs.Add(program);
        ProgramRules.Record(db, program.Id, ProgramEventKind.Created, null, program.Number, by, clock);
        await db.SaveChangesAsync(ct);
        return program.Id;
    }
}

internal sealed class CreateProgramValidator : AbstractValidator<CreateProgramCommand>
{
    public CreateProgramValidator()
    {
        RuleFor(c => c.FundId).NotEmpty().WithMessage("اختر الصندوق.");
        ProgramInput.Rules(this, c => c.NameAr, c => c.Description, c => c.Notes, c => c.LeadTimeDays, c => c.TargetFamilies,
            c => c.MonthlyBudget, c => c.MaxMonthlyIncome);
    }
}

internal sealed class UpdateProgramHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<UpdateProgramCommand>
{
    public async Task<Result> HandleAsync(UpdateProgramCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result name = await ProgramInput.NameFreeAsync(db, command.NameAr, program.Id, ct);
        if (name.IsFailure)
        {
            return name;
        }

        if (program.SupportsGoods && !command.SupportsGoods
            && await db.ProgramItems.AnyAsync(i => i.ProgramId == program.Id && i.IsActive, ct))
        {
            return ProgramErrors.HasOpenWork;
        }

        Result updated = program.Update(
            command.NameAr, command.Description, command.StartDate, command.EndDate, command.SupportsCash, command.SupportsGoods,
            command.AllowsCashSubstitution, command.LeadTimeDays ?? program.LeadTimeDays, command.TargetFamilies, command.MonthlyBudget,
            command.EligibleCaseTypeIds, command.EligiblePriorityIds, command.MaxMonthlyIncome, command.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        ProgramRules.Record(db, program.Id, ProgramEventKind.Updated, null, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class UpdateProgramValidator : AbstractValidator<UpdateProgramCommand>
{
    public UpdateProgramValidator() =>
        ProgramInput.Rules(this, c => c.NameAr, c => c.Description, c => c.Notes, c => c.LeadTimeDays, c => c.TargetFamilies,
            c => c.MonthlyBudget, c => c.MaxMonthlyIncome);
}

/// <summary>The fund is fixed once a commitment or an enrollment hangs off the program (their money is in that fund).</summary>
internal sealed class ChangeProgramFundHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ChangeProgramFundCommand>
{
    public async Task<Result> HandleAsync(ChangeProgramFundCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result fund = await ProgramInput.FundUsableAsync(db, fundContext, command.FundId, ct);
        if (fund.IsFailure)
        {
            return fund;
        }

        if (program.IsDefault
            || await db.ProgramSponsors.ApplyFundScope(db, fundContext).AnyAsync(s => s.ProgramId == program.Id, ct)
            || await db.ProgramEnrollments.ApplyFundScope(db, fundContext).AnyAsync(e => e.ProgramId == program.Id, ct))
        {
            return ProgramErrors.FundLocked;
        }

        Result changed = program.ChangeFund(command.FundId);
        if (changed.IsFailure)
        {
            return changed;
        }

        ProgramRules.Record(db, program.Id, ProgramEventKind.Updated, null, "تغيير الصندوق", ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Plan / activate / close. Activating a program that gives goods needs an item; closing needs no live commitment
/// and no live enrollment (end and exit them first - their money and history stay).</summary>
internal sealed class ProgramTransitionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ProgramTransitionCommand>
{
    public async Task<Result> HandleAsync(ProgramTransitionCommand command, CancellationToken ct)
    {
        await ProgramRules.LockAsync(db, command.Id, ct);
        Result<SupportProgram> loaded = await ProgramRules.LoadAsync(db, fundContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Result result;
        switch (command.Action)
        {
            case "plan":
                result = program.Plan();
                break;
            case "activate":
                if (program.SupportsGoods && !await db.ProgramItems.AnyAsync(i => i.ProgramId == program.Id && i.IsActive, ct))
                {
                    return ProgramErrors.ActivateNeedsSponsorOrItem;
                }

                result = program.Activate(now);
                break;
            default:
                bool openWork = await db.ProgramSponsors.ApplyFundScope(db, fundContext)
                        .AnyAsync(s => s.ProgramId == program.Id && s.Status != CommitmentStatus.Ended, ct)
                    || await db.ProgramEnrollments.ApplyFundScope(db, fundContext)
                        .AnyAsync(e => e.ProgramId == program.Id && e.Status != EnrollmentStatus.Exited, ct);
                if (openWork && !program.IsClosed)
                {
                    return ProgramErrors.HasOpenWork;
                }

                bool openOrders = await db.ProgramOrders.ApplyFundScope(fundContext).AnyAsync(
                    o => o.ProgramId == program.Id && (o.Status == ProgramOrderStatus.Prepared || o.Status == ProgramOrderStatus.Approved), ct);
                if (openOrders && !program.IsClosed)
                {
                    return ProgramErrors.HasOpenOrders;
                }

                result = program.Close(command.Reason ?? string.Empty, now);
                break;
        }

        if (result.IsFailure)
        {
            return result;
        }

        // Server-written text is Arabic (the twin of web `programStatus`); stored rows keep what they hold.
        string statusAr = program.Status switch
        {
            ProgramStatus.Planned => "مخطط",
            ProgramStatus.Active => "نشط",
            ProgramStatus.Closed => "مغلق",
            _ => "مسودة",
        };
        string note = command.Action == "close" ? $"{statusAr}: {program.CloseReason}" : statusAr;
        ProgramRules.Record(db, program.Id, ProgramEventKind.StatusChanged, null, note, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ProgramTransitionValidator : AbstractValidator<ProgramTransitionCommand>
{
    public ProgramTransitionValidator()
    {
        RuleFor(c => c.Action).Must(a => a is "plan" or "activate" or "close").WithMessage("الإجراء غير صحيح.");
        RuleFor(c => c.Reason).NotEmpty().When(c => c.Action == "close").WithMessage("سبب الإغلاق مطلوب.").MaximumLength(500);
    }
}

/// <summary>The item and its warehouse, both active; the warehouse a main one (Kitchen is out of scope).</summary>
internal static class ProgramItemRules
{
    public static async Task<Result> CheckAsync(
        IProductDirectory products, IWarehouseDirectory warehouses, Guid itemId, Guid warehouseId, CancellationToken ct)
    {
        ProductRef? item = itemId == Guid.Empty ? null : (await products.GetAsync([itemId], ct)).FirstOrDefault();
        if (item is null || !item.IsActive)
        {
            return ProgramErrors.ItemInvalid;
        }

        WarehouseRef? wh = (await warehouses.GetAllAsync(ct)).FirstOrDefault(w => w.Id == warehouseId);
        return wh is { IsActive: true, KitchenId: null } ? Result.Success() : Result.Failure(ProgramErrors.WarehouseInvalid);
    }
}

internal sealed class AddProgramItemHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IProductDirectory products,
    IWarehouseDirectory warehouses) : ICommandHandler<AddProgramItemCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddProgramItemCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (!loaded.Value!.SupportsGoods)
        {
            return ProgramErrors.GoodsNotSupported;
        }

        Result check = await ProgramItemRules.CheckAsync(products, warehouses, command.ItemId, command.WarehouseId, ct);
        if (check.IsFailure)
        {
            return check.Error;
        }

        if (await db.ProgramItems.AnyAsync(i => i.ProgramId == command.ProgramId && i.ItemId == command.ItemId && i.IsActive, ct))
        {
            return ProgramErrors.ItemDuplicate;
        }

        Result<ProgramItem> item = ProgramItem.Create(command.ProgramId, command.ItemId, command.Price, command.WarehouseId).AddTo(db.ProgramItems);
        if (item.IsFailure)
        {
            return item.Error;
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.ItemAdded, command.ItemId, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return item.Value!.Id;
    }
}

internal sealed class AddProgramItemValidator : AbstractValidator<AddProgramItemCommand>
{
    public AddProgramItemValidator()
    {
        RuleFor(c => c.ItemId).NotEmpty().WithMessage("اختر الصنف.");
        RuleFor(c => c.WarehouseId).NotEmpty().WithMessage("اختر المخزن.");
        RuleFor(c => c.Price).InclusiveBetween(0.000001m, 10_000_000m).When(c => c.Price is not null).WithMessage("السعر غير صحيح.");
    }
}

internal sealed class UpdateProgramItemHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IProductDirectory products,
    IWarehouseDirectory warehouses) : ICommandHandler<UpdateProgramItemCommand>
{
    public async Task<Result> HandleAsync(UpdateProgramItemCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProgramItem? item = await db.ProgramItems.FirstOrDefaultAsync(i => i.Id == command.Id && i.ProgramId == command.ProgramId && i.IsActive, ct);
        if (item is null)
        {
            return ProgramErrors.ItemNotFound;
        }

        Result check = await ProgramItemRules.CheckAsync(products, warehouses, item.ItemId, command.WarehouseId, ct);
        if (check.IsFailure)
        {
            return check;
        }

        Result updated = item.Update(command.Price, command.WarehouseId);
        if (updated.IsFailure)
        {
            return updated;
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.Updated, item.ItemId, "تعديل صنف", ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class UpdateProgramItemValidator : AbstractValidator<UpdateProgramItemCommand>
{
    public UpdateProgramItemValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty().WithMessage("اختر المخزن.");
        RuleFor(c => c.Price).InclusiveBetween(0.000001m, 10_000_000m).When(c => c.Price is not null).WithMessage("السعر غير صحيح.");
    }
}

/// <summary>Removing an item deactivates its row (BR-007).</summary>
internal sealed class RemoveProgramItemHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RemoveProgramItemCommand>
{
    public async Task<Result> HandleAsync(RemoveProgramItemCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProgramItem? item = await db.ProgramItems.FirstOrDefaultAsync(i => i.Id == command.Id && i.ProgramId == command.ProgramId && i.IsActive, ct);
        if (item is null)
        {
            return ProgramErrors.ItemNotFound;
        }

        item.Remove();
        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.ItemRemoved, item.ItemId, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
