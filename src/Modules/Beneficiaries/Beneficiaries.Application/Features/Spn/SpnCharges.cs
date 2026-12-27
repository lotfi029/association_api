using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Persistence;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>One pocket a payer may draw from, in draw order, with what is usable in it now (posted − held, never below 0).</summary>
internal sealed record SpnPocket(Guid AccountId, Guid? SponsorshipId, decimal Usable);

/// <summary>A sponsor who may pay part of an order: his pockets in draw order (none = no money yet) and the optional cap of
/// the order's sponsorship pocket (decision 13: one order takes at most that much of his money).</summary>
internal sealed record SpnPayer(Guid SupplierId, IReadOnlyList<SpnPocket> Pockets, decimal? Cap);

/// <summary>A cash line to pay: <see cref="PayerSupplierId"/> is its responsible sponsor, null = paid from the pool.</summary>
internal sealed record SpnChargeLine(Guid OrderLineId, decimal Amount, Guid? PayerSupplierId);

/// <summary>One draw: this much of this line from this pocket.</summary>
internal sealed record SpnDraw(Guid OrderLineId, Guid SupplierId, Guid AccountId, Guid? SponsorshipId, decimal Amount);

/// <summary>The result: the draws, what no sponsor could pay per line (P3: the association may pay it), and what the payers
/// could have given in all (their usable money, each capped).</summary>
internal sealed record SpnChargePlan(IReadOnlyList<SpnDraw> Draws, IReadOnlyDictionary<Guid, decimal> Uncovered, decimal Available)
{
    public decimal Shortfall => Uncovered.Values.Sum();

    /// <summary>PTY phase 3: the association's account (null while not opened), read only when the caller asked for it.</summary>
    public Guid? AssociationAccountId { get; init; }

    /// <summary>PTY phase 3: what the association can pay in the order's fund now (posted − held, never below 0).</summary>
    public decimal AssociationAvailable { get; init; }

    /// <summary>What orders waiting to be posted already hold of the association's money in the fund.</summary>
    public decimal AssociationHeld { get; init; }
}

