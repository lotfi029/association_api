using Beneficiaries.Contracts;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>SPN: the set-based builders every read shares - need summaries and assignment rows. A fixed number of queries
/// whatever the row count; a need tied to a medical need line shows «احتياج مخفي» without Members.Health (fail closed).</summary>
internal static class SpnReads
{
    public const string HiddenTitle = "احتياج مخفي";

    public static async Task<HashSet<Guid>> HiddenNeedIdsAsync(
        INeedLineDirectory needLines, ICurrentUser currentUser, IReadOnlyCollection<SponsorNeed> needs, CancellationToken ct)
    {
        if (currentUser.HasHealth())
        {
            return [];
        }

        var lineOf = needs.Where(n => n.NeedLineId is not null).ToDictionary(n => n.Id, n => n.NeedLineId!.Value);
        if (lineOf.Count == 0)
        {
            return [];
        }

        var lines = (await needLines.GetAsync([.. lineOf.Values.Distinct()], true, ct)).ToDictionary(l => l.Id);
        return [.. lineOf.Where(p => !lines.TryGetValue(p.Value, out NeedLineRef? line) || line.IsSensitive).Select(p => p.Key)];
    }

    /// <summary>The hidden set for need ids (loads the needs first - two queries at most).</summary>
    public static async Task<HashSet<Guid>> HiddenNeedIdsAsync(
        BeneficiariesDbContext db, INeedLineDirectory needLines, ICurrentUser currentUser, IEnumerable<Guid> needIds, CancellationToken ct)
    {
        if (currentUser.HasHealth())
        {
            return [];
        }

        Guid[] ids = [.. needIds.Distinct()];
        if (ids.Length == 0)
        {
            return [];
        }

        List<SponsorNeed> needs = await db.SponsorNeeds.AsNoTracking().Where(n => ids.Contains(n.Id) && n.NeedLineId != null).ToListAsync(ct);
        return await HiddenNeedIdsAsync(needLines, currentUser, needs, ct);
    }

    public static async Task<List<SpnNeedSummary>> NeedSummariesAsync(
        BeneficiariesDbContext db, INeedLineDirectory needLines, ICurrentUser currentUser, IReadOnlyList<SponsorNeed> needs, DateOnly today,
        CancellationToken ct)
    {
        if (needs.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. needs.Select(n => n.Id)];
        Guid[] familyIds = [.. needs.Select(n => n.FamilyId).Distinct()];
        Guid[] personIds = [.. needs.Where(n => n.BeneficiaryId is not null).Select(n => n.BeneficiaryId!.Value).Distinct()];
        var families = await db.Families.AsNoTracking().Where(f => familyIds.Contains(f.Id))
            .Select(f => new { f.Id, f.FamilyNumber, f.NameAr }).ToDictionaryAsync(f => f.Id, ct);
        Dictionary<Guid, string> persons = await db.Beneficiaries.AsNoTracking().Where(b => personIds.Contains(b.Id))
            .Select(b => new { b.Id, b.FullNameAr }).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        Dictionary<Guid, string> durations = await db.DurationTypes.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.NameAr, ct);
        ILookup<Guid, NeedCost> costs = (await db.NeedCosts.AsNoTracking().Where(c => ids.Contains(c.NeedId)).ToListAsync(ct)).ToLookup(c => c.NeedId);
        var assigned = await (
            from a in db.NeedAssignments.AsNoTracking()
            join s in db.Sponsorships.AsNoTracking() on a.SponsorshipId equals s.Id
            where ids.Contains(a.NeedId) && a.Status == AssignmentStatus.Active
            select new { a.NeedId, s.Id, s.Number, s.NameAr }).ToListAsync(ct);
        var assignedOf = assigned.GroupBy(a => a.NeedId).ToDictionary(g => g.Key, g => g.First());
        HashSet<Guid> hidden = await HiddenNeedIdsAsync(needLines, currentUser, needs, ct);

