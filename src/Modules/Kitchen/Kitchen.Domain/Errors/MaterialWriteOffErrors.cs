using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MaterialWriteOffErrors
{
    public static readonly Error NotFound = Error.NotFound("MaterialWriteOff.NotFound", "Material write-off was not found.");
    public static readonly Error NotDraft = Error.Conflict("MaterialWriteOff.NotDraft", "This write-off is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("MaterialWriteOff.NoItems", "A write-off needs at least one line before it can be confirmed.");

}