/// <summary>
/// PTY phase 2 - who pays a cash order (decisions 12-13). Pure: no database. A line with a responsible sponsor is paid by him
/// only - also when the due list advanced it (no other sponsor covers his shortfall, decision 12)
/// (own pocket → free pocket → his other pockets, oldest sponsorship first - the caller orders the pockets). Pool lines are
/// shared by the pool payers in proportion to what each can give, rounded to the cent, the cents left given to whoever has the
/// most room. A payer never gives more than his pockets hold, nor more than his cap. What is left is uncovered.
/// </summary>
internal static class SpnChargeAllocator
{
    public static SpnChargePlan Allocate(
        IReadOnlyList<SpnChargeLine> lines, IReadOnlyList<SpnPayer> payers, IReadOnlyList<Guid> poolPayers)
    {
        var state = payers.ToDictionary(p => p.SupplierId, p => new PayerState(p));
        decimal available = state.Values.Sum(s => s.Room);
        List<SpnDraw> draws = [];
        Dictionary<Guid, decimal> uncovered = [];

        foreach (SpnChargeLine line in lines.Where(l => l.PayerSupplierId is not null))
        {
            decimal paid = 0;
            if (state.TryGetValue(line.PayerSupplierId!.Value, out PayerState? payer))
            {
                foreach (Segment segment in payer.Take(line.Amount))
                {
                    draws.Add(new SpnDraw(line.OrderLineId, payer.SupplierId, segment.AccountId, segment.SponsorshipId, segment.Amount));
                    paid += segment.Amount;
                }
            }

            AddUncovered(uncovered, line.OrderLineId, line.Amount - paid);
        }

        List<SpnChargeLine> pool = [.. lines.Where(l => l.PayerSupplierId is null)];
        if (pool.Count > 0)
        {
            List<PayerState> sharers = [.. poolPayers.Distinct().Where(state.ContainsKey).Select(id => state[id])];
            decimal need = pool.Sum(l => l.Amount);
            decimal room = sharers.Sum(s => s.Room);
            decimal target = Math.Min(need, room);
            var shares = sharers.ToDictionary(
                s => s.SupplierId,
                s => room == 0 ? 0 : decimal.Round(target * s.Room / room, 2, MidpointRounding.ToZero));
            decimal left = target - shares.Values.Sum();
            foreach (PayerState s in sharers.OrderByDescending(s => s.Room).ThenBy(s => s.SupplierId))
            {
                decimal add = Math.Min(left, s.Room - shares[s.SupplierId]);
                if (add > 0)
                {
                    shares[s.SupplierId] += add;
                    left -= add;
                }
            }

            Queue<(Guid Supplier, Segment Segment)> segments = new();
            foreach (PayerState s in sharers)
            {
                foreach (Segment segment in s.Take(shares[s.SupplierId]))
                {
                    segments.Enqueue((s.SupplierId, segment));
                }
            }

            foreach (SpnChargeLine line in pool)
            {
                decimal lineLeft = line.Amount;
                while (lineLeft > 0 && segments.Count > 0)
                {
                    (Guid supplier, Segment segment) = segments.Dequeue();
                    decimal take = Math.Min(lineLeft, segment.Amount);
                    draws.Add(new SpnDraw(line.OrderLineId, supplier, segment.AccountId, segment.SponsorshipId, take));
                    lineLeft -= take;
                    if (segment.Amount > take)
                    {
                        // Put the rest back at the front: rebuild the queue with it first.
                        List<(Guid, Segment)> rest = [(supplier, segment with { Amount = segment.Amount - take }), .. segments];
                        segments = new Queue<(Guid, Segment)>(rest);
                    }
                }

                AddUncovered(uncovered, line.OrderLineId, lineLeft);
            }
        }

        return new SpnChargePlan(draws, uncovered, available);
    }

    private static void AddUncovered(Dictionary<Guid, decimal> uncovered, Guid lineId, decimal amount)
    {
        if (amount > 0)
        {
            uncovered[lineId] = uncovered.GetValueOrDefault(lineId) + amount;
        }
    }

    private sealed record Segment(Guid AccountId, Guid? SponsorshipId, decimal Amount);

    private sealed class PayerState(SpnPayer payer)
    {
        private readonly decimal[] left = [.. payer.Pockets.Select(p => Math.Max(0, p.Usable))];
        private decimal capLeft = payer.Cap is decimal cap ? Math.Max(0, cap) : decimal.MaxValue;

        public Guid SupplierId => payer.SupplierId;

        /// <summary>What he can still give: his pockets, capped.</summary>
        public decimal Room => Math.Min(left.Sum(), capLeft);

        public List<Segment> Take(decimal amount)
        {
            List<Segment> taken = [];
            decimal want = Math.Min(amount, capLeft);
            for (int i = 0; i < left.Length && want > 0; i++)
            {
                decimal take = Math.Min(want, left[i]);
                if (take <= 0)
                {
                    continue;
                }

                left[i] -= take;
                want -= take;
                capLeft -= take;
                taken.Add(new Segment(payer.Pockets[i].AccountId, payer.Pockets[i].SponsorshipId, take));
            }

            return taken;
        }
    }
}

