using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Assets;
using Finance.Domain.Assets;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Assets;

// Rev. 2 L6 - fixed assets «الأصول الثابتة» (§3.5, SR-7; review R5, R6). No cash moves here: a purchase is an ordinary
// approved expense linked to the asset, depreciation is a register-only figure. Fund-scoped like every money object:
// an asset of a fund outside the caller's scope is 404.

/// <summary>
/// The asset lock: one transaction-scoped advisory key (tag 0x4144 "AD") taken by the depreciation run, its undo, and
/// every single-asset write that could change what a run reads (core edit, dispose, restore, remove). Taken FIRST, before
/// any row lock, so a run and a dispose never interleave. Lock order: asset advisory → the asset row.
/// </summary>
internal static class AssetLock
{
    public const long Key = (0x4144L << 48) | 1;

    public static Task AcquireAsync(FinanceDbContext db, CancellationToken ct) => AdvisoryLock.AcquireXactAsync(db, [Key], ct);
}

internal static class AssetInput
{
    public static bool ValidMonth(int year, int month) => year is >= 2000 and <= 2100 && month is >= 1 and <= 12;
}

internal sealed class CreateAssetCategoryValidator : AbstractValidator<CreateAssetCategoryCommand>
{
    public CreateAssetCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(100).WithMessage("الاسم حتى 100 حرف.");
        RuleFor(c => c.DefaultLifeYears).InclusiveBetween(0, 50).WithMessage("العمر الافتراضي من 0 إلى 50 سنة.");
    }
}

internal sealed class UpdateAssetCategoryValidator : AbstractValidator<UpdateAssetCategoryCommand>
{
    public UpdateAssetCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(100).WithMessage("الاسم حتى 100 حرف.");
        RuleFor(c => c.DefaultLifeYears).InclusiveBetween(0, 50).WithMessage("العمر الافتراضي من 0 إلى 50 سنة.");
    }
}

// ---------------- categories (master data, not fund-scoped) ----------------

internal sealed class GetAssetCategoriesHandler(FinanceDbContext db) : IQueryHandler<GetAssetCategoriesQuery, IReadOnlyList<AssetCategoryItem>>
{
    public async Task<Result<IReadOnlyList<AssetCategoryItem>>> HandleAsync(GetAssetCategoriesQuery query, CancellationToken ct = default) =>
        Result.Success<IReadOnlyList<AssetCategoryItem>>(await db.AssetCategories.AsNoTracking()
            .Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.NameAr).ThenBy(c => c.Id)
            .Select(c => new AssetCategoryItem(c.Id, c.NameAr, c.DefaultLifeYears, c.IsActive))
            .ToListAsync(ct));
}

internal sealed class CreateAssetCategoryHandler(FinanceDbContext db) : ICommandHandler<CreateAssetCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateAssetCategoryCommand command, CancellationToken ct = default)
    {
        string name = command.NameAr.Trim();
        if (await db.AssetCategories.AnyAsync(c => c.NameAr == name, ct))
        {
            return Result.Failure<Guid>(AssetErrors.CategoryNameTaken);
        }

        Result<AssetCategory> categoryResult = AssetCategory.Create(name, command.DefaultLifeYears).AddTo(db.AssetCategories);
        if (categoryResult.IsFailure)
        {
            return categoryResult.Error;
        }

        AssetCategory category = categoryResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(category.Id);
    }
}

/// <summary>A category's default life only pre-fills new assets; changing it never touches existing ones.</summary>
internal sealed class UpdateAssetCategoryHandler(FinanceDbContext db) : ICommandHandler<UpdateAssetCategoryCommand>
{
    public async Task<Result> HandleAsync(UpdateAssetCategoryCommand command, CancellationToken ct = default)
    {
        AssetCategory? category = await db.AssetCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(AssetErrors.CategoryNotFound);
        }

        string name = command.NameAr.Trim();
        if (await db.AssetCategories.AnyAsync(c => c.Id != category.Id && c.NameAr == name, ct))
        {
            return Result.Failure(AssetErrors.CategoryNameTaken);
        }

