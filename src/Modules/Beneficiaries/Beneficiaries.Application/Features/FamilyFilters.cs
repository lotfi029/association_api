using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features;

/// <summary>
/// RD2 (redesign v2, M3): the ONE place that turns a <see cref="GetFamiliesQuery"/> into the families WHERE - the list
/// (<see cref="GetFamiliesHandler"/>) and its facet counts (<see cref="GetFamilyFacetsHandler"/>) both call
/// <see cref="Apply"/>, so the same query string can never filter two different ways. <paramref name="except"/> leaves
/// out one facet group's own filter (a facet counts every OTHER filter, never its own).
/// <para>Multi-value (P7): every group takes a list; a value from the old single-valued parameter joins it, so an old
/// single-value call filters exactly as before. Within a group the values are OR-ed; across groups they are AND-ed.</para>
/// <para>Health (M4): without <c>Members.Health</c> the needs and income groups ignore sensitive-root needs and lines and
/// the money lines tied to a sensitive need line (the stored totals count them - D-9 - so these two groups are
/// computed from the rows instead).</para>
/// </summary>
internal static class FamilyFilters
{
    public const string Status = "status";
    public const string Priority = "priority";
    public const string Governorate = "governorate";
    public const string Center = "center";
    public const string Village = "village";
    public const string CaseType = "caseType";
    public const string Sponsored = "sponsored";
    public const string Needs = "needs";
    public const string Income = "income";

    /// <summary>LR (plan §7.2): «عهد معارة» - has / overdue / open-ended / none (OR inside the group).</summary>
    public const string Lending = "lending";
    public const string Has = "has";
    public const string Overdue = "overdue";
    public const string OpenEnded = "open-ended";
    public const string None = "none";

    /// <summary>«تحتاج متابعة»: a need waits for the caller, or the research is to be completed. Never a stopped family.</summary>
    public const string FollowUp = "followUp";

    /// <summary>«قائمة الانتظار»: the family waits, or one of its people does.</summary>
    public const string OnWaitingList = "onWaitingList";

    public const string Yes = "yes";
    public const string No = "no";
    public const string Open = "open";
    public const string NegativeNet = "negativeNet";
    public const string NoIncome = "noIncome";

    /// <summary>The query's values for one group: the list plus the old single parameter, de-duplicated.</summary>
    public static IReadOnlyList<T> Values<T>(IReadOnlyList<T>? list, T? single)
        where T : struct => [.. (list ?? []).Concat(single is T s ? [s] : []).Distinct()];

    public static IReadOnlyList<FamilyStatus> Statuses(GetFamiliesQuery q) =>
        [.. (q.Statuses ?? []).Concat(q.Status is null ? [] : [q.Status])
            .Select(s => EnumInput.TryParseDefined(s, out FamilyStatus st) ? (FamilyStatus?)st : null).OfType<FamilyStatus>().Distinct()];

    /// <summary>True when the query names a family status no <see cref="FamilyStatus"/> member has (the validator's 400).</summary>
    public static bool HasUnknownStatus(GetFamiliesQuery q) =>
        (q.Statuses ?? []).Concat(q.Status is null ? [] : [q.Status]).Any(s => !EnumInput.TryParseDefined(s, out FamilyStatus _));

    /// <summary>Whether the query needs the sponsored-family set (the filter is on, or the facet group is asked for).</summary>
    public static bool UsesSponsored(GetFamiliesQuery q) => (q.Sponsored ?? []).Count is 1;

    /// <param name="sponsoredIds">Every family with an active sponsorship - read once by the caller, only when
    /// <see cref="UsesSponsored"/> (or the facet group) needs it.</param>
    public static bool UsesLending(GetFamiliesQuery q) => (q.Lending ?? []).Count > 0;

