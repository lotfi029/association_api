using Beneficiaries.Contracts;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Waiting;

/// <summary>A need as a notification may name it: by its family alone. What is needed, for whom and how much stay here.</summary>
internal sealed record WaitingNeed(Guid Id, NeedKind Kind, DateOnly? NeededBy, string FamilyNameAr, bool IsHealth)
{
    /// <summary>A health need is told only to who may see health data (F4), as it is hidden from everyone else on every read.</summary>
    public IReadOnlyList<string> AlsoNeeds(params string[] others) => IsHealth ? [.. others, BeneficiariesPermissions.Members.Health] : others;
}

internal static class WaitingNeeds
{
    public static async Task<List<WaitingNeed>> ReadAsync(BeneficiariesDbContext db, IQueryable<Need> needs, CancellationToken ct)
    {
        IQueryable<Guid> health = SensitiveNeeds.CategoryIds(db);
        return await (
            from n in needs
            join f in db.Families on n.FamilyId equals f.Id
            select new WaitingNeed(n.Id, n.Kind, n.NeededBy, f.NameAr, health.Contains(n.CategoryId))).ToListAsync(ct);
    }
}
