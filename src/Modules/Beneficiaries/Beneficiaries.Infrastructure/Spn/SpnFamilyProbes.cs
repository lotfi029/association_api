using Beneficiaries.Contracts;
using Beneficiaries.Domain.Sponsorships;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure.Spn;

/// <summary>SPN: the sponsorship engine's rows that point at a family, a person or a need line - so a family or person
/// delete, a death, a move or a merge, and a need line close can see them. Org-wide by design, counts and numbers only.
/// The engine lives in this module, so the probes read its own tables.</summary>
internal static class SpnProbeWords
{
    public const string Module = "الكفالات";

    public static readonly SponsorNeedStatus[] LiveNeed =
        [SponsorNeedStatus.Draft, SponsorNeedStatus.PendingApproval, SponsorNeedStatus.Approved, SponsorNeedStatus.Sponsored];

    public static readonly OrderStatus[] OpenOrder = [OrderStatus.Prepared, OrderStatus.Approved, OrderStatus.Executed];
}

/// <summary>A family delete: every engine row naming the family, whatever its status (the delete is refused while any exists).</summary>
internal sealed class SpnFamilyUsageProbe(BeneficiariesDbContext db) : IFamilyUsageProbe
{
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default)
    {
        int needs = await db.SponsorNeeds.CountAsync(n => n.FamilyId == beneficiaryId, ct);
        int cancelled = await db.SponsorNeeds.CountAsync(n => n.FamilyId == beneficiaryId && n.Status == SponsorNeedStatus.Cancelled, ct);
        int lines = await db.OrderLines.CountAsync(l => l.FamilyId == beneficiaryId, ct);
        return
        [
            new(SpnProbeWords.Module, "احتياجات الكفالة", needs, cancelled),
            new(SpnProbeWords.Module, "بنود أوامر الصرف", lines),
        ];
    }
}

/// <summary>A person: deleted only with no engine row naming him; recorded Deceased or Left only with no live need naming him.</summary>
internal sealed class SpnPersonUsageProbe(BeneficiariesDbContext db) : IBeneficiaryUsageProbe
{
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid memberId, CancellationToken ct = default) =>
    [
        new(SpnProbeWords.Module, "احتياجات الكفالة", await db.SponsorNeeds.CountAsync(n => n.BeneficiaryId == memberId, ct)),
        new(SpnProbeWords.Module, "بنود أوامر الصرف", await db.OrderLines.CountAsync(l => l.BeneficiaryId == memberId, ct)),
    ];

    public async Task<IReadOnlyList<LiveBeneficiaryUsage>> LiveAsync(Guid memberId, CancellationToken ct = default)
    {
        List<string> numbers = await db.SponsorNeeds
            .Where(n => n.BeneficiaryId == memberId && SpnProbeWords.LiveNeed.Contains(n.Status))
            .OrderBy(n => n.Number).Select(n => n.Number).ToListAsync(ct);
        List<string> orders = await db.DisbursementOrders
            .Where(o => SpnProbeWords.OpenOrder.Contains(o.Status)
                && db.OrderLines.Any(l => l.OrderId == o.Id && l.BeneficiaryId == memberId && l.Delivery == DeliveryStatus.Pending))
            .OrderBy(o => o.Number).Select(o => o.Number).ToListAsync(ct);
        List<LiveBeneficiaryUsage> live = [];
        if (numbers.Count > 0)
        {
            live.Add(new LiveBeneficiaryUsage(SpnProbeWords.Module, "احتياجات كفالة جارية", numbers));
        }

        if (orders.Count > 0)
        {
            live.Add(new LiveBeneficiaryUsage(SpnProbeWords.Module, "أوامر صرف لم تُسلَّم", orders));
        }

        return live;
    }
}

