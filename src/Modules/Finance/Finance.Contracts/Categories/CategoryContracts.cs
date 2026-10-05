using BuildingBlocks.Messaging;

namespace Finance.Contracts.Categories;

/// <summary><see cref="Direction"/> is <c>Income</c> or <c>Expense</c>; <see cref="AppliesTo"/> is <c>AnyFund</c>,
/// <c>General</c>, <c>Kitchen</c> or (rev. 2) <c>Loan</c>; <see cref="Kind"/> (rev. 2) is <c>Normal</c>, <c>LoanPayout</c>,
/// <c>LoanRepayment</c>, <c>AssetPurchase</c>, <c>Payroll</c> or <c>Settlement</c>.</summary>
public sealed record CategorySummary(
    Guid Id, string Code, string NameAr, string? NameEn, string Direction, string AppliesTo, Guid? ParentId, bool IsSystem, bool IsActive, string Kind = "Normal");

public sealed record GetCategoriesQuery(string? Direction, string? AppliesTo, bool IncludeInactive) : IQuery<IReadOnlyList<CategorySummary>>;

public sealed record CreateCategoryCommand(
    string Code, string NameAr, string? NameEn, string Direction, string AppliesTo, Guid? ParentId) : ICommand<Guid>;

public sealed record UpdateCategoryCommand(Guid Id, string NameAr, string? NameEn, string AppliesTo, Guid? ParentId) : ICommand;

public sealed record SetCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;
