using Inventory.Domain.Items;
using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ItemGroupErrors
{
    public static readonly Error NotFound = Error.NotFound("Category.NotFound", "Category was not found.");

    public static readonly Error ParentNotFound = Error.BadRequest("Category.ParentNotFound", "Parent category was not found.");

    /// <summary>CAT: the tree is at most <see cref="Lookups.ProductCategory.MaxDepth"/> levels deep.</summary>
    public static readonly Error TooDeep =
        Error.BadRequest("Category.TooDeep", "The category tree can be at most {0} levels deep.") with { Args = [Items.ItemGroup.MaxDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)] };

    public static readonly Error Cycle =
        Error.BadRequest("Category.Cycle", "A category cannot be moved under one of its own sub-categories.");

    public static readonly Error ParentInactive =
        Error.Conflict("Category.ParentInactive", "The parent category is inactive.");

    public static readonly Error HasActiveChildren =
        Error.Conflict("Category.HasActiveChildren", "Deactivate the category's sub-categories first.");

    public static readonly Error CannotBeOwnParent =
        Error.BadRequest("Category.CannotBeOwnParent", "A category cannot be its own parent.");
}