/// <summary>A merge would strand the source's live engine rows on an inactive family: its live needs (an assignment hangs
/// off a need) and its open order lines. A person who moves out with a live need of his own is refused too
/// (<see cref="FamilyRestructureBlockerCodes.OpenSponsorshipNeed"/>) - the need belongs to the family it was recorded on.</summary>
internal sealed class SpnRestructureBlockerProbe(BeneficiariesDbContext db) : IFamilyRestructureBlockerProbe
{
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default) =>
    [
        new("spnLiveNeed", SpnProbeWords.Module, "احتياجات كفالة جارية",
            await db.SponsorNeeds.CountAsync(n => n.FamilyId == familyId && SpnProbeWords.LiveNeed.Contains(n.Status), ct)),
        new("spnOpenOrder", SpnProbeWords.Module, "بنود أوامر صرف لم تُسلَّم", await db.OrderLines.CountAsync(
            l => l.FamilyId == familyId && l.Delivery == DeliveryStatus.Pending
                && db.DisbursementOrders.Any(o => o.Id == l.OrderId && SpnProbeWords.OpenOrder.Contains(o.Status)), ct)),
    ];

    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountForMembersAsync(
        Guid familyId, IReadOnlyCollection<Guid> memberIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. memberIds];
        int live = await db.SponsorNeeds.CountAsync(
            n => n.FamilyId == familyId && n.BeneficiaryId != null && ids.Contains(n.BeneficiaryId.Value) && SpnProbeWords.LiveNeed.Contains(n.Status), ct);
        return [new(FamilyRestructureBlockerCodes.OpenSponsorshipNeed, SpnProbeWords.Module, "احتياجات كفالة جارية", live)];
    }
}

/// <summary>The last sponsorship item each family received (its confirmed delivery's Cairo day).</summary>
internal sealed class SpnFamilyAidReader(BeneficiariesDbContext db) : IFamilyAidReader
{
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> LastAidAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. familyIds];
        var rows = await db.OrderLines
            .Where(l => l.FamilyId != null && ids.Contains(l.FamilyId.Value) && l.Delivery == DeliveryStatus.Delivered && l.ConfirmedAtUtc != null)
            .GroupBy(l => l.FamilyId!.Value).Select(g => new { g.Key, At = g.Max(l => l.ConfirmedAtUtc!.Value) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => OrganizationCalendar.ToLocalDate(DateTime.SpecifyKind(r.At, DateTimeKind.Utc)));
    }
}

/// <summary>The families list's «مكفولة» count and facet: active sponsorships with an active assignment on the family. Org-wide
/// counts only - no amounts, numbers or funds leave.</summary>
internal sealed class SpnFamilySponsorshipReader(BeneficiariesDbContext db) : IFamilySponsorshipReader
{
#pragma warning disable AMS0002 // org-wide counts by family for the families list; no sponsorship detail leaves
    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        if (familyIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }
        Guid[] ids = [.. familyIds];
        var rows = await db.NeedAssignments
            .Where(a => a.FamilyId != null && ids.Contains(a.FamilyId.Value) && a.Status == AssignmentStatus.Active)
            .Join(db.Sponsorships.Where(s => s.Status == SponsorshipStatus.Active), a => a.SponsorshipId, s => s.Id, (a, s) => new { FamilyId = a.FamilyId!.Value, SponsorshipId = s.Id })
            .Distinct()
            .GroupBy(x => x.FamilyId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => r.Count);
    }

    public async Task<IReadOnlyList<Guid>> ActiveFamilyIdsAsync(CancellationToken ct = default) =>
        await db.NeedAssignments
            .Where(a => a.Status == AssignmentStatus.Active && a.FamilyId != null
                && db.Sponsorships.Any(s => s.Id == a.SponsorshipId && s.Status == SponsorshipStatus.Active))
            .Select(a => a.FamilyId!.Value).Distinct().ToListAsync(ct);
#pragma warning restore AMS0002
}