/// <summary>
/// PTY phase 2 - reads what the sponsors of an order can pay and plans its charges (<see cref="SpnChargeAllocator"/>).
/// Lock order (the SPN execute path): order row → <c>SpnFunds</c> key → the payers' pocket keys
/// (<see cref="PartyLocks.PocketKey"/>, sorted) - then the reads: the held charges' document states first, then the pockets.
/// Finance posting takes the same pocket keys, so a pocket can't change between the read and this order's commit.
/// </summary>
internal static class SpnCharges
{
    /// <param name="withAssociation">PTY phase 3 (decision 12): also lock and read the association's money in the order's
    /// fund - its pocket key joins the same sorted set, so it is never taken out of order.</param>
    public static async Task<SpnChargePlan> PlanAsync(
        BeneficiariesDbContext db, IPartyBalanceReader reader, DisbursementOrder order, IReadOnlyList<OrderLine> cashLines,
        CancellationToken ct, bool withAssociation = false)
    {
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking()
            .Where(m => m.SponsorshipId == order.SponsorshipId).ToListAsync(ct);
        var supplierOfMember = members.ToDictionary(m => m.Id, m => m.SupplierId);

        List<SpnChargeLine> lines = [.. cashLines
            .Where(l => l.Amount > 0)
            .OrderBy(l => l.DueDate).ThenBy(l => l.Id)
            .Select(l => new SpnChargeLine(
                l.Id, l.Amount,
                l.MemberId is Guid m && supplierOfMember.TryGetValue(m, out Guid s) ? s : null))];

        List<SponsorshipMember> active = [.. members.Where(m => m.Status == MemberStatus.Active)];
        List<Guid> poolPayers = [.. active.Where(m => m.Share is MemberShare.Full or MemberShare.Fixed).Select(m => m.SupplierId).Distinct()];
        if (poolPayers.Count == 0)
        {
            poolPayers = [.. active.Select(m => m.SupplierId).Distinct()];
        }

        HashSet<Guid> suppliers = [.. lines.Where(l => l.PayerSupplierId is not null).Select(l => l.PayerSupplierId!.Value)];
        if (lines.Any(l => l.PayerSupplierId is null))
        {
            suppliers.UnionWith(poolPayers);
        }

        Guid? association = withAssociation ? await reader.GetAssociationAccountIdAsync(ct) : null;
        if (lines.Count == 0 || suppliers.Count == 0)
        {
            SpnChargePlan bare = SpnChargeAllocator.Allocate(lines, [], poolPayers);
            return association is Guid only && lines.Count > 0
                ? await WithAssociationAsync(bare, db, reader, order.FundId, only, lockFirst: true, ct)
                : bare with { AssociationAccountId = association };
        }

        IReadOnlyList<SponsorPartyAccount> accounts = await reader.GetSponsorAccountsAsync([.. suppliers], ct);
        var accountOf = accounts.ToDictionary(a => a.SupplierId, a => a.AccountId);
        List<Guid> accountIds = [.. accountOf.Values];
        List<Guid> locked = association is Guid a0 ? [.. accountIds, a0] : accountIds;
        await LockAsync(db, locked.Distinct().Select(a => PartyLocks.PocketKey(a, order.FundId)), ct);

        Dictionary<(Guid AccountId, Guid? SponsorshipId), decimal> held = await HeldAsync(db, reader, order.FundId, accountIds, ct);
        IReadOnlyList<PartyPocketBalance> pockets = accountIds.Count == 0 ? [] : await reader.GetPocketsAsync(order.FundId, accountIds, ct);
        IReadOnlyDictionary<(Guid AccountId, Guid SponsorshipId), decimal> limits = accountIds.Count == 0
            ? new Dictionary<(Guid, Guid), decimal>()
            : await reader.GetSpendLimitsAsync(order.FundId, accountIds, ct);

        List<Guid> otherSponsorships = [.. pockets.Where(p => p.SponsorshipId is Guid s && s != order.SponsorshipId)
            .Select(p => p.SponsorshipId!.Value).Distinct()];
        Dictionary<Guid, DateTime> age = await db.Sponsorships.AsNoTracking()
            .Where(s => otherSponsorships.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.CreatedAtUtc, ct);

        List<SpnPayer> payers = [];
        foreach (Guid supplier in suppliers)
        {
            if (!accountOf.TryGetValue(supplier, out Guid account))
            {
                payers.Add(new SpnPayer(supplier, [], null));
                continue;
            }

            List<SpnPocket> mine = [.. pockets.Where(p => p.AccountId == account)
                .OrderBy(p => p.SponsorshipId == order.SponsorshipId ? 0 : p.SponsorshipId is null ? 1 : 2)
                .ThenBy(p => p.SponsorshipId is Guid s && age.TryGetValue(s, out DateTime at) ? at : DateTime.MaxValue)
                .ThenBy(p => p.SponsorshipId)
                .Select(p => new SpnPocket(account, p.SponsorshipId,
                    Math.Max(0, p.Posted - held.GetValueOrDefault((account, p.SponsorshipId)))))];
            decimal? cap = limits.TryGetValue((account, order.SponsorshipId), out decimal limit) ? limit : null;
            payers.Add(new SpnPayer(supplier, mine, cap));
        }

        SpnChargePlan plan = SpnChargeAllocator.Allocate(lines, payers, poolPayers);
        return association is Guid assoc
            ? await WithAssociationAsync(plan, db, reader, order.FundId, assoc, lockFirst: false, ct)
            : plan;
    }