        Result updateResult = category.Update(name, command.DefaultLifeYears);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetAssetCategoryActiveHandler(FinanceDbContext db) : ICommandHandler<SetAssetCategoryActiveCommand>
{
    public async Task<Result> HandleAsync(SetAssetCategoryActiveCommand command, CancellationToken ct = default)
    {
        AssetCategory? category = await db.AssetCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(AssetErrors.CategoryNotFound);
        }

        category.SetActiveState(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- create / edit / remove ----------------

internal sealed class CreateAssetValidator : AbstractValidator<CreateAssetCommand>
{
    public CreateAssetValidator()
    {
        RuleFor(c => c.Source).Must(s => EnumInput.TryParseDefined(s, out AssetSource _)).WithMessage("المصدر غير معروف (شراء / تبرع عيني / رصيد افتتاحي).");
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الأصل مطلوب.").MaximumLength(200).WithMessage("اسم الأصل حتى 200 حرف.");
        RuleFor(c => c.CategoryId).NotEmpty().WithMessage("الفئة مطلوبة.");
        RuleFor(c => c.LifeYears).InclusiveBetween(0, 50).When(c => c.LifeYears is not null).WithMessage("العمر الإنتاجي من 0 إلى 50 سنة.");
        RuleFor(c => c.Location).MaximumLength(200);
        RuleFor(c => c.Notes).MaximumLength(1000);
        When(c => c.Source == nameof(AssetSource.Purchase), () =>
            RuleFor(c => c.PurchaseTransactionId).NotEmpty().WithMessage("حدد مصروف الشراء."));
        When(c => c.Source is nameof(AssetSource.InKind) or nameof(AssetSource.Opening), () =>
        {
            RuleFor(c => c.FundId).NotEmpty().WithMessage("الصندوق مطلوب.");
            RuleFor(c => c.AcquiredOn).NotNull().WithMessage("تاريخ الاقتناء مطلوب.");
            RuleFor(c => c.Cost).NotNull().GreaterThan(0).LessThanOrEqualTo(100_000_000).PrecisionScale(18, 2, true)
                .WithMessage("التكلفة أكبر من صفر وحتى 100,000,000 وبقرشين على الأكثر.");
        });
        RuleFor(c => c.OpeningDepreciation).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true)
            .When(c => c.OpeningDepreciation is not null).WithMessage("الإهلاك السابق صفر أو أكثر.");
        RuleFor(c => c).Must(c => c.OpeningDepreciation is null or 0 || c.Source == nameof(AssetSource.Opening))
            .WithName("OpeningDepreciation").WithMessage("الإهلاك السابق للرصيد الافتتاحي فقط.");
        RuleFor(c => c).Must(c => c.OpeningDepreciation is null || c.Cost is null || c.OpeningDepreciation <= c.Cost)
            .WithName("OpeningDepreciation").WithMessage("الإهلاك السابق لا يزيد على التكلفة.");
    }
}

internal sealed class UpdateAssetValidator : AbstractValidator<UpdateAssetCommand>
{
    public UpdateAssetValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الأصل مطلوب.").MaximumLength(200).WithMessage("اسم الأصل حتى 200 حرف.");
        RuleFor(c => c.CategoryId).NotEmpty().WithMessage("الفئة مطلوبة.");
        RuleFor(c => c.FundId).NotEmpty().WithMessage("الصندوق مطلوب.");
        RuleFor(c => c.Cost).GreaterThan(0).LessThanOrEqualTo(100_000_000).PrecisionScale(18, 2, true)
            .WithMessage("التكلفة أكبر من صفر وحتى 100,000,000 وبقرشين على الأكثر.");
        RuleFor(c => c.OpeningDepreciation).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).WithMessage("الإهلاك السابق صفر أو أكثر.");
        RuleFor(c => c).Must(c => c.OpeningDepreciation <= c.Cost).WithName("OpeningDepreciation").WithMessage("الإهلاك السابق لا يزيد على التكلفة.");
        RuleFor(c => c.LifeYears).InclusiveBetween(0, 50).WithMessage("العمر الإنتاجي من 0 إلى 50 سنة.");
        RuleFor(c => c.Location).MaximumLength(200);
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>The rules every create and core edit share: an active category, a fund in scope and active, a custodian and
/// donor that exist, and a cost at or above <c>Finance.Assets.MinValue</c> whatever the source (R5).</summary>
internal static class AssetRules
{
    public static async Task<Result<AssetCategory>> CategoryAsync(FinanceDbContext db, Guid categoryId, Guid? currentCategoryId, CancellationToken ct)
    {
        AssetCategory? category = await db.AssetCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return Result.Failure<AssetCategory>(AssetErrors.CategoryNotFound);
        }

        return !category.IsActive && category.Id != currentCategoryId ? Result.Failure<AssetCategory>(AssetErrors.CategoryInactive) : Result.Success(category);
    }

    public static async Task<Result> FundAsync(FinanceDbContext db, IFundContext fundContext, Guid fundId, CancellationToken ct)
    {
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        return await db.Funds.AsNoTracking().AnyAsync(f => f.Id == fundId && f.IsActive, ct) ? Result.Success() : Result.Failure(FinanceErrors.FundInactive);
    }

    public static async Task<Result> PeopleAsync(IEmployeeDirectory employees, ISupplierDirectory suppliers, Guid? custodianId, Guid? donorId, CancellationToken ct)
    {
        if (custodianId is Guid c && (await employees.GetAsync([c], ct)).Count == 0)
        {
            return Result.Failure(FinanceErrors.CustodianNotFound);
        }

        if (donorId is Guid d && (await suppliers.GetAsync([d], ct)).Count == 0)
        {
            return Result.Failure(TransactionErrors.SupplierNotFound);
        }

        return Result.Success();
    }

    public static async Task<Result> MinValueAsync(FinanceDbContext db, decimal cost, CancellationToken ct)
    {
        decimal min = await FinanceSettingsReader.GetDecimalAsync(db, FinanceSettingKeys.AssetsMinValue, 5000m, ct);
        return cost < min ? Result.Failure(AssetErrors.BelowMinValue) : Result.Success();
    }

    /// <summary>A live reversal (Draft, PendingApproval or Approved) of the document exists.</summary>
    public static Task<bool> HasLiveReversalAsync(FinanceDbContext db, IFundContext fundContext, Guid transactionId, CancellationToken ct) =>
        db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .AnyAsync(t => t.ReversesTransactionId == transactionId
                && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct);
}

/// <summary>Finance.Assets.Manage. §3.5 Create; R5: MinValue for every source.</summary>
internal sealed class CreateAssetHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IEmployeeDirectory employees, ISupplierDirectory suppliers)
    : ICommandHandler<CreateAssetCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateAssetCommand command, CancellationToken ct = default)
    {
        EnumInput.TryParseDefined(command.Source, out AssetSource source);
        Result<AssetCategory> category = await AssetRules.CategoryAsync(db, command.CategoryId, null, ct);
        if (category.IsFailure)
        {
            return Result.Failure<Guid>(category.Error);
        }

        Guid fundId;
        DateOnly acquiredOn;
        decimal cost;
        if (source == AssetSource.Purchase)
        {
            Guid purchaseId = command.PurchaseTransactionId!.Value;
            FinancialTransaction? purchase = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                .FirstOrDefaultAsync(t => t.Id == purchaseId, ct);
            if (purchase is null)
            {
                return Result.Failure<Guid>(TransactionErrors.NotFound);
            }

            bool assetCategory = purchase.CategoryId is Guid pc
                && await db.TransactionCategories.AsNoTracking().AnyAsync(c => c.Id == pc && c.Kind == CategoryKind.AssetPurchase, ct);
            if (purchase.Type != TransactionType.Expense || purchase.Status != TransactionStatus.Approved || purchase.ReversedByTransactionId is not null
                || !assetCategory || await AssetRules.HasLiveReversalAsync(db, fundContext, purchase.Id, ct))
            {
                return Result.Failure<Guid>(AssetErrors.NotAssetPurchase);
            }

            if (await db.FixedAssets.ApplyFundScope(fundContext).AnyAsync(a => a.IsActive && a.PurchaseTransactionId == purchase.Id, ct))
            {
                return Result.Failure<Guid>(AssetErrors.PurchaseAlreadyLinked);
            }

            (fundId, acquiredOn, cost) = (purchase.FundId, purchase.Date, purchase.Amount);
        }
        else
        {
            (fundId, acquiredOn, cost) = (command.FundId!.Value, command.AcquiredOn!.Value, command.Cost!.Value);
            if (acquiredOn > OrganizationCalendar.Today(timeProvider))
            {
                return Result.Failure<Guid>(FinanceErrors.FutureDate);
            }
        }

        Result rules = await AssetRules.FundAsync(db, fundContext, fundId, ct);
        if (rules.IsSuccess)
        {
            rules = await AssetRules.PeopleAsync(employees, suppliers, command.CustodianEmployeeId, command.DonorSupplierId, ct);
        }

        if (rules.IsSuccess)
        {
            rules = await AssetRules.MinValueAsync(db, cost, ct);
        }

        if (rules.IsFailure)
        {
            return Result.Failure<Guid>(rules.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "fa", "FA", ct);
        Result<FixedAsset> assetResult = FixedAsset.Create(
            number, command.NameAr.Trim(), category.Value!.Id, fundId, source, acquiredOn, cost, command.OpeningDepreciation ?? 0,
            command.LifeYears ?? category.Value!.DefaultLifeYears, source == AssetSource.Purchase ? command.PurchaseTransactionId : null,
            command.DonorSupplierId, command.Location?.Trim(), command.CustodianEmployeeId, command.Notes?.Trim()).AddTo(db.FixedAssets);
        if (assetResult.IsFailure)
        {
            return assetResult.Error;
        }

        FixedAsset asset = assetResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(asset.Id);
    }
}

