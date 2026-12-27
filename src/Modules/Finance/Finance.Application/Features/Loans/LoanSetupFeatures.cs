using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

// Rev. 2 L2 - the loan sheet's settings tab (SR-5.1, 5.2) and funding types (SR-5.3-5.5). Master data: not fund-scoped
// (a center or a funding type is not money); every route needs Finance.Loans.View to read and Finance.Loans.Setup to
// change. Product statistics read the loans through ApplyFundScope.

/// <summary>Shared input rules of the loan setup and registration commands.</summary>
internal static class LoanInput
{
    public static void Name<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> name, int max = 100) =>
        v.RuleFor(name).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(max).WithMessage($"الاسم حتى {max} حرفًا.");

    public static void Product<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> name, System.Linq.Expressions.Expression<Func<T, decimal>> amount,
        System.Linq.Expressions.Expression<Func<T, decimal>> rate, System.Linq.Expressions.Expression<Func<T, int>> months)
    {
        Name(v, name, 150);
        v.RuleFor(amount).GreaterThan(0).LessThanOrEqualTo(LoanMath.MaxAmount).PrecisionScale(18, 2, true)
            .WithMessage("قيمة التمويل أكبر من صفر وحتى 100,000,000 وبقرشين على الأكثر.");
        v.RuleFor(rate).InclusiveBetween(0m, 1m).PrecisionScale(5, 4, true).WithMessage("نسبة الخصم بين 0 و 1 (مثلًا 0.10 = 10%).");
        v.RuleFor(months).InclusiveBetween(1, LoanMath.MaxMonths).WithMessage("عدد الأقساط من 1 إلى 120 شهرًا.");
    }
}

internal sealed class CreateLoanCenterValidator : AbstractValidator<CreateLoanCenterCommand>
{
    public CreateLoanCenterValidator() => LoanInput.Name(this, c => c.NameAr);
}

internal sealed class UpdateLoanCenterValidator : AbstractValidator<UpdateLoanCenterCommand>
{
    public UpdateLoanCenterValidator() => LoanInput.Name(this, c => c.NameAr);
}

internal sealed class CreateLoanVillageValidator : AbstractValidator<CreateLoanVillageCommand>
{
    public CreateLoanVillageValidator()
    {
        LoanInput.Name(this, c => c.NameAr);
        RuleFor(c => c.CenterId).NotEmpty().WithMessage("المركز مطلوب.");
    }
}

internal sealed class UpdateLoanVillageValidator : AbstractValidator<UpdateLoanVillageCommand>
{
    public UpdateLoanVillageValidator()
    {
        LoanInput.Name(this, c => c.NameAr);
        RuleFor(c => c.CenterId).NotEmpty().WithMessage("المركز مطلوب.");
    }
}

internal sealed class CreateLoanProjectValidator : AbstractValidator<CreateLoanProjectCommand>
{
    public CreateLoanProjectValidator() => LoanInput.Name(this, c => c.NameAr);
}

internal sealed class UpdateLoanProjectValidator : AbstractValidator<UpdateLoanProjectCommand>
{
    public UpdateLoanProjectValidator() => LoanInput.Name(this, c => c.NameAr);
}

// ---------------- centers ----------------

internal sealed class GetLoanCentersHandler(FinanceDbContext db) : IQueryHandler<GetLoanCentersQuery, IReadOnlyList<LoanCenterItem>>
{
    public async Task<Result<IReadOnlyList<LoanCenterItem>>> HandleAsync(GetLoanCentersQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<LoanCenterItem>>(await db.LoanCenters.AsNoTracking()
            .Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.NameAr).ThenBy(c => c.Id)
            .Select(c => new LoanCenterItem(c.Id, c.NameAr, c.IsActive))
            .ToListAsync(ct));
}

internal sealed class CreateLoanCenterHandler(FinanceDbContext db) : ICommandHandler<CreateLoanCenterCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateLoanCenterCommand command, CancellationToken ct = default)
    {
        string name = command.NameAr.Trim();
        if (await db.LoanCenters.AnyAsync(c => c.IsActive && c.NameAr == name, ct))
        {
            return Result.Failure<Guid>(LoanErrors.NameTaken);
        }

        Result<LoanCenter> centerResult = LoanCenter.Create(name).AddTo(db.LoanCenters);
        if (centerResult.IsFailure)
        {
            return centerResult.Error;
        }

        LoanCenter center = centerResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(center.Id);
    }
}

