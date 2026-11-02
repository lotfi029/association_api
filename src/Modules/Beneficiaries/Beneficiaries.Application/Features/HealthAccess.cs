using Beneficiaries.Contracts;
using BuildingBlocks;

namespace Beneficiaries.Application.Features;

/// <summary>FC-FIX-2 (Part C): the one test for the health permission (F4, rule 13) - every path that shows, hides or
/// filters health data asks this.</summary>
internal static class HealthAccess
{
    public static bool HasHealth(this ICurrentUser user) => user.HasPermission(BeneficiariesPermissions.Members.Health);
}
