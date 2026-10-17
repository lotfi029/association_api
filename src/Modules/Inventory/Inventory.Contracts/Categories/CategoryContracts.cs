using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Categories;

public sealed record CategorySummary(Guid Id, string NameAr, Guid? ParentCategoryId, bool IsActive);

public sealed record GetCategoriesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<CategorySummary>>;

public sealed record CreateCategoryCommand(string NameAr, Guid? ParentCategoryId) : ICommand<Guid>;

public sealed record UpdateCategoryCommand(Guid Id, string NameAr, Guid? ParentCategoryId) : ICommand;

public sealed record SetCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;