/// <summary>Finance.Assets.Manage. Details any time while Active; the core (category, fund, date, cost, opening
/// depreciation, life) only with no depreciation rows. A Purchase asset's fund, date and cost stay its purchase's.</summary>
internal sealed class UpdateAssetHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IEmployeeDirectory employees, ISupplierDirectory suppliers)
    : ICommandHandler<UpdateAssetCommand>
{
    public async Task<Result> HandleAsync(UpdateAssetCommand command, CancellationToken ct = default)
    {
        await AssetLock.AcquireAsync(db, ct);
        FixedAsset? asset = await db.FixedAssets.ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.Id && a.IsActive, ct);
        if (asset is null)
        {
            return Result.Failure(AssetErrors.NotFound);
        }

        if (asset.Status != AssetStatus.Active)
        {
            return Result.Failure(AssetErrors.Disposed);
        }

        bool purchase = asset.Source == AssetSource.Purchase;
        Guid fundId = purchase ? asset.FundId : command.FundId;
        DateOnly acquiredOn = purchase ? asset.AcquiredOn : command.AcquiredOn;
        decimal cost = purchase ? asset.Cost : command.Cost;
        decimal opening = asset.Source == AssetSource.Opening ? command.OpeningDepreciation : 0;
        bool coreChanged = command.CategoryId != asset.CategoryId || fundId != asset.FundId || acquiredOn != asset.AcquiredOn
            || cost != asset.Cost || opening != asset.OpeningDepreciation || command.LifeYears != asset.LifeYears;
        if (coreChanged)
        {
            if (await db.AssetDepreciation.ApplyFundScope(db, fundContext).AnyAsync(d => d.AssetId == asset.Id, ct))
            {
                return Result.Failure(AssetErrors.HasDepreciation);
            }

            Result<AssetCategory> category = await AssetRules.CategoryAsync(db, command.CategoryId, asset.CategoryId, ct);
            if (category.IsFailure)
            {
                return category;
            }

            if (acquiredOn > OrganizationCalendar.Today(timeProvider))
            {
                return Result.Failure(FinanceErrors.FutureDate);
            }

            Result rules = fundId != asset.FundId ? await AssetRules.FundAsync(db, fundContext, fundId, ct) : Result.Success();
            if (rules.IsSuccess && cost != asset.Cost)
            {
                rules = await AssetRules.MinValueAsync(db, cost, ct);
            }

            if (rules.IsFailure)
            {
                return rules;
            }

            Result updateCoreResult = asset.UpdateCore(command.CategoryId, fundId, acquiredOn, cost, opening, command.LifeYears);
            if (updateCoreResult.IsFailure)
            {
                return updateCoreResult.Error;
            }

        }

        Result people = await AssetRules.PeopleAsync(employees, suppliers, command.CustodianEmployeeId, null, ct);
        if (people.IsFailure)
        {
            return people;
        }

        Result updateDetailsResult = asset.UpdateDetails(command.NameAr.Trim(), command.Location?.Trim(), command.CustodianEmployeeId, command.Notes?.Trim());
        if (updateDetailsResult.IsFailure)
        {
            return updateDetailsResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Assets.Manage. R5: an Active asset with no depreciation rows, entered by mistake, is soft removed
/// (BR-007); its purchase becomes free to link or reverse again.</summary>
internal sealed class RemoveAssetHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<RemoveAssetCommand>
{
    public async Task<Result> HandleAsync(RemoveAssetCommand command, CancellationToken ct = default)
    {
        await AssetLock.AcquireAsync(db, ct);
        FixedAsset? asset = await db.FixedAssets.ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.Id && a.IsActive, ct);
        if (asset is null)
        {
            return Result.Failure(AssetErrors.NotFound);
        }

        if (asset.Status != AssetStatus.Active)
        {
            return Result.Failure(AssetErrors.Disposed);
        }

        if (await db.AssetDepreciation.ApplyFundScope(db, fundContext).AnyAsync(d => d.AssetId == asset.Id, ct))
        {
            return Result.Failure(AssetErrors.HasDepreciation);
        }

        asset.Remove();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- dispose / restore ----------------

internal sealed class DisposeAssetValidator : AbstractValidator<DisposeAssetCommand>
{
    public DisposeAssetValidator()
    {
        RuleFor(c => c.Type).Must(t => EnumInput.TryParseDefined(t, out DisposalType _)).WithMessage("نوع الاستبعاد غير معروف (بيع / تكهين / تبرع / فقد).");
        RuleFor(c => c.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب حتى 500 حرف.");
        RuleFor(c => c.SaleTransactionId).Null().When(c => c.Type != nameof(DisposalType.Sold)).WithMessage("مستند البيع للاستبعاد بالبيع فقط.");
    }
}

/// <summary>Finance.Assets.Dispose. The date is not in the future, not before the acquisition, and not before a month
/// already depreciated (409 <c>Asset.HasDepreciation</c>). A sale may link an Approved Income of the asset's fund, used
/// by no other asset; the gain/loss = sale − book value on the date is returned.</summary>
internal sealed class DisposeAssetHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : ICommandHandler<DisposeAssetCommand, AssetDisposalResult>
{
    public async Task<Result<AssetDisposalResult>> HandleAsync(DisposeAssetCommand command, CancellationToken ct = default)
    {
        await AssetLock.AcquireAsync(db, ct);
        FixedAsset? asset = await db.FixedAssets.ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.Id && a.IsActive, ct);
        if (asset is null)
        {
            return Result.Failure<AssetDisposalResult>(AssetErrors.NotFound);
        }

        if (asset.Status != AssetStatus.Active)
        {
            return Result.Failure<AssetDisposalResult>(AssetErrors.Disposed);
        }

        if (command.Date > OrganizationCalendar.Today(timeProvider) || command.Date < asset.AcquiredOn)
        {
            return Result.Failure<AssetDisposalResult>(command.Date < asset.AcquiredOn ? AssetErrors.DateBeforeAcquired : FinanceErrors.FutureDate);
        }

        int disposalIndex = AssetDepreciationCalculator.Index(command.Date.Year, command.Date.Month);
        List<AssetDepreciation> rows = await db.AssetDepreciation.AsNoTracking().ApplyFundScope(db, fundContext).Where(d => d.AssetId == asset.Id).ToListAsync(ct);
        if (rows.Any(r => AssetDepreciationCalculator.Index(r.Year, r.Month) > disposalIndex))
        {
            return Result.Failure<AssetDisposalResult>(AssetErrors.HasDepreciation);
        }

        decimal? saleAmount = null;
        if (command.SaleTransactionId is Guid saleId)
        {
            FinancialTransaction? sale = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == saleId, ct);
            if (sale is null || sale.Type != TransactionType.Income || sale.Status != TransactionStatus.Approved || sale.ReversedByTransactionId is not null
                || sale.FundId != asset.FundId
                || await db.FixedAssets.ApplyFundScope(fundContext).AnyAsync(a => a.IsActive && a.Id != asset.Id && a.SaleTransactionId == saleId, ct))
            {
                return Result.Failure<AssetDisposalResult>(AssetErrors.SaleInvalid);
            }

            saleAmount = sale.Amount;
        }

        EnumInput.TryParseDefined(command.Type, out DisposalType type);
        Result markDisposedResult = asset.MarkDisposed(command.Date, type, command.SaleTransactionId, command.Reason.Trim());
        if (markDisposedResult.IsFailure)
        {
            return markDisposedResult.Error;
        }

        await db.SaveChangesAsync(ct);
        decimal book = asset.Cost - asset.OpeningDepreciation - rows.Sum(r => r.Amount);
        return Result.Success(new AssetDisposalResult(book, saleAmount, saleAmount is decimal s ? s - book : null));
    }
}

/// <summary>Finance.Assets.Dispose. Back to Active while no depreciation month after the disposal month has been run
/// (D-34, 409 <c>Asset.LaterRunExists</c>) - a run for those months skipped this asset.</summary>
internal sealed class RestoreAssetHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<RestoreAssetCommand>
{
    public async Task<Result> HandleAsync(RestoreAssetCommand command, CancellationToken ct = default)
    {
        await AssetLock.AcquireAsync(db, ct);
        FixedAsset? asset = await db.FixedAssets.ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == command.Id && a.IsActive, ct);
        if (asset is null)
        {
            return Result.Failure(AssetErrors.NotFound);
        }

        if (asset.Status != AssetStatus.Disposed || asset.DisposedOn is not DateOnly disposed)
        {
            return Result.Failure(AssetErrors.NotDisposed);
        }

        int y = disposed.Year;
        int m = disposed.Month;
        if (await db.AssetDepreciation.ApplyFundScope(db, fundContext).AnyAsync(d => d.Year > y || d.Year == y && d.Month > m, ct))
        {
            return Result.Failure(AssetErrors.LaterRunExists);
        }

        Result restoreResult = asset.Restore();
        if (restoreResult.IsFailure)
        {
            return restoreResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------- the depreciation run and its undo ----------------

internal sealed class RunDepreciationValidator : AbstractValidator<RunDepreciationCommand>
{
    public RunDepreciationValidator() =>
        RuleFor(c => c).Must(c => AssetInput.ValidMonth(c.Year, c.Month)).WithName("Month").WithMessage("الشهر من 1 إلى 12 والسنة من 2000 إلى 2100.");
}

internal sealed class UndoDepreciationValidator : AbstractValidator<UndoDepreciationCommand>
{
    public UndoDepreciationValidator() =>
        RuleFor(c => c).Must(c => AssetInput.ValidMonth(c.Year, c.Month)).WithName("Month").WithMessage("الشهر من 1 إلى 12 والسنة من 2000 إلى 2100.");
}

/// <summary>
/// Finance.Assets.Depreciate. R6: a completed month only (before the current month, 409 <c>Asset.MonthNotClosed</c>).
/// Every Active asset (or one disposed in or after a written month) in the caller's funds gets every missing month up to
/// the requested one (<see cref="AssetDepreciationCalculator"/>), under one run id. Idempotent: the PK is
/// (asset, year, month), and a month already written is never missing, so a re-run writes 0 rows.
/// </summary>
internal sealed class RunDepreciationHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : ICommandHandler<RunDepreciationCommand, DepreciationRunResult>
{
    public async Task<Result<DepreciationRunResult>> HandleAsync(RunDepreciationCommand command, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        int requested = AssetDepreciationCalculator.Index(command.Year, command.Month);
        if (requested >= AssetDepreciationCalculator.Index(today.Year, today.Month))
        {
            return Result.Failure<DepreciationRunResult>(AssetErrors.MonthNotClosed);
        }

        await AssetLock.AcquireAsync(db, ct);
        DateOnly firstOfNext = new DateOnly(command.Year, command.Month, 1).AddMonths(1);
        List<FixedAsset> assets = await db.FixedAssets.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.IsActive && a.LifeYears > 0 && a.AcquiredOn < firstOfNext)
            .OrderBy(a => a.Number).ThenBy(a => a.Id)
            .ToListAsync(ct);
        Guid[] ids = [.. assets.Select(a => a.Id)];
        var last = (await db.AssetDepreciation.AsNoTracking().ApplyFundScope(db, fundContext)
                .Where(d => ids.Contains(d.AssetId))
                .GroupBy(d => d.AssetId)
                .Select(g => g.OrderByDescending(d => d.Year).ThenByDescending(d => d.Month).Select(d => new { d.AssetId, d.Year, d.Month, d.AccumulatedAfter }).First())
                .ToListAsync(ct))
            .ToDictionary(d => d.AssetId);

        var runId = Guid.CreateVersion7();
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var lines = new List<DepreciationRunLine>();
        int count = 0;
        foreach (FixedAsset asset in assets)
        {
            (int, int, decimal)? previous = last.TryGetValue(asset.Id, out var l) ? (l.Year, l.Month, l.AccumulatedAfter) : null;
            IReadOnlyList<DepreciationMonth> months = AssetDepreciationCalculator.MissingMonths(asset, previous, command.Year, command.Month);
            if (months.Count == 0)
            {
                continue;
            }

            foreach (DepreciationMonth month in months)
            {
                Result<AssetDepreciation> row = AssetDepreciation.Create(asset.Id, month.Year, month.Month, month.Amount, month.AccumulatedAfter, runId, now);
                if (row.IsFailure)
                {
                    return row.Error;
                }

                db.Add(row.Value!);
            }

            count += months.Count;
            lines.Add(new DepreciationRunLine(asset.Id, asset.Number, asset.NameAr, months.Count, months.Sum(m => m.Amount), months[^1].AccumulatedAfter));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new DepreciationRunResult(count == 0 ? null : runId, count, lines.Sum(l => l.Amount), lines));
    }
}

/// <summary>Finance.Assets.Depreciate. Deletes the rows of the LATEST month that has rows in the caller's funds, and only
/// that month (409 <c>Asset.NotLatestRun</c> for an earlier one) - a recorded BR-007 exception: a depreciation row is a
/// computed figure, re-derivable by re-running, not a business document.</summary>
internal sealed class UndoDepreciationHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<UndoDepreciationCommand, int>
{
    public async Task<Result<int>> HandleAsync(UndoDepreciationCommand command, CancellationToken ct = default)
    {
        await AssetLock.AcquireAsync(db, ct);
        var latest = await db.AssetDepreciation.AsNoTracking().ApplyFundScope(db, fundContext)
            .OrderByDescending(d => d.Year).ThenByDescending(d => d.Month)
            .Select(d => new { d.Year, d.Month })
            .FirstOrDefaultAsync(ct);
        if (latest is null)
        {
            return Result.Failure<int>(AssetErrors.NothingToUndo);
        }

        if (latest.Year != command.Year || latest.Month != command.Month)
        {
            return Result.Failure<int>(AssetErrors.NotLatestRun);
        }

        int deleted = await db.AssetDepreciation.ApplyFundScope(db, fundContext)
            .Where(d => d.Year == command.Year && d.Month == command.Month)
            .ExecuteDeleteAsync(ct);
        return Result.Success(deleted);
    }
}

// ---------------- reads ----------------

internal sealed class GetAssetsValidator : AbstractValidator<GetAssetsQuery>
{
    public GetAssetsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out AssetStatus _)).WithMessage("الحالة غير معروفة.");
        RuleFor(q => q.Search).MaximumLength(100);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>Finance.Assets.View. The register: cost, accumulated (opening depreciation + rows), book value and monthly
/// per asset; totals over the whole filter. Removed assets (R5) are not listed. A fixed number of queries.</summary>
internal sealed class GetAssetsHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, ISupplierDirectory suppliers)
    : IQueryHandler<GetAssetsQuery, AssetRegister>
{
    public async Task<Result<AssetRegister>> HandleAsync(GetAssetsQuery query, CancellationToken ct = default)
    {
        AssetStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out AssetStatus s) ? s : null;
        string? pattern = LikePattern.Contains(query.Search);
        IQueryable<FixedAsset> assets = db.FixedAssets.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.IsActive
                && (query.CategoryId == null || a.CategoryId == query.CategoryId)
                && (query.FundId == null || a.FundId == query.FundId)
                && (status == null || a.Status == status)
                && (query.CustodianId == null || a.CustodianEmployeeId == query.CustodianId));
        if (pattern is not null)
        {
            assets = assets.Where(a => EF.Functions.ILike(a.NameAr, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(a.Number, pattern, LikePattern.EscapeChar));
        }

        decimal cost = await assets.SumAsync(a => (decimal?)a.Cost, ct) ?? 0m;
        decimal opening = await assets.SumAsync(a => (decimal?)a.OpeningDepreciation, ct) ?? 0m;
        decimal rowsTotal = await db.AssetDepreciation.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(d => assets.Any(a => a.Id == d.AssetId)).SumAsync(d => (decimal?)d.Amount, ct) ?? 0m;
        decimal accumulated = opening + rowsTotal;
        PagedList<FixedAsset> page = await assets.OrderBy(a => a.Number).ThenBy(a => a.Id).ToPagedListAsync(query.Export ? null : query.Page, query.PageSize, ct);
        IReadOnlyList<AssetItem> items = await AssetReads.MapAsync(db, fundContext, employees, suppliers, page, ct);
        return Result.Success(new AssetRegister(new PagedList<AssetItem>(items, page.TotalCount), cost, accumulated, cost - accumulated));
    }
}