    public static IQueryable<Family> Apply(
        BeneficiariesDbContext db, GetFamiliesQuery q, bool health, IReadOnlyCollection<Guid>? sponsoredIds, string? except = null,
        FamilyLendingSets? lending = null, Guid[]? waitingOnCaller = null)
    {
        IQueryable<Family> families = db.Families;
        IReadOnlyList<FamilyStatus> statuses = Statuses(q);

        // The status group: an explicit Inactive (or the status facet itself) widens past includeInactive.
        if (except != Status)
        {
            if (!q.IncludeInactive && !statuses.Contains(FamilyStatus.Inactive))
            {
                families = families.Where(b => b.IsActive);
            }

            if (statuses.Count > 0)
            {
                families = families.Where(b => statuses.Contains(b.Status));
            }
        }

        FamilySearch.Pattern? search = FamilySearch.For(q.SearchText);
        if (search is not null)
        {
            families = FamilySearch.Apply(db, families, search);
        }

        IReadOnlyList<Guid> caseTypes = Values(q.CaseTypeIds, q.CaseTypeId);
        if (except != CaseType && caseTypes.Count > 0)
        {
            families = families.Where(b => db.FamilyCaseTypes.Any(l => l.FamilyId == b.Id && caseTypes.Contains(l.CaseTypeId)));
        }

        IReadOnlyList<Guid> priorities = Values(q.PriorityIds, q.PriorityId);
        if (except != Priority && priorities.Count > 0)
        {
            families = families.Where(b => b.PriorityId != null && priorities.Contains(b.PriorityId.Value));
        }

        if (q.IncomeStatusId is Guid incomeStatusId)
        {
            families = families.Where(b => b.IncomeStatusId == incomeStatusId);
        }

        if (q.HasOrphans is bool orphans)
        {
            families = families.Where(b => db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.Status == BeneficiaryStatus.Active && m.IsOrphan) == orphans);
        }

