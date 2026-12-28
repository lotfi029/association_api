using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>The sponsor or the family a document pays, or takes money from.</summary>
internal static class PartyErrors
{
    public static readonly Error Inactive = Error.Conflict("Party.Inactive", "The party is inactive; no new movement is allowed.");
}