/// <summary>PNK D13: under the <c>Sponsorship</c> rule. A supplier can't become a Vendor while it sponsors through a live sponsorship, or while it has a live need of its
/// own (SPN-R: a need for a sponsor) - Suppliers' type change asks.</summary>
internal sealed class SpnSupplierUsageProbe(BeneficiariesDbContext db) : Suppliers.Contracts.ISupplierUsageProbe
{
#pragma warning disable AMS0002 // one supplier's live sponsorship and need numbers, for a master-data rule
    public async Task<IReadOnlyList<Suppliers.Contracts.SupplierUsage>> LiveUsageAsync(Guid supplierId, CancellationToken ct = default)
    {
        List<string> sponsorships = await db.Sponsorships
            .Where(s => s.Status != SponsorshipStatus.Closed
                && db.SponsorshipMembers.Any(m => m.SponsorshipId == s.Id && m.SupplierId == supplierId && m.Status == MemberStatus.Active))
            .OrderBy(s => s.Number).Select(s => s.Number).ToListAsync(ct);
        List<string> needs = await db.SponsorNeeds
            .Where(n => n.RecipientSupplierId == supplierId && SpnProbeWords.LiveNeed.Contains(n.Status))
            .OrderBy(n => n.Number).Select(n => n.Number).ToListAsync(ct);
        return [.. sponsorships.Concat(needs).Select(n => new Suppliers.Contracts.SupplierUsage(Suppliers.Contracts.SupplierFeatures.Sponsorship, n))];
    }
#pragma warning restore AMS0002
}

/// <summary><see cref="ISponsorOrderLineDirectory"/>: the rule of <c>SpnReads.HiddenNeedIdsAsync</c>, asked by order line. Ids
/// only.</summary>
internal sealed class SpnOrderLineDirectory(BeneficiariesDbContext db) : ISponsorOrderLineDirectory
{
    public async Task<IReadOnlyCollection<Guid>> GetSensitiveAsync(IReadOnlyCollection<Guid> orderLineIds, CancellationToken ct = default)
    {
        if (orderLineIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. orderLineIds];
        return await db.OrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.Id) && SensitiveNeeds.LegacyIds(db).Contains(l.NeedId))
            .Select(l => l.Id).ToListAsync(ct);
    }
}

/// <summary>PTY phase 4: <see cref="ISponsorPocketDirectory"/> - the sponsorships a sponsor belongs to, for Finance's pocket
/// moves. Org-wide by design; ids, numbers and names only.</summary>
internal sealed class SpnSponsorPocketDirectory(BeneficiariesDbContext db) : ISponsorPocketDirectory
{
#pragma warning disable AMS0002 // org-wide membership read for Finance's pocket moves; no amounts leave
    public async Task<IReadOnlyList<SponsorPocketRef>> GetForSuppliersAsync(IReadOnlyCollection<Guid> supplierIds, CancellationToken ct = default)
    {
        if (supplierIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. supplierIds];
        return await db.SponsorshipMembers.AsNoTracking()
            .Where(m => ids.Contains(m.SupplierId))
            .Join(db.Sponsorships, m => m.SponsorshipId, s => s.Id, (m, s) => new { s.Id, s.Number, s.NameAr, s.FundId, m.SupplierId })
            .Distinct()
            .OrderBy(x => x.Number).ThenBy(x => x.SupplierId)
            .Select(x => new SponsorPocketRef(x.Id, x.Number, x.NameAr, x.FundId, x.SupplierId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SponsorPocketRef>> GetAsync(IReadOnlyCollection<Guid> sponsorshipIds, CancellationToken ct = default)
    {
        if (sponsorshipIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. sponsorshipIds];
        return await db.SponsorshipMembers.AsNoTracking()
            .Where(m => ids.Contains(m.SponsorshipId))
            .Join(db.Sponsorships, m => m.SponsorshipId, s => s.Id, (m, s) => new { s.Id, s.Number, s.NameAr, s.FundId, m.SupplierId })
            .Distinct()
            .OrderBy(x => x.Number).ThenBy(x => x.SupplierId)
            .Select(x => new SponsorPocketRef(x.Id, x.Number, x.NameAr, x.FundId, x.SupplierId))
            .ToListAsync(ct);
    }
#pragma warning restore AMS0002
}
