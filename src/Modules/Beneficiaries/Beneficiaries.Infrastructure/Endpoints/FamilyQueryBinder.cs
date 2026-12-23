using System.Globalization;
using Beneficiaries.Contracts;
using Microsoft.AspNetCore.Http;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>
/// RD2 (redesign v2, M3/P7): the ONE reader of the families list's query string - <c>GET /api/families</c> and
/// <c>GET /api/families/facets</c> both bind through <see cref="TryBind"/>, so the two can never read the same URL two ways.
/// Multi-value groups take a comma list (<c>status=Active,Waiting</c>, <c>priorityId=a,b</c>, <c>sponsored=yes</c>,
/// <c>needs=open,waiting</c>, <c>income=negativeNet</c>); a single value is still accepted, so every older call reads as
/// before. A malformed value is a 400 <c>Families.FilterInvalid</c> naming the parameter (the framework's own binding gave
/// a bare 400 before).
/// </summary>
internal static class FamilyQueryBinder
{
    public static readonly Error FilterInvalid = Error.BadRequest("Families.FilterInvalid", "A families filter value is malformed.");

    public static Result<GetFamiliesQuery> TryBind(IQueryCollection q)
    {
        string? bad = null;
        string? Str(string key) => q.TryGetValue(key, out Microsoft.Extensions.Primitives.StringValues v) && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString().Trim() : null;
        bool? Bool(string key)
        {
            string? s = Str(key);
            if (s is null)
            {
                return null;
            }

            if (bool.TryParse(s, out bool b))
            {
                return b;
            }

            bad ??= key;
            return null;
        }

        int? Int(string key)
        {
            string? s = Str(key);
            if (s is null)
            {
                return null;
            }

            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
            {
                return i;
            }

            bad ??= key;
            return null;
        }

        decimal? Dec(string key)
        {
            string? s = Str(key);
            if (s is null)
            {
                return null;
            }

            if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d))
            {
                return d;
            }

            bad ??= key;
            return null;
        }

        IReadOnlyList<string> List(string key) =>
            q.TryGetValue(key, out Microsoft.Extensions.Primitives.StringValues v)
                ? [.. v.SelectMany(x => (x ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct()]
                : [];
        IReadOnlyList<Guid>? Guids(string key)
        {
            IReadOnlyList<string> raw = List(key);
            if (raw.Count == 0)
            {
                return null;
            }

            List<Guid> ids = [];
            foreach (string s in raw)
            {
                if (Guid.TryParse(s, out Guid g))
                {
                    ids.Add(g);
                }
                else
                {
                    bad ??= key;
                }
            }

            return ids;
        }

        IReadOnlyList<string>? Strings(string key) => List(key) is { Count: > 0 } l ? l : null;
        Guid? OneGuid(string key)
        {
            string? s = Str(key);
            if (s is null)
            {
                return null;
            }

            if (Guid.TryParse(s, out Guid g))
            {
                return g;
            }

            bad ??= key;
            return null;
        }

        var query = new GetFamiliesQuery(
            IncludeInactive: Bool("includeInactive") ?? false, SearchText: Str("searchText"), Page: Int("page"), PageSize: Int("pageSize"),
            Sort: Str("sort"), IncomeStatusId: OneGuid("incomeStatusId"), HasOrphans: Bool("hasOrphans"),
            HasDisabledMember: Bool("hasDisabledMember"), EducationStatusId: OneGuid("educationStatusId"),
            MergedIntoId: OneGuid("mergedIntoId"), MissingIdentity: Bool("missingIdentity"), NoStandardAddress: Bool("noStandardAddress"),
            NetIncomeMin: Dec("netIncomeMin"), NetIncomeMax: Dec("netIncomeMax"),
            IncomePerCapitaMin: Dec("incomePerCapitaMin"), IncomePerCapitaMax: Dec("incomePerCapitaMax"),
            ResearcherOpinion: Str("researcherOpinion"), NeedRootId: OneGuid("needRootId"), NeedCategoryId: OneGuid("needCategoryId"),
            HasOpenNeeds: Bool("hasOpenNeeds"), HasOpenMarriageNeed: Bool("hasOpenMarriageNeed"),
            Statuses: Strings("status"), PriorityIds: Guids("priorityId"), GovernorateIds: Guids("governorateId"),
            CenterIds: Guids("centerId"), VillageIds: Guids("villageId"), CaseTypeIds: Guids("caseTypeId"),
            Sponsored: Strings("sponsored"), Needs: Strings("needs"), Income: Strings("income"), Lending: Strings("lending"),
            FollowUp: Bool("followUp") ?? false, OnWaitingList: Bool("onWaitingList") ?? false, WithNow: Bool("withNow") ?? false);
        return bad is null
            ? Result.Success(query)
            : Result.Failure<GetFamiliesQuery>(FilterInvalid);
    }
}
