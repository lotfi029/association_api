namespace Beneficiaries.Application.Features;

/// <summary>FC-FIX-2 (Part C): the seeded needs-tree roots the code names (fixed ids from <c>FamilyCaseDataV1</c>, F9) - one
/// place, not a literal per file.</summary>
internal static class NeedRoots
{
    public static readonly Guid Medical = Guid.Parse("0f1c0205-0000-7000-8000-000001000000");
    public static readonly Guid Marriage = Guid.Parse("0f1c0205-0000-7000-8000-000002000000");
}
