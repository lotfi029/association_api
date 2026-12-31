using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Beneficiaries.Application.Features.Waiting;

/// <summary>Kinds 9 and 10: the open needs near «مطلوب قبل», or past it, and the families whose research is not finished. A stopped
/// family is not followed, as in «تحتاج متابعة».</summary>
internal sealed class FollowUpWaiting(BeneficiariesDbContext db, INotificationDays days, TimeProvider timeProvider) : IWaitingSource
{
    private static readonly string[] MayAct = [BeneficiariesPermissions.Beneficiaries.Update];

    public IReadOnlyList<int> Kinds => [FamilyKinds.NeedDate, FamilyKinds.UnfinishedResearch];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        return [.. await NeedDatesAsync(today, ct), .. await ResearchAsync(today, ct)];
    }

    private async Task<IEnumerable<WaitingRecord>> NeedDatesAsync(DateOnly today, CancellationToken ct)
    {
        DateOnly near = today.AddDays(await days.GetAsync(FamilyKinds.NeedDate, ct));
        IQueryable<Guid> followed = db.Families.Where(FamilyFilters.IsFollowed).Select(f => f.Id);
        List<WaitingNeed> needs = await WaitingNeeds.ReadAsync(
            db, db.Needs.Where(n => n.Status == NeedStatus.Draft && n.NeededBy <= near && followed.Contains(n.FamilyId)), ct);
        return needs.Select(n => new WaitingRecord(
            FamilyKinds.NeedDate, n.Id, n.FamilyNameAr, MayAct, n.NeededBy, n.NeededBy < today ? WaitingStage.Late : WaitingStage.Before)
        {
            AllOf = n.AlsoNeeds(),
        });
    }

    private async Task<IEnumerable<WaitingRecord>> ResearchAsync(DateOnly today, CancellationToken ct)
    {
        IQueryable<Guid> unfinished = FamilyFilters.UnfinishedResearch(db);
        var families = await (
            from f in db.Families.Where(FamilyFilters.IsFollowed)
            join r in db.FamilyResearch on f.Id equals r.Id
            where unfinished.Contains(f.Id)
            select new { f.Id, f.NameAr, FirstSavedAtUtc = r.CreatedAtUtc }).ToListAsync(ct);
        if (families.Count == 0)
        {
            return [];
        }

        // The day the researcher's opinion became what it is: the last change of it in the family's history. Another edit of the research
        // does not start the days again.
        string[] ids = [.. families.Select(f => f.Id.ToString())];
        var since = (await db.Set<AuditLog>()
                .Where(a => a.Module == "ben" && a.EntityName == nameof(FamilyResearch) && ids.Contains(a.EntityId!)
                    && EF.Functions.JsonExists(a.NewValues!, nameof(FamilyResearch.ResearcherOpinion)))
                .GroupBy(a => a.EntityId!).Select(g => new { g.Key, At = g.Max(a => a.Timestamp) }).ToListAsync(ct))
            .ToDictionary(x => Guid.Parse(x.Key), x => x.At);
        int after = await days.GetAsync(FamilyKinds.UnfinishedResearch, ct);
        return
        [
            .. from f in families
               let saved = since.GetValueOrDefault(f.Id, new DateTimeOffset(f.FirstSavedAtUtc, TimeSpan.Zero))
               where OrganizationCalendar.ToLocalDate(saved).AddDays(after) <= today
               select new WaitingRecord(FamilyKinds.UnfinishedResearch, f.Id, f.NameAr, MayAct),
        ];
    }
}