        if (q.HasDisabledMember is bool disabled)
        {
            families = families.Where(b => db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.Status == BeneficiaryStatus.Active && m.HasDisability) == disabled);
        }

        if (q.EducationStatusId is Guid educationStatusId)
        {
            families = families.Where(b => db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.Status == BeneficiaryStatus.Active && m.EducationStatusId == educationStatusId));
        }

        if (q.MergedIntoId is Guid mergedIntoId)
        {
            families = families.Where(b => b.MergedIntoId == mergedIntoId);
        }

        if (q.MissingIdentity is bool missing)
        {
            families = families.Where(b => db.Beneficiaries.Where(m => m.FamilyId == b.Id).Any(FamilyReadModel.IdentityIncomplete) == missing);
        }

        IReadOnlyList<Guid> governorates = Values(q.GovernorateIds, q.GovernorateId);
        if (except != Governorate && governorates.Count > 0)
        {
            families = families.Where(b => b.GovernorateId != null && governorates.Contains(b.GovernorateId.Value));
        }

        IReadOnlyList<Guid> centers = Values(q.CenterIds, q.CenterId);
        if (except != Center && centers.Count > 0)
        {
            families = families.Where(b => b.CenterId != null && centers.Contains(b.CenterId.Value));
        }

        IReadOnlyList<Guid> villages = Values(q.VillageIds, q.VillageId);
        if (except != Village && villages.Count > 0)
        {
            families = families.Where(b => b.VillageId != null && villages.Contains(b.VillageId.Value));
        }

        if (q.NoStandardAddress is bool noAddress)
        {
            families = families.Where(b => b.GovernorateId == null == noAddress);
        }

        if (q.NetIncomeMin is decimal netMin)
        {
            families = families.Where(b => b.NetIncome >= netMin);
        }

        if (q.NetIncomeMax is decimal netMax)
        {
            families = families.Where(b => b.NetIncome <= netMax);
        }

        if (q.IncomePerCapitaMin is decimal pcMin)
        {
            families = families.Where(b => b.IncomePerCapita >= pcMin);
        }

        if (q.IncomePerCapitaMax is decimal pcMax)
        {
            families = families.Where(b => b.IncomePerCapita <= pcMax);
        }

        if (EnumInput.TryParseDefined(q.ResearcherOpinion, out ResearcherOpinion opinion))
        {
            families = families.Where(b => db.FamilyResearch.Any(r => r.Id == b.Id && r.ResearcherOpinion == opinion));
        }

        // FC A3: the needs filters (a sensitive root/category without Health answers empty - the handler's job).
        families = NeedFilters.Apply(db, families, q, health);

        // RD2 groups: sponsored (yes/no), needs (open/waiting), income (negativeNet/noIncome).
        IReadOnlyList<string> sponsored = q.Sponsored ?? [];
        if (except != Sponsored && sponsored.Count == 1 && sponsoredIds is not null)
        {
            Guid[] ids = [.. sponsoredIds];
            families = sponsored[0] == Yes ? families.Where(b => ids.Contains(b.Id)) : families.Where(b => !ids.Contains(b.Id));
        }

        IReadOnlyList<string> lendingValues = q.Lending ?? [];
        if (except != Lending && lendingValues.Count > 0 && lending is not null)
        {
            Guid[] has = lending.Has, overdue = lending.Overdue, openEnded = lending.OpenEnded;
            bool wantHas = lendingValues.Contains(Has), wantOverdue = lendingValues.Contains(Overdue);
            bool wantOpen = lendingValues.Contains(OpenEnded), wantNone = lendingValues.Contains(None);
            families = families.Where(b => wantHas && has.Contains(b.Id) || wantOverdue && overdue.Contains(b.Id)
                || wantOpen && openEnded.Contains(b.Id) || wantNone && !has.Contains(b.Id));
        }

        IReadOnlyList<string> needs = q.Needs ?? [];
        if (except != Needs && needs.Count > 0)
        {
            families = families.Where(NeedsPredicate(db, health, needs.Contains(Open)));
        }

        IReadOnlyList<string> income = q.Income ?? [];
        if (except != Income && income.Count > 0)
        {
            families = ApplyIncome(db, families, income.Contains(NegativeNet), income.Contains(NoIncome), health);
        }

        if (except != FollowUp && q.FollowUp)
        {
            families = NeedFollowUp(db, families, waitingOnCaller ?? []);
        }

        if (except != OnWaitingList && q.OnWaitingList)
        {
            families = families.Where(Waits(db));
        }

        return families;
    }

    private static System.Linq.Expressions.Expression<Func<Family, bool>> Waits(BeneficiariesDbContext db) =>
        b => b.Status == FamilyStatus.Waiting || db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.IsWaiting);

    /// <summary>A family that is followed: a stopped one waits for nothing.</summary>
    internal static readonly System.Linq.Expressions.Expression<Func<Family, bool>> IsFollowed =
        b => b.Status == FamilyStatus.Active || b.Status == FamilyStatus.Waiting;

    /// <summary>«البحث الاجتماعي غير مكتمل»: the families whose researcher said so.</summary>
    internal static IQueryable<Guid> UnfinishedResearch(BeneficiariesDbContext db) =>
        db.FamilyResearch.Where(r => r.ResearcherOpinion == ResearcherOpinion.NeedsCompletion).Select(r => r.Id);

    private static IQueryable<Family> NeedFollowUp(BeneficiariesDbContext db, IQueryable<Family> families, Guid[] waitingOnCaller)
    {
        IQueryable<Guid> unfinished = UnfinishedResearch(db);
        return families.Where(IsFollowed).Where(b => waitingOnCaller.Contains(b.Id) || unfinished.Contains(b.Id));
    }

    // ─── needs / income (M4) ──────────────────────────────────────────────────────────────────────────────────────────
    // With Health the stored totals answer (FamilyTotalsService keeps them - ERD rule 6 included). Without it the rows
    // answer, minus sensitive-root needs and lines and the money lines tied to them, under the same rule 6.

    // Set-based (S6b): each health-filtered test is "the family id is IN one uncorrelated subquery" (a hash semi-join), never
    // a subquery per family row.
    private static IQueryable<Need> CountedNeeds(BeneficiariesDbContext db, bool health)
    {
        IQueryable<Guid> gone = db.Beneficiaries.Where(p => p.Status != BeneficiaryStatus.Active).Select(p => p.Id);
        IQueryable<Need> needs = db.Needs.Where(n => n.BeneficiaryId == null || !gone.Contains(n.BeneficiaryId.Value));
        if (health)
        {
            return needs;
        }

        return needs.Where(n => !SensitiveNeeds.CategoryIds(db).Contains(n.CategoryId));
    }

    internal static System.Linq.Expressions.Expression<Func<Family, bool>> Not(System.Linq.Expressions.Expression<Func<Family, bool>> e) =>
        System.Linq.Expressions.Expression.Lambda<Func<Family, bool>>(System.Linq.Expressions.Expression.Not(e.Body), e.Parameters);

    /// <summary>NWF (Q3): "has an open (Draft) need" - one translatable predicate; without Members.Health a sensitive need
    /// doesn't count (RD2 M4), so the stored count can't answer.</summary>
    internal static System.Linq.Expressions.Expression<Func<Family, bool>> NeedsPredicate(BeneficiariesDbContext db, bool health, bool open)
    {
        if (!open)
        {
            return b => false;
        }

        if (health)
        {
            return b => b.OpenNeedsCount > 0;
        }

        IQueryable<Guid> openFamilies = CountedNeeds(db, false).Where(n => n.Status == NeedStatus.Draft).Select(n => n.FamilyId);
        return b => openFamilies.Contains(b.Id);
    }

    private static IQueryable<Family> ApplyIncome(BeneficiariesDbContext db, IQueryable<Family> families, bool negative, bool none, bool health)
    {
        if (health)
        {
            return families.Where(b => negative && b.NetIncome < 0 || none && b.TotalIncome == 0);
        }

        IQueryable<Guid> legacy = SensitiveNeeds.LegacyIds(db);
        IQueryable<Guid> gone = db.Beneficiaries.Where(p => p.Status != BeneficiaryStatus.Active).Select(p => p.Id);
        IQueryable<FamilyIncome> incomes = db.FamilyIncomes.Where(l => (l.BeneficiaryId == null || !gone.Contains(l.BeneficiaryId.Value))
            && !legacy.Contains(l.Id));
        // D28: a completed expense line leaves the total, as in FamilyTotalsService.
        IQueryable<FamilyExpense> expenses = db.FamilyExpenses.Where(l => (l.BeneficiaryId == null || !gone.Contains(l.BeneficiaryId.Value))
            && l.Status == FamilyExpenseStatus.Open && !legacy.Contains(l.Id));
        IQueryable<Guid> negativeFamilies = incomes.Select(l => new { l.FamilyId, l.Amount })
            .Concat(expenses.Select(l => new { l.FamilyId, Amount = -l.Amount }))
            .GroupBy(x => x.FamilyId)
            .Where(g => g.Sum(x => x.Amount) < 0m)
            .Select(g => g.Key);
        IQueryable<Guid> withIncome = incomes.Where(l => l.Amount > 0).Select(l => l.FamilyId);
        return families.Where(b => negative && negativeFamilies.Contains(b.Id) || none && !withIncome.Contains(b.Id));
    }

    /// <summary>One facet group's counts over a filtered set - a single grouped query per group (no per-row work).</summary>
    public static async Task<IReadOnlyDictionary<string, int>> CountAsync(
        BeneficiariesDbContext db, string group, IQueryable<Family> filtered, bool health, IReadOnlyCollection<Guid>? sponsoredIds,
        CancellationToken ct, FamilyLendingSets? lending = null, Guid[]? waitingOnCaller = null)
    {
        switch (group)
        {
            case Lending:
                {
                    Guid[] has = lending?.Has ?? [], overdue = lending?.Overdue ?? [], openEnded = lending?.OpenEnded ?? [];
                    var r = await filtered.GroupBy(_ => 1).Select(g => new
                    {
                        Has = g.Count(b => has.Contains(b.Id)),
                        Overdue = g.Count(b => overdue.Contains(b.Id)),
                        OpenEnded = g.Count(b => openEnded.Contains(b.Id)),
                        All = g.Count(),
                    }).FirstOrDefaultAsync(ct);
                    return new Dictionary<string, int>
                    {
                        [Has] = r?.Has ?? 0,
                        [Overdue] = r?.Overdue ?? 0,
                        [OpenEnded] = r?.OpenEnded ?? 0,
                        [None] = (r?.All ?? 0) - (r?.Has ?? 0),
                    };
                }

            case FollowUp:
                return new Dictionary<string, int> { [Yes] = await NeedFollowUp(db, filtered, waitingOnCaller ?? []).CountAsync(ct) };
            case OnWaitingList:
                return new Dictionary<string, int> { [Yes] = await filtered.CountAsync(Waits(db), ct) };
            case Status:
                return (await filtered.GroupBy(b => b.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                    .ToDictionary(x => x.Key.ToString(), x => x.Count);
            case Priority:
                return (await filtered.Where(b => b.PriorityId != null).GroupBy(b => b.PriorityId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                    .ToDictionary(x => x.Key.ToString(), x => x.Count);
            case Governorate:
                return (await filtered.Where(b => b.GovernorateId != null).GroupBy(b => b.GovernorateId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                    .ToDictionary(x => x.Key.ToString(), x => x.Count);
            case Center:
                return (await filtered.Where(b => b.CenterId != null).GroupBy(b => b.CenterId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                    .ToDictionary(x => x.Key.ToString(), x => x.Count);
            case Village:
                return (await filtered.Where(b => b.VillageId != null).GroupBy(b => b.VillageId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                    .ToDictionary(x => x.Key.ToString(), x => x.Count);
            case CaseType:
                return (await db.FamilyCaseTypes.Where(l => filtered.Any(b => b.Id == l.FamilyId))
                        .GroupBy(l => l.CaseTypeId).Select(g => new { g.Key, Count = g.Select(l => l.FamilyId).Distinct().Count() }).ToListAsync(ct))
                    .ToDictionary(x => x.Key.ToString(), x => x.Count);
            case Sponsored:
                {
                    Guid[] ids = [.. sponsoredIds ?? []];
                    var r = await filtered.GroupBy(_ => 1).Select(g => new { Yes = g.Count(b => ids.Contains(b.Id)), All = g.Count() }).FirstOrDefaultAsync(ct);
                    return new Dictionary<string, int> { [Yes] = r?.Yes ?? 0, [No] = (r?.All ?? 0) - (r?.Yes ?? 0) };
                }

            case Needs:
                {
                    // NWF: «بها بنود انتظار» went with the need lines; the waiting needs are the waiting list's third kind.
                    int open = await filtered.CountAsync(NeedsPredicate(db, health, true), ct);
                    return new Dictionary<string, int> { [Open] = open };
                }

            case Income:
                return new Dictionary<string, int>
                {
                    [NegativeNet] = await ApplyIncome(db, filtered, true, false, health).CountAsync(ct),
                    [NoIncome] = await ApplyIncome(db, filtered, false, true, health).CountAsync(ct),
                };
            default:
                return new Dictionary<string, int>();
        }
    }
}

/// <summary>LR (plan §7.2): the families holding open lent units (all, overdue Fixed, Open) - read once per request from
/// Inventory's <c>ILendingDirectory.OpenCountsAsync</c>, set-based (the sponsored-ids precedent).</summary>
internal sealed record FamilyLendingSets(Guid[] Has, Guid[] Overdue, Guid[] OpenEnded)
{
    public static async Task<FamilyLendingSets> ReadAsync(Inventory.Contracts.Lending.ILendingDirectory lendings, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, Inventory.Contracts.Lending.FamilyLendingCounts> counts = await lendings.OpenCountsAsync(null, ct);
        return new FamilyLendingSets(
            [.. counts.Keys], [.. counts.Values.Where(c => c.OverdueUnits > 0).Select(c => c.FamilyId)],
            [.. counts.Values.Where(c => c.OpenEndedUnits > 0).Select(c => c.FamilyId)]);
    }
}
