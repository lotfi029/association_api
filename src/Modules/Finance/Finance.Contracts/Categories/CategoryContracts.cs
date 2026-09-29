using BuildingBlocks.Messaging;

namespace Finance.Contracts.Categories;

/// <summary><see cref="Direction"/> is <c>Income</c> or <c>Expense</c>; <see cref="AppliesTo"/> is <c>AnyFund</c>,
/// <c>General</c> or <c>Kitchen</c>.</summary>
public sealed record CategorySummary(
    Guid Id, string Code, string NameAr, string? NameEn, string Direction, string AppliesTo, Guid? ParentId, bool IsSystem, bool IsActive);

public sealed record GetCategoriesQuery(string? Direction, string? AppliesTo, bool IncludeInactive) : IQuery<IReadOnlyList<CategorySummary>>;

public sealed record CreateCategoryCommand(
    string Code, string NameAr, string? NameEn, string Direction, string AppliesTo, Guid? ParentId) : ICommand<Guid>;

public sealed record UpdateCategoryCommand(Guid Id, string NameAr, string? NameEn, string AppliesTo, Guid? ParentId) : ICommand;

public sealed record SetCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;