        return [.. needs.Select(n =>
        {
            var family = families.GetValueOrDefault(n.FamilyId);
            List<NeedCost> own = [.. costs[n.Id]];
            NeedCost? cost = SpnRules.CurrentRow(own, NeedCostKind.Cost, today);
            var sps = assignedOf.GetValueOrDefault(n.Id);
            return new SpnNeedSummary(
                n.Id, n.Number, n.FamilyId, family?.FamilyNumber ?? "—", family?.NameAr ?? "—", n.BeneficiaryId,
                n.BeneficiaryId is { } p ? persons.GetValueOrDefault(p) : null, hidden.Contains(n.Id) ? HiddenTitle : n.TitleAr,
                n.Kind.ToString(), n.Nature.ToString(), n.DurationTypeId, n.DurationTypeId is { } d ? durations.GetValueOrDefault(d) : null,
                n.DueDate, n.EndDate, n.ItemId, n.WarehouseId, cost?.Quantity, n.Status.ToString(), cost?.Amount,
                SpnRules.CurrentAmount(own, NeedCostKind.CashAlternative, today),
                n.Status is SponsorNeedStatus.Approved or SponsorNeedStatus.Sponsored && own.Any(c => c.Status == ChangeStatus.Proposed),
                sps?.Id, sps?.Number, sps?.NameAr);
        })];
    }

    public static async Task<List<SpnAssignmentItem>> AssignmentsAsync(
        BeneficiariesDbContext db, ISupplierDirectory suppliers, INeedLineDirectory needLines, ICurrentUser currentUser,
        IReadOnlyList<NeedAssignment> rows, DateOnly today, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] needIds = [.. rows.Select(r => r.NeedId).Distinct()];
        Guid[] spsIds = [.. rows.Select(r => r.SponsorshipId).Distinct()];
        Guid[] memberIds = [.. rows.Where(r => r.MemberId is not null).Select(r => r.MemberId!.Value).Distinct()];
        List<SponsorNeed> needs = await db.SponsorNeeds.AsNoTracking().Where(n => needIds.Contains(n.Id)).ToListAsync(ct);
        var needOf = needs.ToDictionary(n => n.Id);
        Dictionary<Guid, string> sponsorships = await db.Sponsorships.AsNoTracking().Where(s => spsIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Number }).ToDictionaryAsync(s => s.Id, s => s.Number, ct);
        Guid[] familyIds = [.. rows.Select(r => r.FamilyId).Distinct()];
        var families = await db.Families.AsNoTracking().Where(f => familyIds.Contains(f.Id))
            .Select(f => new { f.Id, f.FamilyNumber, f.NameAr }).ToDictionaryAsync(f => f.Id, ct);
        Guid[] personIds = [.. needs.Where(n => n.BeneficiaryId is not null).Select(n => n.BeneficiaryId!.Value).Distinct()];
        Dictionary<Guid, string> persons = await db.Beneficiaries.AsNoTracking().Where(b => personIds.Contains(b.Id))
            .Select(b => new { b.Id, b.FullNameAr }).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        Dictionary<Guid, Guid> members = await db.SponsorshipMembers.AsNoTracking().Where(m => memberIds.Contains(m.Id))
            .Select(m => new { m.Id, m.SupplierId }).ToDictionaryAsync(m => m.Id, m => m.SupplierId, ct);
        var supplierNames = (await suppliers.GetAsync([.. members.Values.Distinct()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        ILookup<Guid, NeedCost> costs = (await db.NeedCosts.AsNoTracking().Where(c => needIds.Contains(c.NeedId)).ToListAsync(ct)).ToLookup(c => c.NeedId);
        HashSet<Guid> hidden = await HiddenNeedIdsAsync(needLines, currentUser, needs, ct);

        return [.. rows.Select(a =>
        {
            SponsorNeed? need = needOf.GetValueOrDefault(a.NeedId);
            var family = families.GetValueOrDefault(a.FamilyId);
            string? memberName = a.MemberId is { } m && members.TryGetValue(m, out Guid supplierId) ? supplierNames.GetValueOrDefault(supplierId) : null;
            return new SpnAssignmentItem(
                a.Id, a.NeedId, need?.Number ?? "—", need is null ? "—" : hidden.Contains(need.Id) ? HiddenTitle : need.TitleAr,
                need?.Nature.ToString() ?? "Cash", a.SponsorshipId, sponsorships.GetValueOrDefault(a.SponsorshipId) ?? "—", a.FamilyId,
                family?.FamilyNumber ?? "—", family?.NameAr ?? "—", need?.BeneficiaryId is { } p ? persons.GetValueOrDefault(p) : null, a.MemberId,
                memberName, a.FromDate, a.ToDate, a.Source.ToString(), a.Status.ToString(), a.EndReason,
                SpnRules.CurrentAmount(costs[a.NeedId], NeedCostKind.Cost, today));
        })];
    }

    public static SpnCostItem Cost(NeedCost c) => new(
        c.Id, c.Kind.ToString(), c.Quantity, c.UnitPrice, c.Amount, c.PriceSource.ToString(), c.EffectiveFrom, c.Status.ToString(), c.Reason,
        c.ProposedBy, c.ProposedAtUtc, c.DecidedBy, c.DecidedAtUtc, c.DecisionNote);

    public static SpnEventItem Event(SpnEvent e) => new(e.Id, e.Subject.ToString(), e.SubjectId, e.Kind, e.NoteAr, e.EmployeeId, e.AtUtc);
}