internal sealed class UpdateLoanCenterHandler(FinanceDbContext db) : ICommandHandler<UpdateLoanCenterCommand>
{
    public async Task<Result> HandleAsync(UpdateLoanCenterCommand command, CancellationToken ct = default)
    {
        LoanCenter? center = await db.LoanCenters.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (center is null)
        {
            return Result.Failure(LoanErrors.CenterNotFound);
        }

        string name = command.NameAr.Trim();
        if (center.IsActive && await db.LoanCenters.AnyAsync(c => c.Id != center.Id && c.IsActive && c.NameAr == name, ct))
        {
            return Result.Failure(LoanErrors.NameTaken);
        }

        center.Rename(name);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>SR-5.2: an item in use can be deactivated, never deleted. Reactivating needs its name to be free again.</summary>
internal sealed class SetLoanCenterActiveHandler(FinanceDbContext db) : ICommandHandler<SetLoanCenterActiveCommand>
{
    public async Task<Result> HandleAsync(SetLoanCenterActiveCommand command, CancellationToken ct = default)
    {
        LoanCenter? center = await db.LoanCenters.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (center is null)
        {
            return Result.Failure(LoanErrors.CenterNotFound);
        }

        if (command.IsActive && !center.IsActive
            && await db.LoanCenters.AnyAsync(c => c.Id != center.Id && c.IsActive && c.NameAr == center.NameAr, ct))
        {
            return Result.Failure(LoanErrors.NameTaken);
        }

        center.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- villages ----------------

internal sealed class GetLoanVillagesHandler(FinanceDbContext db) : IQueryHandler<GetLoanVillagesQuery, IReadOnlyList<LoanVillageItem>>
{
    public async Task<Result<IReadOnlyList<LoanVillageItem>>> HandleAsync(GetLoanVillagesQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<LoanVillageItem>>(await db.LoanVillages.AsNoTracking()
            .Where(v => query.CenterId == null || v.CenterId == query.CenterId)
            .Where(v => query.IncludeInactive || v.IsActive)
            .Join(db.LoanCenters, v => v.CenterId, c => c.Id, (v, c) => new { v, CenterName = c.NameAr })
            .OrderBy(x => x.CenterName).ThenBy(x => x.v.NameAr).ThenBy(x => x.v.Id)
            .Select(x => new LoanVillageItem(x.v.Id, x.v.CenterId, x.CenterName, x.v.NameAr, x.v.IsActive))
            .ToListAsync(ct));
}

internal sealed class CreateLoanVillageHandler(FinanceDbContext db) : ICommandHandler<CreateLoanVillageCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateLoanVillageCommand command, CancellationToken ct = default)
    {
        Result center = await LoanSetupRules.ActiveCenterAsync(db, command.CenterId, ct);
        if (center.IsFailure)
        {
            return Result.Failure<Guid>(center.Error);
        }

        string name = command.NameAr.Trim();
        if (await db.LoanVillages.AnyAsync(v => v.CenterId == command.CenterId && v.NameAr == name, ct))
        {
            return Result.Failure<Guid>(LoanErrors.NameTaken);
        }

        Result<LoanVillage> villageResult = LoanVillage.Create(command.CenterId, name).AddTo(db.LoanVillages);
        if (villageResult.IsFailure)
        {
            return villageResult.Error;
        }

        LoanVillage village = villageResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(village.Id);
    }
}

internal sealed class UpdateLoanVillageHandler(FinanceDbContext db) : ICommandHandler<UpdateLoanVillageCommand>
{
    public async Task<Result> HandleAsync(UpdateLoanVillageCommand command, CancellationToken ct = default)
    {
        LoanVillage? village = await db.LoanVillages.FirstOrDefaultAsync(v => v.Id == command.Id, ct);
        if (village is null)
        {
            return Result.Failure(LoanErrors.VillageNotFound);
        }

        if (village.CenterId != command.CenterId)
        {
            Result center = await LoanSetupRules.ActiveCenterAsync(db, command.CenterId, ct);
            if (center.IsFailure)
            {
                return center;
            }
        }

        string name = command.NameAr.Trim();
        if (await db.LoanVillages.AnyAsync(v => v.Id != village.Id && v.CenterId == command.CenterId && v.NameAr == name, ct))
        {
            return Result.Failure(LoanErrors.NameTaken);
        }

        Result updateResult2 = village.Update(command.CenterId, name);
        if (updateResult2.IsFailure)
        {
            return updateResult2.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetLoanVillageActiveHandler(FinanceDbContext db) : ICommandHandler<SetLoanVillageActiveCommand>
{
    public async Task<Result> HandleAsync(SetLoanVillageActiveCommand command, CancellationToken ct = default)
    {
        LoanVillage? village = await db.LoanVillages.FirstOrDefaultAsync(v => v.Id == command.Id, ct);
        if (village is null)
        {
            return Result.Failure(LoanErrors.VillageNotFound);
        }

        village.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- projects ----------------

internal sealed class GetLoanProjectsHandler(FinanceDbContext db) : IQueryHandler<GetLoanProjectsQuery, IReadOnlyList<LoanProjectItem>>
{
    public async Task<Result<IReadOnlyList<LoanProjectItem>>> HandleAsync(GetLoanProjectsQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<LoanProjectItem>>(await db.LoanProjects.AsNoTracking()
            .Where(p => query.IncludeInactive || p.IsActive)
            .OrderBy(p => p.NameAr).ThenBy(p => p.Id)
            .Select(p => new LoanProjectItem(p.Id, p.NameAr, p.IsActive))
            .ToListAsync(ct));
}

internal sealed class CreateLoanProjectHandler(FinanceDbContext db) : ICommandHandler<CreateLoanProjectCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateLoanProjectCommand command, CancellationToken ct = default)
    {
        string name = command.NameAr.Trim();
        if (await db.LoanProjects.AnyAsync(p => p.IsActive && p.NameAr == name, ct))
        {
            return Result.Failure<Guid>(LoanErrors.NameTaken);
        }

        Result<LoanProject> projectResult = LoanProject.Create(name).AddTo(db.LoanProjects);
        if (projectResult.IsFailure)
        {
            return projectResult.Error;
        }

        LoanProject project = projectResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(project.Id);
    }
}

internal sealed class UpdateLoanProjectHandler(FinanceDbContext db) : ICommandHandler<UpdateLoanProjectCommand>
{
    public async Task<Result> HandleAsync(UpdateLoanProjectCommand command, CancellationToken ct = default)
    {
        LoanProject? project = await db.LoanProjects.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (project is null)
        {
            return Result.Failure(LoanErrors.ProjectNotFound);
        }

        string name = command.NameAr.Trim();
        if (project.IsActive && await db.LoanProjects.AnyAsync(p => p.Id != project.Id && p.IsActive && p.NameAr == name, ct))
        {
            return Result.Failure(LoanErrors.NameTaken);
        }

        project.Rename(name);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetLoanProjectActiveHandler(FinanceDbContext db) : ICommandHandler<SetLoanProjectActiveCommand>
{
    public async Task<Result> HandleAsync(SetLoanProjectActiveCommand command, CancellationToken ct = default)
    {
        LoanProject? project = await db.LoanProjects.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (project is null)
        {
            return Result.Failure(LoanErrors.ProjectNotFound);
        }

        if (command.IsActive && !project.IsActive
            && await db.LoanProjects.AnyAsync(p => p.Id != project.Id && p.IsActive && p.NameAr == project.NameAr, ct))
        {
            return Result.Failure(LoanErrors.NameTaken);
        }

        project.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- funding types ----------------

internal sealed class CreateLoanProductValidator : AbstractValidator<CreateLoanProductCommand>
{
    public CreateLoanProductValidator()
    {
        LoanInput.Product(this, c => c.NameAr, c => c.Amount, c => c.DiscountRate, c => c.Months);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateLoanProductValidator : AbstractValidator<UpdateLoanProductCommand>
{
    public UpdateLoanProductValidator()
    {
        LoanInput.Product(this, c => c.NameAr, c => c.Amount, c => c.DiscountRate, c => c.Months);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class GetLoanProductsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetLoanProductsQuery, IReadOnlyList<LoanProductItem>>
{
    public async Task<Result<IReadOnlyList<LoanProductItem>>> HandleAsync(GetLoanProductsQuery query, CancellationToken ct = default) =>
        Result.Success(await LoanProductReads.ListAsync(db, fundContext, db.LoanProducts.Where(p => query.IncludeInactive || p.IsActive), ct));
}

internal sealed class GetLoanProductHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetLoanProductQuery, LoanProductItem>
{
    public async Task<Result<LoanProductItem>> HandleAsync(GetLoanProductQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<LoanProductItem> rows = await LoanProductReads.ListAsync(db, fundContext, db.LoanProducts.Where(p => p.Id == query.Id), ct);
        return rows.Count == 0 ? Result.Failure<LoanProductItem>(LoanErrors.ProductNotFound) : Result.Success(rows[0]);
    }
}

/// <summary>SR-5.4: per type, how many borrowers, collected and remaining - over the loans in the caller's funds, two
/// commands whatever the row count.</summary>
internal static class LoanProductReads
{
    public static async Task<IReadOnlyList<LoanProductItem>> ListAsync(
        FinanceDbContext db, IFundContext fundContext, IQueryable<LoanProduct> products, CancellationToken ct)
    {
        List<LoanProduct> rows = await products.AsNoTracking().OrderBy(p => p.NameAr).ThenBy(p => p.Id).ToListAsync(ct);
        Guid[] ids = [.. rows.Select(p => p.Id)];
        var stats = await db.Loans.AsNoTracking().ApplyFundScope(fundContext)
            .Where(l => ids.Contains(l.ProductId) && l.Status != LoanStatus.Cancelled)
            .GroupBy(l => l.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                Borrowers = g.Select(l => l.BorrowerId).Distinct().Count(),
                Collected = g.Sum(l => l.CollectedAmount),
                Remaining = g.Where(l => l.Status == LoanStatus.Active || l.Status == LoanStatus.Paid)
                    .Sum(l => l.NetDue - l.CollectedAmount - l.WrittenOffAmount),
            })
            .ToDictionaryAsync(x => x.ProductId, ct);

        return [.. rows.Select(p =>
        {
            var s = stats.GetValueOrDefault(p.Id);
            return new LoanProductItem(
                p.Id, p.NameAr, p.Amount, p.DiscountRate, p.Amount - p.NetDue, p.Months, p.NetDue, p.Installment, p.LastInstallment,
                p.Notes, p.IsLocked, p.IsActive, s?.Borrowers ?? 0, s?.Collected ?? 0, s?.Remaining ?? 0);
        })];
    }
}

/// <summary>The row lock of a funding type (the "reader after lock" rule): taken before the first read of the product by whoever
/// registers a loan on it, edits it or changes its state. The first loan sets <see cref="LoanProduct.IsLocked"/>, so without it
/// two first loans at once both send that update and the second fails; and an edit could slip between a loan's copy of the terms
/// and the lock. Never taken after a loan, party or account lock.</summary>
internal static class LoanProductLock
{
    public static Task LockAsync(FinanceDbContext db, Guid productId, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"LoanProducts\" WHERE \"Id\" = {productId} FOR UPDATE")
            .ToListAsync(ct);
}

internal sealed class CreateLoanProductHandler(FinanceDbContext db) : ICommandHandler<CreateLoanProductCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateLoanProductCommand command, CancellationToken ct = default)
    {
        string name = command.NameAr.Trim();
        if (await db.LoanProducts.AnyAsync(p => p.NameAr == name, ct))
        {
            return Result.Failure<Guid>(LoanErrors.NameTaken);
        }

        Result<LoanProduct> productResult = LoanProduct.Create(name, command.Amount, command.DiscountRate, command.Months, command.Notes?.Trim()).AddTo(db.LoanProducts);
        if (productResult.IsFailure)
        {
            return productResult.Error;
        }

        LoanProduct product = productResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(product.Id);
    }
}

/// <summary>SR-5.5: a type that has loans cannot be edited (409 <c>Loan.ProductLocked</c>) - copy it (GET, then POST a new
/// one) or deactivate it.</summary>
internal sealed class UpdateLoanProductHandler(FinanceDbContext db) : ICommandHandler<UpdateLoanProductCommand>
{
    public async Task<Result> HandleAsync(UpdateLoanProductCommand command, CancellationToken ct = default)
    {
        await LoanProductLock.LockAsync(db, command.Id, ct);
        LoanProduct? product = await db.LoanProducts.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (product is null)
        {
            return Result.Failure(LoanErrors.ProductNotFound);
        }

        if (product.IsLocked)
        {
            return Result.Failure(LoanErrors.ProductLocked);
        }

        string name = command.NameAr.Trim();
        if (await db.LoanProducts.AnyAsync(p => p.Id != product.Id && p.NameAr == name, ct))
        {
            return Result.Failure(LoanErrors.NameTaken);
        }

        Result updateResult = product.Update(name, command.Amount, command.DiscountRate, command.Months, command.Notes?.Trim());
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetLoanProductActiveHandler(FinanceDbContext db) : ICommandHandler<SetLoanProductActiveCommand>
{
    public async Task<Result> HandleAsync(SetLoanProductActiveCommand command, CancellationToken ct = default)
    {
        await LoanProductLock.LockAsync(db, command.Id, ct);
        LoanProduct? product = await db.LoanProducts.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (product is null)
        {
            return Result.Failure(LoanErrors.ProductNotFound);
        }

        product.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- loan settings ----------------

internal sealed class GetLoanSettingsHandler(FinanceDbContext db) : IQueryHandler<GetLoanSettingsQuery, LoanSettings>
{
    public async Task<Result<LoanSettings>> HandleAsync(GetLoanSettingsQuery query, CancellationToken ct = default) =>
        Result.Success(new LoanSettings(
            await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.LoansDaysToExecution, 0, ct),
            await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.LoansLateGraceDays, 5, ct)));
}

internal sealed class UpdateLoanSettingsValidator : AbstractValidator<UpdateLoanSettingsCommand>
{
    public UpdateLoanSettingsValidator()
    {
        RuleFor(c => c.DaysToExecution).InclusiveBetween(0, 365).WithMessage("عدد الأيام حتى التنفيذ من 0 إلى 365.");
        RuleFor(c => c.LateGraceDays).InclusiveBetween(0, 365).WithMessage("أيام السماح من 0 إلى 365.");
    }
}

/// <summary>Finance.Loans.Setup. The two loan keys of <c>fin.Settings</c>; the audit interceptor records the change
/// (<c>Setting</c> is <c>IAuditable</c>). A grace change applies to every loan at once (statuses are computed on read, as
/// in the sheet); days-to-execution affects only loans registered afterwards (the execution date is stored).</summary>
internal sealed class UpdateLoanSettingsHandler(FinanceDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateLoanSettingsCommand>
{
    public async Task<Result> HandleAsync(UpdateLoanSettingsCommand command, CancellationToken ct = default)
    {
        string[] keys = new[] { FinanceSettingKeys.LoansDaysToExecution, FinanceSettingKeys.LoansLateGraceDays };
        Dictionary<string, Setting> settings = await db.Settings.Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, ct);
        if (settings.Count != keys.Length)
        {
            return Result.Failure(FinanceErrors.SettingNotFound);
        }

        var user = Guid.Parse(currentUser.UserId!);
        DateTimeOffset now = timeProvider.GetUtcNow();
        string days = command.DaysToExecution.ToString(CultureInfo.InvariantCulture);
        string grace = command.LateGraceDays.ToString(CultureInfo.InvariantCulture);
        if (settings[FinanceSettingKeys.LoansDaysToExecution].Value != days)
        {
            Result setValueResult2 = settings[FinanceSettingKeys.LoansDaysToExecution].SetValue(days, user, now);
            if (setValueResult2.IsFailure)
            {
                return setValueResult2.Error;
            }

        }

        if (settings[FinanceSettingKeys.LoansLateGraceDays].Value != grace)
        {
            Result setValueResult = settings[FinanceSettingKeys.LoansLateGraceDays].SetValue(grace, user, now);
            if (setValueResult.IsFailure)
            {
                return setValueResult.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Shared checks of the loan setup and registration paths.</summary>
internal static class LoanSetupRules
{
    public static async Task<Result> ActiveCenterAsync(FinanceDbContext db, Guid centerId, CancellationToken ct)
    {
        bool? active = await db.LoanCenters.Where(c => c.Id == centerId).Select(c => (bool?)c.IsActive).FirstOrDefaultAsync(ct);
        return active switch
        {
            null => Result.Failure(LoanErrors.CenterNotFound),
            false => Result.Failure(LoanErrors.CenterInactive),
            _ => Result.Success(),
        };
    }

    /// <summary>SR-5.6: the village must exist, be active and belong to the center (400 <c>Loan.VillageNotInCenter</c>).</summary>
    public static async Task<Result> VillageInCenterAsync(FinanceDbContext db, Guid centerId, Guid villageId, CancellationToken ct)
    {
        Result center = await ActiveCenterAsync(db, centerId, ct);
        if (center.IsFailure)
        {
            return center;
        }

        var village = await db.LoanVillages.Where(v => v.Id == villageId).Select(v => new { v.CenterId, v.IsActive }).FirstOrDefaultAsync(ct);
        if (village is null)
        {
            return Result.Failure(LoanErrors.VillageNotFound);
        }

        if (village.CenterId != centerId)
        {
            return Result.Failure(LoanErrors.VillageNotInCenter);
        }

        return village.IsActive ? Result.Success() : Result.Failure(LoanErrors.VillageInactive);
    }
}
