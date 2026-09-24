using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ProductCategoryErrors
{
    public static readonly Error NotFound = Error.NotFound("Category.NotFound", "Category was not found.");

    public static readonly Error ParentNotFound = Error.BadRequest("Category.ParentNotFound", "Parent category was not found.");

    /// <summary>FR-CAT-001: one level of nesting only.</summary>
    public static readonly Error ParentMustBeTopLevel =
        Error.BadRequest("Category.ParentMustBeTopLevel", "A category's parent must itself be a top-level category.");

    public static readonly Error CannotBeOwnParent =
        Error.BadRequest("Category.CannotBeOwnParent", "A category cannot be its own parent.");
}
