using SharedKernel;

namespace Suppliers.Domain.Errors;

internal static class SupplierErrors
{
    public static readonly Error NotFound = Error.NotFound("Supplier.NotFound", "Supplier was not found.");

    /// <summary>KPW: the seeded «الجمعية» supplier stays active and keeps its type.</summary>
    public static readonly Error SystemLocked = Error.Conflict("Supplier.SystemLocked", "The association supplier can't be deactivated or change type.");

    /// <summary>RVF: a supplier that still sponsors (an open sponsorship) can't become a Vendor; Args = the numbers.</summary>
    public static Error HasSponsorships(IEnumerable<string> numbers) =>
        Error.Conflict("Supplier.HasSponsorships", "The supplier has open sponsorships or meal distributions ({0}) and can't become a vendor.")
        with
        { Args = [string.Join("، ", numbers)] };
}
