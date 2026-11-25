using SharedKernel;

namespace Hr.Domain.Errors;

internal static class OrganizationErrors
{
    public static readonly Error LogoInvalid = Error.BadRequest(
        "Organization.LogoInvalid", "The logo must be a PNG or JPEG image of at most 1 MB.");
}
