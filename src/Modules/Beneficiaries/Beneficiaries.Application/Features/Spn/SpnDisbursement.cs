using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>One due row of an assignment with its funding decided. <see cref="Kind"/> Cash for a cash need and for a goods need
/// paid in cash (the cash alternative); Goods otherwise.</summary>
internal sealed record SpnDueFunded(SpnDue Due, Guid FundId, OrderKind Kind, FundedBy? FundedBy)
{
    public bool IsHeld => FundedBy is null;
}

/// <summary>SPN: the one place the due list and its funding are computed (computed on read, never stored). Only Active
/// sponsorships; only assignment dues (a Fixed sponsor's own amount is never an order line); due on or before
/// <c>to</c> (never after today - no preparation lead time); not on a live order line.
/// <para>Funding, per fund, in due order (day, need number): a row whose payer's approved payments cover it in full (FIFO,
/// <see cref="SpnCover"/>) is Member; otherwise the fund advances it - Advance on a late sponsor, Pool with no responsible
/// sponsor - while what the pocket can still pay (<see cref="ISponsorshipMoneyReader.GetProgramMoneyAsync"/>) covers it in full, else it is Held. Every
/// cash row consumes the running balance; a goods row never does and is never held (Inventory checks the quantity).</para></summary>
internal static class SpnDisbursement
{
    public const int MaxRows = 10_000;

    public static async Task<List<SpnDueFunded>> LoadAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, IReadOnlyCollection<Guid> fundIds, DateOnly to, DateOnly today, int graceDays, CancellationToken ct)
    {
        Guid[] funds = [.. fundIds.Distinct()];
        Dictionary<Guid, Guid> fundOf = await db.Sponsorships.AsNoTracking()
            .Where(s => funds.Contains(s.FundId) && s.Status == SponsorshipStatus.Active)
            .ToDictionaryAsync(s => s.Id, s => s.FundId, ct);
        if (fundOf.Count == 0)
        {
            return [];
        }

        List<SpnDue> dues = await SpnDues.LoadAsync(db, fundOf.Keys, to, ct);
        Guid[] memberIds = [.. dues.Where(d => d.MemberId is not null).Select(d => d.MemberId!.Value).Distinct()];
        IQueryable<SponsorPayment> payments = db.SponsorPayments.AsNoTracking().Where(p => memberIds.Contains(p.MemberId));
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(sponsorshipMoney, payments, ct);
        Dictionary<Guid, decimal> paid = await payments
            .Where(p => !undone.Contains(p.Id) && p.Status == SponsorPaymentStatus.Approved)
            .GroupBy(p => p.MemberId).Select(g => new { g.Key, Sum = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);

        // Coverage per due, by reference: a member's dues in date order against his approved payments.
        Dictionary<SpnDue, decimal> covered = new(ReferenceEqualityComparer.Instance);
        foreach (IGrouping<Guid?, SpnDue> group in dues.Where(d => d.MemberId is not null).GroupBy(d => d.MemberId))
        {
            List<SpnDue> own = [.. group];
            SpnCoverage cover = SpnCover.Apply(own, paid.GetValueOrDefault(group.Key!.Value), today, graceDays);
            for (int i = 0; i < own.Count; i++)
            {
                covered[own[i]] = cover.Covered[i];
            }
        }

        Guid[] assignmentIds = [.. dues.Where(d => d.AssignmentId is not null).Select(d => d.AssignmentId!.Value).Distinct()];
        HashSet<(Guid, DateOnly)> taken = [.. (await db.OrderLines.AsNoTracking()
            .Where(l => l.IsLiveLine && assignmentIds.Contains(l.AssignmentId))
            .Select(l => new { l.AssignmentId, l.DueDate }).ToListAsync(ct)).Select(x => (x.AssignmentId, x.DueDate))];

        var running = new Dictionary<Guid, decimal>(await sponsorshipMoney.GetProgramMoneyAsync(funds, ct));
        List<SpnDueFunded> rows = [];
        foreach (SpnDue due in dues)
        {
            if (due.AssignmentId is not { } assignmentId || taken.Contains((assignmentId, due.Day)))
            {
                continue;
            }

            OrderKind kind = due.Nature == SponsorNeedNature.Goods && !due.IsCashAlternative ? OrderKind.Goods : OrderKind.Cash;
            if (kind == OrderKind.Cash ? due.Amount <= 0 : due.Quantity is not > 0 || due.ItemId is null || due.WarehouseId is null)
            {
                continue; // nothing priced (no approved cost) - not disbursable
            }

            Guid fundId = fundOf[due.SponsorshipId];
            bool memberCovers = due.MemberId is not null && covered.GetValueOrDefault(due) >= due.Amount;
            FundedBy fallback = Fallback(due);
            FundedBy? fundedBy;
            if (kind == OrderKind.Goods)
            {
                fundedBy = memberCovers ? FundedBy.Member : fallback;
            }
            else if (memberCovers)
            {
                fundedBy = FundedBy.Member;
                running[fundId] -= due.Amount;
            }
            else if (running[fundId] >= due.Amount)
            {
                fundedBy = fallback;
                running[fundId] -= due.Amount;
            }
            else
            {
                fundedBy = null;
            }

            rows.Add(new SpnDueFunded(due, fundId, kind, fundedBy));
        }

        return rows;
    }

    /// <summary>The issue group of a goods line: one stock issue per (order, family, person, warehouse). Deterministic, so a
    /// line finds its issue without storing the id.</summary>
    /// <summary>One issue per (order, recipient, person, warehouse); the recipient is the family or, for a sponsor need, the
    /// sponsor (SPN-R). A family's group id is unchanged.</summary>
    public static Guid IssueGroup(Guid orderId, Guid? familyId, Guid? recipientSupplierId, Guid? beneficiaryId, Guid warehouseId)
    {
        Guid recipient = familyId ?? recipientSupplierId ?? Guid.Empty;
        Span<byte> bytes = stackalloc byte[64];
        orderId.TryWriteBytes(bytes[..16]);
        recipient.TryWriteBytes(bytes[16..32]);
        (beneficiaryId ?? Guid.Empty).TryWriteBytes(bytes[32..48]);
        warehouseId.TryWriteBytes(bytes[48..]);
        byte[] hash = System.Security.Cryptography.SHA256.HashData(bytes);
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>Who pays a row its sponsor's payments don't cover.</summary>
    public static FundedBy Fallback(SpnDue due) => due.MemberId is null ? FundedBy.Pool : FundedBy.Advance;

    public const string IssueRefType = "SponsorOrder";

    public static DateOnly ClampTo(DateOnly? to, DateOnly today) => to is { } t && t < today ? t : today;
}
