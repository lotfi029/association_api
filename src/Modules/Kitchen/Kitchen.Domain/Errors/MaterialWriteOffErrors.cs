using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MaterialWriteOffErrors
{
    /// <summary>«الصادر» shows returns and write-offs in one list: an id that is neither, or of a kind the caller may not see.</summary>
    public static readonly Error OutNotFound = Error.NotFound("MaterialOut.NotFound", "The return or write-off was not found.");

    public static readonly Error NotFound = Error.NotFound("MaterialWriteOff.NotFound", "Material write-off was not found.");
    public static readonly Error NotDraft = Error.Conflict("MaterialWriteOff.NotDraft", "This write-off is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("MaterialWriteOff.NoItems", "A write-off needs at least one line before it can be confirmed.");

}
