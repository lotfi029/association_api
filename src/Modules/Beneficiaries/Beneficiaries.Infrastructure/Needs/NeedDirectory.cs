using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Needs;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure.Needs;

/// <summary>NWF: <see cref="INeedDirectory"/> - one set-based, no-tracking read for Inventory's and Finance's writers. A
/// sensitive need is left out unless the caller passes <c>includeSensitive</c> (it holds Members.Health), so to the writer it
/// is "not found". The writer takes <see cref="NeedLocks.Key"/> before it calls this.</summary>
internal sealed class NeedDirectory(BeneficiariesDbContext db) : INeedDirectory
{
    public async Task<IReadOnlyList<NeedRef>> GetAsync(IReadOnlyCollection<Guid> needIds, bool includeSensitive, CancellationToken ct = default)
    {
        if (needIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. needIds.Distinct()];
        IQueryable<Need> needs = db.Needs.AsNoTracking().Where(n => ids.Contains(n.Id));
        if (!includeSensitive)
        {
            needs = needs.Where(n => !SensitiveNeeds.CategoryIds(db).Contains(n.CategoryId));
        }

        var rows = await (
            from n in needs
            join f in db.Families on n.FamilyId equals f.Id
            select new { Need = n, FamilyActive = f.Status == FamilyStatus.Active && f.MergedIntoId == null }).ToListAsync(ct);
        return [.. rows.Select(r => Ref(r.Need, r.FamilyActive))];
    }

    private static NeedRef Ref(Need n, bool familyActive) => new(
        n.Id, n.Number, n.FamilyId, n.BeneficiaryId, n.Kind.ToString(), n.Status.ToString(), n.CategoryId, n.ItemId, n.Quantity,
        n.WarehouseId, n.ReceiverName, n.ReceiverNationalId, n.ReceiverPhone, n.PeriodType?.ToString(), n.Amount, n.AccountId,
        n.FundId, n.ExpenseCategoryId, n.Description, familyActive, NeedReadiness.Missing(n));
}
