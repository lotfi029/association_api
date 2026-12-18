using System.Globalization;
using SharedKernel;

namespace Suppliers.Domain.Errors;

internal static class SupplierErrors
{
    public static readonly Error NotFound = Error.NotFound("Supplier.NotFound", "Supplier was not found.");

    /// <summary>KPW: the seeded «الجمعية» supplier stays active and keeps its type.</summary>
    public static readonly Error SystemLocked = Error.Conflict("Supplier.SystemLocked", "The association supplier can't be deactivated or change type.");

    /// <summary>RVF / PNK D13: a supplier named by live documents keeps a type those documents' rules allow; Args = the
    /// numbers.</summary>
    public static Error HasSponsorships(IEnumerable<string> numbers) =>
        Error.Conflict("Supplier.HasSponsorships", "The supplier is named by open documents ({0}) whose rules don't allow the new type.")
        with
        { Args = [string.Join("، ", numbers)] };

    /// <summary>PTY rule 10 follow-up: a feature's rule can't drop a type whose suppliers are still named under that feature
    /// (live documents, a party account with movement). Args {0} = at most the first 20 numbers (then «و N غيرها»); the full
    /// sorted list is the <c>numbers</c> extension.</summary>
    public static Error TypeRuleInUse(IReadOnlyList<string> numbers) =>
        Error.Conflict("SupplierType.RuleInUse", "Suppliers of this type are still named by ({0}); the type can't be removed from this rule.")
        with
        {
            Args = [numbers.Count > MaxListed
                ? string.Join("، ", numbers.Take(MaxListed)) + string.Create(CultureInfo.InvariantCulture, $" و{numbers.Count - MaxListed} غيرها")
                : string.Join("، ", numbers)],
            Extensions = new Dictionary<string, object?> { ["numbers"] = numbers },
        };

    private const int MaxListed = 20;

    public static readonly Error TypeNotFound = Error.NotFound("SupplierType.NotFound", "Supplier type was not found.");
    public static readonly Error TypeInactive = Error.Conflict("SupplierType.Inactive", "The supplier type is inactive.");
    public static readonly Error TypeNameTaken = Error.Conflict("SupplierType.NameTaken", "Another supplier type has this name.");
    public static readonly Error FeatureUnknown = Error.NotFound("SupplierRule.FeatureUnknown", "Unknown supplier rule.");
    public static readonly Error RuleEmpty = Error.BadRequest("SupplierRule.Empty", "A rule must allow at least one supplier type.");

    /// <summary>The shared lookup-order codes (J), reused so one resx entry serves every module.</summary>
    public static Error SortOrderTaken(int sortOrder, string holderNameAr) =>
        Error.Conflict("Lookup.SortOrderTaken", "Order {0} is already used by {1}.") with { Args = [sortOrder.ToString(System.Globalization.CultureInfo.InvariantCulture), holderNameAr] };

    public static readonly Error ReorderInvalid = Error.BadRequest(
        "Lookup.ReorderInvalid", "The new order must name each row once, with distinct orders of 1 or more.");

    public static readonly Error ReorderScope = Error.BadRequest(
        "Lookup.ReorderScope", "Every row of a reorder must exist and share one scope.");
}
