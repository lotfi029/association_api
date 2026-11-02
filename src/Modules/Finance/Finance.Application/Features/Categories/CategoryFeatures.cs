using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts.Categories;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Categories;

/// <summary>Finance.Categories.View. Master data - not fund-scoped (a category is not money). Unknown filter values are a
/// 400, never "no filter" (INV-FIX-4/M4).</summary>
internal sealed class GetCategoriesHandler(FinanceDbContext db) : IQueryHandler<GetCategoriesQuery, IReadOnlyList<CategorySummary>>
{
    public async Task<Result<IReadOnlyList<CategorySummary>>> HandleAsync(GetCategoriesQuery query, CancellationToken ct = default)
    {
        CategoryDirection? direction = null;
        CategoryAppliesTo? appliesTo = null;
        if (query.Direction is not null)
        {
            if (!EnumInput.TryParseDefined(query.Direction, out CategoryDirection d))
            {
                return Result.Failure<IReadOnlyList<CategorySummary>>(FinanceErrors.CategoryDirectionInvalid);
            }

            direction = d;
        }

        if (query.AppliesTo is not null)
        {
            if (!EnumInput.TryParseDefined(query.AppliesTo, out CategoryAppliesTo a))
            {
                return Result.Failure<IReadOnlyList<CategorySummary>>(FinanceErrors.CategoryAppliesToInvalid);
            }

            appliesTo = a;
        }

        List<TransactionCategory> rows = await db.TransactionCategories.AsNoTracking()
            .Where(c => direction == null || c.Direction == direction)
            .Where(c => appliesTo == null || c.AppliesTo == appliesTo)
            .Where(c => query.IncludeInactive || c.IsActive)
            .OrderBy(c => c.Direction).ThenBy(c => c.Code)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<CategorySummary>>([.. rows.Select(CategoryMap.ToSummary)]);
    }
}

internal static class CategoryMap
{
    public static CategorySummary ToSummary(TransactionCategory c) =>
        new(c.Id, c.Code, c.NameAr, c.Direction.ToString(), c.AppliesTo.ToString(), c.ParentId, c.IsSystem, c.IsActive, c.Kind.ToString());

    /// <summary>A parent must be an active top-level category of the same direction (one level of nesting, plan §1).</summary>
    public static async Task<bool> ParentIsValidAsync(FinanceDbContext db, Guid? parentId, CategoryDirection direction, Guid? selfId, CancellationToken ct) =>
        parentId is null
        || parentId != selfId && await db.TransactionCategories.AnyAsync(
            p => p.Id == parentId && p.ParentId == null && p.IsActive && p.Direction == direction, ct);
}

internal sealed class CreateCategoryValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(30);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Direction).Must(d => EnumInput.TryParseDefined(d, out CategoryDirection _)).WithMessage("الاتجاه يجب أن يكون إيراد (Income) أو مصروف (Expense).");
        RuleFor(c => c.AppliesTo).Must(a => EnumInput.TryParseDefined(a, out CategoryAppliesTo _)).WithMessage("نطاق البند يجب أن يكون AnyFund أو General أو Kitchen أو Loan.");
    }
}

/// <summary>Finance.Categories.Manage. Code unique (and immutable), name unique per direction, parent one level deep.</summary>
internal sealed class CreateCategoryHandler(FinanceDbContext db) : ICommandHandler<CreateCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateCategoryCommand command, CancellationToken ct = default)
    {
        CategoryDirection direction = EnumInput.TryParseDefined(command.Direction, out CategoryDirection d) ? d : CategoryDirection.Income;
        CategoryAppliesTo appliesTo = EnumInput.TryParseDefined(command.AppliesTo, out CategoryAppliesTo a) ? a : CategoryAppliesTo.AnyFund;
        string code = command.Code.Trim().ToUpperInvariant();
        string nameAr = command.NameAr.Trim();

        if (await db.TransactionCategories.AnyAsync(c => c.Code == code, ct))
        {
            return Result.Failure<Guid>(FinanceErrors.CategoryCodeTaken);
        }

        if (await db.TransactionCategories.AnyAsync(c => c.Direction == direction && c.NameAr == nameAr, ct))
        {
            return Result.Failure<Guid>(FinanceErrors.CategoryNameTaken);
        }

        if (!await CategoryMap.ParentIsValidAsync(db, command.ParentId, direction, null, ct))
        {
            return Result.Failure<Guid>(FinanceErrors.CategoryParentInvalid);
        }

        Result<TransactionCategory> categoryResult = TransactionCategory.Create(code, nameAr, direction, appliesTo, command.ParentId).AddTo(db.TransactionCategories);
        if (categoryResult.IsFailure)
        {
            return categoryResult.Error;
        }

        TransactionCategory category = categoryResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(category.Id);
    }
}

internal sealed class UpdateCategoryValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.AppliesTo).Must(a => EnumInput.TryParseDefined(a, out CategoryAppliesTo _)).WithMessage("نطاق البند يجب أن يكون AnyFund أو General أو Kitchen أو Loan.");
    }
}

/// <summary>Finance.Categories.Manage. A system category keeps its <c>AppliesTo</c> and has no parent (409
/// <c>Finance.SystemCategory</c>) - its name can change. The direction and the code never change.</summary>
internal sealed class UpdateCategoryHandler(FinanceDbContext db) : ICommandHandler<UpdateCategoryCommand>
{
    public async Task<Result> HandleAsync(UpdateCategoryCommand command, CancellationToken ct = default)
    {
        TransactionCategory? category = await db.TransactionCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(FinanceErrors.CategoryNotFound);
        }

        CategoryAppliesTo appliesTo = EnumInput.TryParseDefined(command.AppliesTo, out CategoryAppliesTo a) ? a : category.AppliesTo;
        if (category.IsSystem && (appliesTo != category.AppliesTo || command.ParentId is not null))
        {
            return Result.Failure(FinanceErrors.SystemCategory);
        }

        string nameAr = command.NameAr.Trim();
        if (await db.TransactionCategories.AnyAsync(c => c.Id != category.Id && c.Direction == category.Direction && c.NameAr == nameAr, ct))
        {
            return Result.Failure(FinanceErrors.CategoryNameTaken);
        }

        bool hasChildren = await db.TransactionCategories.AnyAsync(c => c.ParentId == category.Id, ct);
        if (command.ParentId is not null && hasChildren || !await CategoryMap.ParentIsValidAsync(db, command.ParentId, category.Direction, category.Id, ct))
        {
            return Result.Failure(FinanceErrors.CategoryParentInvalid);
        }

        Result updateResult = category.Update(nameAr, appliesTo, command.ParentId);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Categories.Manage (plan route <c>POST /categories/{id}/status</c>). A system category is never
/// deactivated (409 <c>Finance.SystemCategory</c>) - the sponsorship payments and the vendor-receipt drafts use them.</summary>
internal sealed class SetCategoryActiveHandler(FinanceDbContext db) : ICommandHandler<SetCategoryActiveCommand>
{
    public async Task<Result> HandleAsync(SetCategoryActiveCommand command, CancellationToken ct = default)
    {
        TransactionCategory? category = await db.TransactionCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(FinanceErrors.CategoryNotFound);
        }

        if (command.IsActive)
        {
            category.Activate();

        }
        else
        {
            if (category.IsSystem)
            {
                return Result.Failure(FinanceErrors.SystemCategory);
            }

            Result deactivateResult = category.Deactivate();
            if (deactivateResult.IsFailure)
            {
                return deactivateResult.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
