using SharedKernel;

namespace Suppliers.Domain.Errors;

internal static class SupplierErrors
{
    public static readonly Error NotFound = Error.NotFound("Supplier.NotFound", "Supplier was not found.");

    /// <summary>RVF: a supplier that still sponsors (an open sponsorship) can't become a Vendor; Args = the numbers.</summary>
    public static Error HasSponsorships(IEnumerable<string> numbers) =>
        Error.Conflict("Supplier.HasSponsorships", "The supplier has open sponsorships ({0}) and can't become a vendor.")
        with
        { Args = [string.Join("، ", numbers)] };
}