    /// <summary>PTY phase 3: the association's usable money in one fund = its posted pockets − what earlier orders it paid
    /// still hold (their expense not posted yet).</summary>
    private static async Task<SpnChargePlan> WithAssociationAsync(
        SpnChargePlan plan, BeneficiariesDbContext db, IPartyBalanceReader reader, Guid fundId, Guid account, bool lockFirst, CancellationToken ct)
    {
        if (lockFirst)
        {
            await LockAsync(db, [PartyLocks.PocketKey(account, fundId)], ct);
        }

        Dictionary<(Guid AccountId, Guid? SponsorshipId), decimal> held = await HeldAsync(db, reader, fundId, [account], ct);
        IReadOnlyList<PartyPocketBalance> pockets = await reader.GetPocketsAsync(fundId, [account], ct);
        decimal waiting = held.Values.Sum();
        return plan with
        {
            AssociationAccountId = account,
            AssociationAvailable = Math.Max(0, pockets.Sum(p => p.Posted) - waiting),
            AssociationHeld = waiting,
        };
    }

    /// <summary>The pocket keys - only inside a transaction (a command); a read (the execute check) has none and takes no lock.</summary>
    private static Task LockAsync(BeneficiariesDbContext db, IEnumerable<long> keys, CancellationToken ct) =>
        db.Database.CurrentTransaction is null ? Task.CompletedTask : AdvisoryLock.AcquireXactAsync(db, keys, ct);

    /// <summary>What earlier executed orders still hold in each pocket: their charges while the order's Finance expense is not
    /// posted yet (no document, or waiting). A posted expense already took the money in the ledger; a rejected, cancelled or
    /// reversed one frees it.</summary>
    private static async Task<Dictionary<(Guid AccountId, Guid? SponsorshipId), decimal>> HeldAsync(
        BeneficiariesDbContext db, IPartyBalanceReader reader, Guid fundId, List<Guid> accountIds, CancellationToken ct)
    {
        if (accountIds.Count == 0)
        {
            return [];
        }

        var charges = await db.OrderCharges.AsNoTracking()
            .Where(c => c.FundId == fundId && accountIds.Contains(c.PartyAccountId))
            .Select(c => new { c.OrderId, c.PartyAccountId, c.SponsorshipId, c.Amount })
            .ToListAsync(ct);
        if (charges.Count == 0)
        {
            return [];
        }

        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states =
            await reader.GetDocumentStatesAsync([.. charges.Select(c => c.OrderId).Distinct()], ct);
        return charges
            .Where(c => states.GetValueOrDefault(c.OrderId) is SponsorshipDocumentState.None or SponsorshipDocumentState.Waiting)
            .GroupBy(c => (c.PartyAccountId, c.SponsorshipId))
            .ToDictionary(g => g.Key, g => g.Sum(c => c.Amount));
    }
}
