using System.Globalization;
using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>J (D-7): the setup lookups' shared errors.</summary>
internal static class LookupErrors
{
    /// <summary>A display order already held by another row of the same scope. Args: the order, the holder's name.</summary>
    public static Error SortOrderTaken(int sortOrder, string holderNameAr) =>
        Error.Conflict("Lookup.SortOrderTaken", "Order {0} is already used by {1}.")
        with
        { Args = [sortOrder.ToString(CultureInfo.InvariantCulture), holderNameAr] };

    public static readonly Error ReorderInvalid = Error.BadRequest(
        "Lookup.ReorderInvalid", "The new order must name each row once, with distinct orders of 1 or more.");

    public static readonly Error ReorderScope = Error.BadRequest(
        "Lookup.ReorderScope", "Every row of a reorder must exist and share one scope.");
}
