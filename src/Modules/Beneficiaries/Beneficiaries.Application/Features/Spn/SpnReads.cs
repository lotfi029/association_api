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
        BeneficiariesDbContext db, ISupplierDirectory suppliers, INeedLineDirectory needLines, ICurrentUser currentUser, IReadOnlyList<SponsorNeed> needs, DateOnly today,
        CancellationToken ct)
    {
        if (needs.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. needs.Select(n => n.Id)];
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(
            db, suppliers, needs.Select(n => (n.FamilyId, n.RecipientSupplierId)), ct);
        Guid[] personIds = [.. needs.Where(n => n.BeneficiaryId is not null).Select(n => n.BeneficiaryId!.Value).Distinct()];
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
            List<NeedCost> own = [.. costs[n.Id]];
            NeedCost? cost = SpnRules.CurrentRow(own, NeedCostKind.Cost, today);
            var sps = assignedOf.GetValueOrDefault(n.Id);
            return new SpnNeedSummary(
                n.Id, n.Number, n.FamilyId, recipients.FamilyNumber(n.FamilyId), recipients.FamilyName(n.FamilyId), n.BeneficiaryId,
                n.BeneficiaryId is { } p ? persons.GetValueOrDefault(p) : null, hidden.Contains(n.Id) ? HiddenTitle : n.TitleAr,
                n.Kind.ToString(), n.Nature.ToString(), n.DurationTypeId, n.DurationTypeId is { } d ? durations.GetValueOrDefault(d) : null,
                n.DueDate, n.EndDate, n.ItemId, n.WarehouseId, cost?.Quantity, n.Status.ToString(), cost?.Amount,
                SpnRules.CurrentAmount(own, NeedCostKind.CashAlternative, today),
                n.Status is SponsorNeedStatus.Approved or SponsorNeedStatus.Sponsored && own.Any(c => c.Status == ChangeStatus.Proposed),
                sps?.Id, sps?.Number, sps?.NameAr, recipients.Of(n.FamilyId, n.RecipientSupplierId));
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
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(
            db, suppliers, rows.Select(r => (r.FamilyId, r.RecipientSupplierId)), ct);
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
            string? memberName = a.MemberId is { } m && members.TryGetValue(m, out Guid supplierId) ? supplierNames.GetValueOrDefault(supplierId) : null;
            return new SpnAssignmentItem(
                a.Id, a.NeedId, need?.Number ?? "—", need is null ? "—" : hidden.Contains(need.Id) ? HiddenTitle : need.TitleAr,
                need?.Nature.ToString() ?? "Cash", a.SponsorshipId, sponsorships.GetValueOrDefault(a.SponsorshipId) ?? "—", a.FamilyId,
                recipients.FamilyNumber(a.FamilyId), recipients.FamilyName(a.FamilyId), need?.BeneficiaryId is { } p ? persons.GetValueOrDefault(p) : null, a.MemberId,
                memberName, a.FromDate, a.ToDate, a.Source.ToString(), a.Status.ToString(), a.EndReason,
                SpnRules.CurrentAmount(costs[a.NeedId], NeedCostKind.Cost, today), recipients.Of(a.FamilyId, a.RecipientSupplierId));
        })];
    }

    public static SpnCostItem Cost(NeedCost c) => new(
        c.Id, c.Kind.ToString(), c.Quantity, c.UnitPrice, c.Amount, c.PriceSource.ToString(), c.EffectiveFrom, c.Status.ToString(), c.Reason,
        c.ProposedBy, c.ProposedAtUtc, c.DecidedBy, c.DecidedAtUtc, c.DecisionNote);

    public static SpnEventItem Event(SpnEvent e) => new(e.Id, e.Subject.ToString(), e.SubjectId, e.Kind, e.NoteAr, e.EmployeeId, e.AtUtc);
}

/// <summary>SPN-R: the names of a set of recipients (families and sponsors), two queries at most. A family shows its number
/// and name; a sponsor (a supplier) has no number. Unknown ids read «—».</summary>
internal sealed class SpnRecipientNames
{
    public const string FamilyKind = "Family";
    public const string SponsorKind = "Sponsor";

    private readonly Dictionary<Guid, (string Number, string NameAr)> _families;
    private readonly Dictionary<Guid, string> _sponsors;

    private SpnRecipientNames(Dictionary<Guid, (string Number, string NameAr)> families, Dictionary<Guid, string> sponsors)
    {
        _families = families;
        _sponsors = sponsors;
    }

    public static async Task<SpnRecipientNames> LoadAsync(
        BeneficiariesDbContext db, ISupplierDirectory suppliers, IEnumerable<(Guid? FamilyId, Guid? SupplierId)> keys, CancellationToken ct)
    {
        List<(Guid? FamilyId, Guid? SupplierId)> list = [.. keys];
        Guid[] familyIds = [.. list.Where(k => k.FamilyId is not null).Select(k => k.FamilyId!.Value).Distinct()];
        Guid[] supplierIds = [.. list.Where(k => k.SupplierId is not null).Select(k => k.SupplierId!.Value).Distinct()];
        Dictionary<Guid, (string, string)> families = familyIds.Length == 0
            ? []
            : (await db.Families.AsNoTracking().Where(f => familyIds.Contains(f.Id))
                .Select(f => new { f.Id, f.FamilyNumber, f.NameAr }).ToListAsync(ct))
                .ToDictionary(f => f.Id, f => (f.FamilyNumber, f.NameAr));
        Dictionary<Guid, string> sponsors = supplierIds.Length == 0
            ? []
            : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        return new SpnRecipientNames(families, sponsors);
    }

    public string? FamilyNumber(Guid? familyId) =>
        familyId is { } id ? _families.TryGetValue(id, out (string Number, string NameAr) f) ? f.Number : "—" : null;

    public string? FamilyName(Guid? familyId) =>
        familyId is { } id ? _families.TryGetValue(id, out (string Number, string NameAr) f) ? f.NameAr : "—" : null;

    public string SponsorName(Guid supplierId) => _sponsors.GetValueOrDefault(supplierId) ?? "—";

    /// <summary>The recipient's display name: the family's name, or the sponsor's.</summary>
    public string Label(Guid? familyId, Guid? supplierId) =>
        supplierId is { } s ? SponsorName(s) : FamilyName(familyId) ?? "—";

    public SpnRecipient Of(Guid? familyId, Guid? supplierId) =>
        supplierId is { } s
            ? new SpnRecipient(SponsorKind, s, null, SponsorName(s))
            : new SpnRecipient(FamilyKind, familyId ?? Guid.Empty, FamilyNumber(familyId), FamilyName(familyId));
}