internal sealed class GetAssetHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, ISupplierDirectory suppliers)
    : IQueryHandler<GetAssetQuery, AssetDetail>
{
    public async Task<Result<AssetDetail>> HandleAsync(GetAssetQuery query, CancellationToken ct = default)
    {
        FixedAsset? asset = await db.FixedAssets.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(a => a.Id == query.Id && a.IsActive, ct);
        if (asset is null)
        {
            return Result.Failure<AssetDetail>(AssetErrors.NotFound);
        }

        IReadOnlyList<AssetItem> item = await AssetReads.MapAsync(db, fundContext, employees, suppliers, [asset], ct);
        List<AssetDepreciationRow> rows = await db.AssetDepreciation.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(d => d.AssetId == asset.Id)
            .OrderBy(d => d.Year).ThenBy(d => d.Month)
            .Select(d => new AssetDepreciationRow(d.Year, d.Month, d.Amount, d.AccumulatedAfter, d.RunId, d.CreatedAtUtc))
            .ToListAsync(ct);
        return Result.Success(new AssetDetail(item[0], rows));
    }
}

/// <summary>Finance.Assets.View. The audit interceptor's rows for the asset (custody, location and every other change),
/// oldest first - the v1 document-history pattern.</summary>
internal sealed class GetAssetHistoryHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetAssetHistoryQuery, IReadOnlyList<AssetHistoryItem>>
{
    public async Task<Result<IReadOnlyList<AssetHistoryItem>>> HandleAsync(GetAssetHistoryQuery query, CancellationToken ct = default)
    {
        if (!await db.FixedAssets.AsNoTracking().ApplyFundScope(fundContext).AnyAsync(a => a.Id == query.Id, ct))
        {
            return Result.Failure<IReadOnlyList<AssetHistoryItem>>(AssetErrors.NotFound);
        }

        string entityId = query.Id.ToString();
        List<AuditLog> audits = await db.Set<AuditLog>().AsNoTracking()
            .Where(a => a.EntityName == nameof(FixedAsset) && a.EntityId == entityId)
            .OrderBy(a => a.Timestamp).ThenBy(a => a.Id)
            .ToListAsync(ct);
        Guid[] people = [.. audits.Select(a => Guid.TryParse(a.UserId, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct()];
        var names = (await employees.GetAsync(people, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        return Result.Success<IReadOnlyList<AssetHistoryItem>>([.. audits.Select(a =>
        {
            Guid? who = Guid.TryParse(a.UserId, out Guid g) ? g : null;
            return new AssetHistoryItem(
                a.Timestamp.UtcDateTime, a.Action.ToString(), who, who is Guid w && names.TryGetValue(w, out string? n) ? n : null,
                a.ChangedColumns, a.OldValues, a.NewValues);
        })]);
    }
}

/// <summary>Asset rows with their names and depreciation totals - one query per name table, never one per row.</summary>
internal static class AssetReads
{
    public static async Task<IReadOnlyList<AssetItem>> MapAsync(
        FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees, ISupplierDirectory suppliers, IReadOnlyList<FixedAsset> assets,
        CancellationToken ct)
    {
        Guid[] ids = [.. assets.Select(a => a.Id)];
        var depreciation = (await db.AssetDepreciation.AsNoTracking().ApplyFundScope(db, fundContext)
                .Where(d => ids.Contains(d.AssetId))
                .GroupBy(d => d.AssetId)
                .Select(g => new { AssetId = g.Key, Sum = g.Sum(d => d.Amount), Last = g.Max(d => d.Year * 12 + d.Month - 1) })
                .ToListAsync(ct))
            .ToDictionary(d => d.AssetId);
        Guid[] categoryIds = [.. assets.Select(a => a.CategoryId).Distinct()];
        Dictionary<Guid, string> categories = await db.AssetCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Guid[] fundIds = [.. assets.Select(a => a.FundId).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Guid[] purchaseIds = [.. assets.Select(a => a.PurchaseTransactionId).OfType<Guid>()];
        Dictionary<Guid, string> purchases = purchaseIds.Length == 0 ? []
            : await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).Where(t => purchaseIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Number, ct);
        Guid[] donorIds = [.. assets.Select(a => a.DonorSupplierId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> donors = donorIds.Length == 0 ? [] : (await suppliers.GetAsync(donorIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        Guid[] custodianIds = [.. assets.Select(a => a.CustodianEmployeeId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> custodians = custodianIds.Length == 0 ? [] : (await employees.GetAsync(custodianIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        return [.. assets.Select(a =>
        {
            decimal rows = depreciation.TryGetValue(a.Id, out var d) ? d.Sum : 0m;
            (int Year, int Month)? last = d is null ? null : AssetDepreciationCalculator.FromIndex(d.Last);
            decimal accumulated = a.OpeningDepreciation + rows;
            return new AssetItem(
                a.Id, a.Number, a.NameAr, a.CategoryId, categories.GetValueOrDefault(a.CategoryId, ""), a.FundId, funds.GetValueOrDefault(a.FundId, ""),
                a.Source.ToString(), a.AcquiredOn, a.Cost, a.OpeningDepreciation, a.LifeYears, a.Monthly, accumulated, a.Cost - accumulated,
                last?.Year, last?.Month, a.PurchaseTransactionId, a.PurchaseTransactionId is Guid p ? purchases.GetValueOrDefault(p) : null,
                a.DonorSupplierId, a.DonorSupplierId is Guid ds ? donors.GetValueOrDefault(ds) : null, a.Location, a.CustodianEmployeeId,
                a.CustodianEmployeeId is Guid c ? custodians.GetValueOrDefault(c) : null, a.Notes, a.Status.ToString(), a.DisposedOn,
                a.DisposalType?.ToString(), a.SaleTransactionId, a.DisposalReason, a.IsActive);
        })];
    }
}
