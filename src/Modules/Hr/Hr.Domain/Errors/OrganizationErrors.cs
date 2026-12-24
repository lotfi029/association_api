using System.Globalization;
using Hr.Domain.Organization;
using SharedKernel;

namespace Hr.Domain.Errors;

internal static class OrganizationErrors
{
    public static readonly Error LogoInvalid = Error.BadRequest(
        "Organization.LogoInvalid", "The logo must be a PNG or JPEG image of at most 1 MB.");

    /// <summary>OP-80: a coded error rather than a validator message, because a validator message is Arabic only.</summary>
    public static readonly Error SignInLineTooLong = Error.BadRequest(
        "Organization.SignInLineTooLong", "A line of the sign-in page's text can be at most {0} characters.")
        with
    { Args = [OrganizationProfile.MaxSignInLineLength.ToString(CultureInfo.InvariantCulture)] };
}
