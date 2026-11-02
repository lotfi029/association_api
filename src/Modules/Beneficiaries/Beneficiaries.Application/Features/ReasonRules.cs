using Beneficiaries.Domain;

namespace Beneficiaries.Application.Features;

/// <summary>FC-FIX-2 (Part C): the one minimum for a written reason (a status, a waiting flag, a waiting or cancelled
/// line) - the same 3 characters as a restructure's <see cref="FamilyEvent.ReasonTextMin"/>.</summary>
internal static class ReasonRules
{
    public const int MinLength = FamilyEvent.ReasonTextMin;

    public static bool TooShort(string? reason) => string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < MinLength;
}
