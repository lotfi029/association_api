using System.Diagnostics.CodeAnalysis;
using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>DR (domain Result): the domain never throws - a broken argument or a broken invariant comes back as one of
/// these. The validators and the handlers' own state checks run first, so an API caller normally never sees them; they
/// make a missed check a coded 400, never a 500. The code strings are shared by every module's <c>DomainErrors</c>
/// (one resx entry per code).</summary>
internal static class DomainErrors
{
    public static readonly Error NameRequired = Error.BadRequest("Domain.NameRequired", "A name is required.");
    public static readonly Error IdRequired = Error.BadRequest("Domain.IdRequired", "A required id is missing.");
    public static readonly Error NumberRequired = Error.BadRequest("Domain.NumberRequired", "A number is required.");
    public static readonly Error ValueRequired = Error.BadRequest("Domain.ValueRequired", "A required value is missing.");
    public static readonly Error ValueOutOfRange = Error.BadRequest("Domain.ValueOutOfRange", "A value is outside its allowed range.");
    public static readonly Error ValueInvalid = Error.BadRequest("Domain.ValueInvalid", "A value is not valid here.");

    public static bool Blank([NotNullWhen(false)] string? value) => string.IsNullOrWhiteSpace(value);
}
