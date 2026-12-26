using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Parties;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Parties;

/// <summary>
/// PTY phase 5: how a party read sees money. ONE decision per request, made on the server (P5 rule B):
/// <list type="bullet">
/// <item>with <c>Finance.Transactions.View</c> (a holder of both permissions included): amounts shown, every money read
/// fund-scoped (<c>ApplyFundScope</c>) - funds out of scope are left out;</item>
/// <item>without it (only <c>Beneficiaries.Sponsorships.View</c>): no fund scope (such a caller has no fund access rows, so a
/// scoped read would show everyone at zero) and every amount null - never zero. Structure (parties, pockets, dates,
/// numbers, kinds) is shown.</item>
/// </list>
/// </summary>
internal sealed record PartyMoneyView(bool Money, IFundContext FundContext)
{
    public static PartyMoneyView For(ICurrentUser user, IFundContext fundContext) =>
        new(user.HasPermission(FinancePermissions.Transactions.View), fundContext);

    /// <summary>Fund-scoped with amounts: for a read whose route already requires a permission that shows amounts
    /// (<c>Finance.Reports.View</c>).</summary>
    public static PartyMoneyView FundScopedWithAmounts(IFundContext fundContext) => new(true, fundContext);

    public decimal? Amount(decimal value) => Money ? value : null;

    /// <summary>The party ledger this caller may sum: fund-scoped for a money reader, org-wide (amounts redacted) otherwise.</summary>
    public IQueryable<PartyLedgerEntry> Ledger(FinanceDbContext db) =>
        db.PartyLedger.AsNoTracking().ApplyFundScope(FundContext, Money);

    public IQueryable<PartyAccount> Accounts(FinanceDbContext db) =>
        db.PartyAccounts.AsNoTracking().ApplyFundScope(db, FundContext, Money);

    /// <summary>Draft / pending documents (their planned party lines are «بانتظار الترحيل»).</summary>
    public IQueryable<Domain.Transactions.FinancialTransaction> Waiting(FinanceDbContext db) =>
        db.FinancialTransactions.AsNoTracking().ApplyFundScope(FundContext, Money)
            .Where(t => t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval);
}

/// <summary>PTY phase 5: party type names in and out of the API (Sponsor / Family / Association).</summary>
internal static class PartyTypes
{
    public static bool TryParse(string? value, out PartyType type) =>
        Enum.TryParse(value, ignoreCase: true, out type) && Enum.IsDefined(type);

    public const string AssociationNameAr = "الجمعية";
}

/// <summary>Sponsor, family and association names for a batch of parties - one call per directory, never per row.</summary>
internal static class PartyNames
{
    public static async Task<Dictionary<(PartyType Type, Guid? Id), string>> ResolveAsync(
        ISupplierDirectory suppliers, IFamilyDirectory families, IEnumerable<(PartyType Type, Guid? Id)> parties, CancellationToken ct)
    {
        var list = parties.Distinct().ToList();
        Guid[] sponsorIds = [.. list.Where(p => p.Type == PartyType.Sponsor && p.Id is not null).Select(p => p.Id!.Value)];
        Guid[] familyIds = [.. list.Where(p => p.Type == PartyType.Family && p.Id is not null).Select(p => p.Id!.Value)];
        Dictionary<(PartyType, Guid?), string> names = new() { [(PartyType.Association, null)] = PartyTypes.AssociationNameAr };
        foreach (SupplierContactRef s in sponsorIds.Length == 0 ? [] : await suppliers.GetContactsAsync(sponsorIds, ct))
        {
            names[(PartyType.Sponsor, s.Id)] = s.NameAr;
        }

        foreach (FamilyRef f in familyIds.Length == 0 ? [] : await families.GetAsync(familyIds, ct))
        {
            names[(PartyType.Family, f.Id)] = f.FullNameAr;
        }

        return names;
    }

    public static string Of(Dictionary<(PartyType Type, Guid? Id), string> names, PartyType type, Guid? id) =>
        names.TryGetValue((type, id), out string? n) ? n : string.Empty;
}

/// <summary>
/// PTY phase 5 (P5 rule C): the party accounts list, built in memory from every sponsor (the Sponsorship rule's types), every
/// family and the association row, joined to the accounts and their sums - a fixed number of queries per call (two directory
/// calls, accounts, ledger sums, waiting sums). The association row is in the set only when <c>type</c> is empty or
/// Association. Then: filter (type, search, hasWaiting) → count → sort (name with <see cref="StringComparer.Ordinal"/> - never
/// a culture comparer, Arabic collation differs between Windows and Linux ICU - then type, then party id; the association's
/// null id last) → page.
/// </summary>
internal static class PartyList
{
    public static async Task<List<PartyAccountRow>> BuildAsync(
        FinanceDbContext db, PartyMoneyView view, ISupplierDirectory suppliers, IFamilyDirectory families,
        PartyType? type, string? search, CancellationToken ct)
    {
        IReadOnlyList<SupplierDonorRef> sponsors = type is null or PartyType.Sponsor ? await suppliers.ListDonorsAsync(ct) : [];
        IReadOnlyList<FamilyListRef> familyRows = type is null or PartyType.Family ? await families.ListAllAsync(ct) : [];
        bool association = type is null or PartyType.Association;

        var accounts = await view.Accounts(db)
            .Select(a => new { a.Id, a.Number, a.PartyType, a.PartyId, a.Status })
            .ToListAsync(ct);
        var sums = await view.Ledger(db)
            .GroupBy(e => e.PartyAccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount), Last = g.Max(e => e.Date) })
            .ToListAsync(ct);
        var waiting = await db.TransactionPartyLines.AsNoTracking()
            .Join(view.Waiting(db), l => l.TransactionId, t => t.Id, (l, t) => l)
            .GroupBy(l => new { l.PartyType, l.PartyId })
            .Select(g => new { g.Key.PartyType, g.Key.PartyId, Amount = g.Sum(l => l.Direction == PartyDirection.In ? l.Amount : -l.Amount), Lines = g.Count() })
            .ToListAsync(ct);

        var accountOf = accounts.ToDictionary(a => (a.PartyType, a.PartyId));
        var sumOf = sums.ToDictionary(s => s.AccountId);
        var waitingOf = waiting.ToDictionary(w => (w.PartyType, w.PartyId));

        PartyAccountRow Row(PartyType partyType, Guid? partyId, string nameAr, bool partyActive)
        {
            var account = accountOf.GetValueOrDefault((partyType, partyId));
            var sum = account is null ? null : sumOf.GetValueOrDefault(account.Id);
            var wait = waitingOf.GetValueOrDefault((partyType, partyId));
            return new PartyAccountRow(
                account?.Id, account?.Number, partyType.ToString(), partyId, nameAr,
                (account?.Status ?? PartyStatus.Active).ToString(), partyActive,
                view.Amount(sum?.Balance ?? 0m), view.Amount(wait?.Amount ?? 0m), (wait?.Lines ?? 0) > 0, sum?.Last);
        }

        List<PartyAccountRow> rows =
        [
            .. sponsors.Select(s => Row(PartyType.Sponsor, s.Id, s.NameAr, s.IsActive)),
            .. familyRows.Select(f => Row(PartyType.Family, f.Id, f.FullNameAr, f.IsActive)),
        ];
        if (association)
        {
            rows.Add(Row(PartyType.Association, null, PartyTypes.AssociationNameAr, true));
        }

        string? text = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        return text is null
            ? rows
            : [.. rows.Where(r => r.NameAr.Contains(text, StringComparison.OrdinalIgnoreCase)
                || r.Number?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)];
    }

    public static IEnumerable<PartyAccountRow> Filter(IEnumerable<PartyAccountRow> rows, PartyType? type, bool? hasWaiting) =>
        rows.Where(r => type is null || r.PartyType == type.ToString())
            .Where(r => hasWaiting is null || r.HasWaiting == hasWaiting);

    public static List<PartyAccountRow> Sort(IEnumerable<PartyAccountRow> rows) =>
        [.. rows.OrderBy(r => r.NameAr, StringComparer.Ordinal)
            .ThenBy(r => PartyTypes.TryParse(r.PartyType, out PartyType t) ? (byte)t : byte.MaxValue)
            .ThenBy(r => r.PartyId is null)
            .ThenBy(r => r.PartyId)];
}

internal sealed class GetPartyAccountsValidator : AbstractValidator<GetPartyAccountsQuery>
{
    public GetPartyAccountsValidator()
    {
        RuleFor(q => q.Type).Must(t => t is null || PartyTypes.TryParse(t, out _)).WithMessage("نوع الطرف غير معروف.");
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>PTY phase 5: <c>GET /api/finance/party-accounts</c> - see <see cref="PartyList"/>.</summary>
internal sealed class GetPartyAccountsHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory families)
    : IQueryHandler<GetPartyAccountsQuery, IReadOnlyList<PartyAccountRow>>
{
    public async Task<Result<IReadOnlyList<PartyAccountRow>>> HandleAsync(GetPartyAccountsQuery query, CancellationToken ct = default)
    {
        PartyType? type = PartyTypes.TryParse(query.Type, out PartyType t) ? t : null;
        List<PartyAccountRow> rows = await PartyList.BuildAsync(
            db, PartyMoneyView.For(currentUser, fundContext), suppliers, families, type, query.Search, ct);
        List<PartyAccountRow> sorted = PartyList.Sort(PartyList.Filter(rows, type, query.HasWaiting));
        return Result.Success<IReadOnlyList<PartyAccountRow>>(sorted.ToPagedList(query.Page, query.PageSize));
    }
}

internal sealed class GetPartyAccountFacetsValidator : AbstractValidator<GetPartyAccountFacetsQuery>
{
    public GetPartyAccountFacetsValidator() =>
        RuleFor(q => q.Type).Must(t => t is null || PartyTypes.TryParse(t, out _)).WithMessage("نوع الطرف غير معروف.");
}

/// <summary>PTY phase 5: <c>GET /api/finance/party-accounts/facets</c> - one build of the whole set (association included),
/// then each facet counts the set filtered by every OTHER filter, so a count always equals what the list would return.
/// Close-out C: <c>totals</c> sum the list's own filtered set from the same build - the per-account sums are the SQL
/// group-bys of <see cref="PartyList.BuildAsync"/> (no extra query; the name search comes from the directories, so the
/// final filter and sum run here). Null for a reader without Finance.Transactions.View.</summary>
internal sealed class GetPartyAccountFacetsHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory families)
    : IQueryHandler<GetPartyAccountFacetsQuery, PartyAccountFacets>
{
    public async Task<Result<PartyAccountFacets>> HandleAsync(GetPartyAccountFacetsQuery query, CancellationToken ct = default)
    {
        PartyType? type = PartyTypes.TryParse(query.Type, out PartyType t) ? t : null;
        var view = PartyMoneyView.For(currentUser, fundContext);
        List<PartyAccountRow> all = await PartyList.BuildAsync(db, view, suppliers, families, null, query.Search, ct);

        Dictionary<string, int> byType = Enum.GetValues<PartyType>().ToDictionary(p => p.ToString(), _ => 0);
        foreach (PartyAccountRow r in PartyList.Filter(all, null, query.HasWaiting))
        {
            byType[r.PartyType]++;
        }

        Dictionary<string, int> byWaiting = new() { ["true"] = 0, ["false"] = 0 };
        foreach (PartyAccountRow r in PartyList.Filter(all, type, null))
        {
            byWaiting[r.HasWaiting ? "true" : "false"]++;
        }

        List<PartyAccountRow> listed = [.. PartyList.Filter(all, type, query.HasWaiting)];
        PartyAccountTotals? totals = view.Money
            ? new PartyAccountTotals(
                listed.Where(r => r.PartyType == nameof(PartyType.Sponsor)).Sum(r => r.Balance ?? 0m),
                listed.Where(r => r.PartyType == nameof(PartyType.Association)).Sum(r => r.Balance ?? 0m),
                listed.Where(r => r.PartyType != nameof(PartyType.Family)).Sum(r => r.Waiting ?? 0m))
            : null;
        return Result.Success(new PartyAccountFacets(listed.Count, new PartyAccountFacetGroups(byType, byWaiting), totals));
    }
}

/// <summary>PTY phase 5: one account's header - shared by the read by id and the read by party.</summary>
internal static class PartyHeader
{
    public static async Task<PartyAccountDetail> BuildAsync(
        FinanceDbContext db, PartyMoneyView view, PartyType type, Guid? partyId, PartyAccount? account, string nameAr, bool partyActive,
        CancellationToken ct)
    {
        decimal totalIn = 0m, totalOut = 0m;
        DateOnly? last = null;
        decimal waiting = 0m;
        if (account is not null)
        {
            var sum = await view.Ledger(db).Where(e => e.PartyAccountId == account.Id)
                .GroupBy(e => 1)
                .Select(g => new
                {
                    In = g.Sum(e => e.Direction == PartyDirection.In ? e.Amount : 0m),
                    Out = g.Sum(e => e.Direction == PartyDirection.Out ? e.Amount : 0m),
                    Last = g.Max(e => (DateOnly?)e.Date),
                })
                .FirstOrDefaultAsync(ct);
            (totalIn, totalOut, last) = (sum?.In ?? 0m, sum?.Out ?? 0m, sum?.Last);
        }

        waiting = await db.TransactionPartyLines.AsNoTracking()
            .Where(l => l.PartyType == type && l.PartyId == partyId)
            .Join(view.Waiting(db), l => l.TransactionId, t => t.Id, (l, t) => l)
            .SumAsync(l => l.Direction == PartyDirection.In ? l.Amount : -l.Amount, ct);
        string? fundName = account is null ? null
            : await db.Funds.AsNoTracking().Where(f => f.Id == account.FreeFundId).Select(f => f.NameAr).FirstOrDefaultAsync(ct);

        return new PartyAccountDetail(
            account?.Id, account?.Number, type.ToString(), partyId, nameAr, (account?.Status ?? PartyStatus.Active).ToString(), partyActive,
            account?.FreeFundId, fundName,
            view.Amount(totalIn - totalOut), view.Amount(waiting), view.Amount(totalIn), view.Amount(totalOut), last);
    }

    /// <summary>The party's name and active flag from its directory; null when the directory doesn't know it.</summary>
    public static async Task<(string NameAr, bool Active)?> PartyAsync(
        ISupplierDirectory suppliers, IFamilyDirectory families, PartyType type, Guid? partyId, CancellationToken ct)
    {
        switch (type)
        {
            case PartyType.Association:
                return (PartyTypes.AssociationNameAr, true);
            case PartyType.Sponsor when partyId is Guid s:
                SupplierContactRef? supplier = (await suppliers.GetContactsAsync([s], ct)).FirstOrDefault();
                return supplier is null ? null : (supplier.NameAr, supplier.IsActive);
            case PartyType.Family when partyId is Guid f:
                FamilyRef? family = (await families.GetAsync([f], ct)).FirstOrDefault();
                return family is null ? null : (family.FullNameAr, family.IsActive);
            default:
                return null;
        }
    }
}

/// <summary>PTY phase 5: <c>GET /api/finance/party-accounts/{id}</c>. Out of the money reader's scope → 404.</summary>
internal sealed class GetPartyAccountHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory families)
    : IQueryHandler<GetPartyAccountQuery, PartyAccountDetail>
{
    public async Task<Result<PartyAccountDetail>> HandleAsync(GetPartyAccountQuery query, CancellationToken ct = default)
    {
        var view = PartyMoneyView.For(currentUser, fundContext);
        PartyAccount? account = await view.Accounts(db).FirstOrDefaultAsync(a => a.Id == query.Id, ct);
        if (account is null)
        {
            return Result.Failure<PartyAccountDetail>(PartyErrors.NotFound);
        }

        (string NameAr, bool Active)? party = await PartyHeader.PartyAsync(suppliers, families, account.PartyType, account.PartyId, ct);
        return Result.Success(await PartyHeader.BuildAsync(
            db, view, account.PartyType, account.PartyId, account, party?.NameAr ?? string.Empty, party?.Active ?? false, ct));
    }
}

internal sealed class GetPartyAccountByPartyValidator : AbstractValidator<GetPartyAccountByPartyQuery>
{
    public GetPartyAccountByPartyValidator()
    {
        RuleFor(q => q.Type).Must(t => PartyTypes.TryParse(t, out _)).WithMessage("نوع الطرف غير معروف.");
        RuleFor(q => q).Must(q => !PartyTypes.TryParse(q.Type, out PartyType t) || t == PartyType.Association == q.PartyId is null)
            .WithName("PartyId").WithMessage("حدّد الكفيل أو الأسرة (الجمعية بلا رقم).");
    }
}

/// <summary>PTY phase 5: <c>GET /api/finance/party-accounts/by-party?type&amp;partyId</c> - the account of a sponsor or
/// family, or the party at zero when it has none yet. A party its directory doesn't know → 404.</summary>
internal sealed class GetPartyAccountByPartyHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory families)
    : IQueryHandler<GetPartyAccountByPartyQuery, PartyAccountDetail>
{
    public async Task<Result<PartyAccountDetail>> HandleAsync(GetPartyAccountByPartyQuery query, CancellationToken ct = default)
    {
        PartyTypes.TryParse(query.Type, out PartyType type);
        (string NameAr, bool Active)? party = await PartyHeader.PartyAsync(suppliers, families, type, query.PartyId, ct);
        if (party is null)
        {
            return Result.Failure<PartyAccountDetail>(PartyErrors.NotFound);
        }

        var view = PartyMoneyView.For(currentUser, fundContext);
        PartyAccount? account = await view.Accounts(db).FirstOrDefaultAsync(a => a.PartyType == type && a.PartyId == query.PartyId, ct);
        return Result.Success(await PartyHeader.BuildAsync(db, view, type, query.PartyId, account, party.Value.NameAr, party.Value.Active, ct));
    }
}

/// <summary>PTY phase 5: <c>GET /api/finance/party-accounts/{id}/pockets</c> - every pocket with movement, waiting lines or
/// a spending limit; fund names from Finance, sponsorship numbers from the engine (one call). Money reader: pockets in
/// funds in scope; redacted reader: every pocket, amounts null.</summary>
internal sealed class GetPartyPocketsHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISponsorPocketDirectory sponsorships)
    : IQueryHandler<GetPartyPocketsQuery, IReadOnlyList<PartyPocketRow>>
{
    public async Task<Result<IReadOnlyList<PartyPocketRow>>> HandleAsync(GetPartyPocketsQuery query, CancellationToken ct = default)
    {
        var view = PartyMoneyView.For(currentUser, fundContext);
        PartyAccount? account = await view.Accounts(db).FirstOrDefaultAsync(a => a.Id == query.Id, ct);
        if (account is null)
        {
            return Result.Failure<IReadOnlyList<PartyPocketRow>>(PartyErrors.NotFound);
        }

        var posted = await view.Ledger(db).Where(e => e.PartyAccountId == account.Id)
            .GroupBy(e => new { e.FundId, e.SponsorshipId })
            .Select(g => new { g.Key.FundId, g.Key.SponsorshipId, Balance = g.Sum(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount) })
            .ToListAsync(ct);
        var waiting = await db.TransactionPartyLines.AsNoTracking()
            .Where(l => l.PartyType == account.PartyType && l.PartyId == account.PartyId)
            .Join(view.Waiting(db), l => l.TransactionId, t => t.Id, (l, t) => l)
            .GroupBy(l => new { l.FundId, l.SponsorshipId })
            .Select(g => new { g.Key.FundId, g.Key.SponsorshipId, Amount = g.Sum(l => l.Direction == PartyDirection.In ? l.Amount : -l.Amount) })
            .ToListAsync(ct);
        var limits = await db.PartyPocketLimits.AsNoTracking()
            .Where(l => l.PartyAccountId == account.Id && l.IsActive)
            .Select(l => new { l.FundId, l.SponsorshipId, l.SpendLimit })
            .ToListAsync(ct);

        var keys = posted.Select(p => (p.FundId, p.SponsorshipId))
            .Concat(waiting.Select(w => (w.FundId, w.SponsorshipId)))
            .Concat(limits.Select(l => (l.FundId, SponsorshipId: (Guid?)l.SponsorshipId)))
            .Where(k => !view.Money || fundContext.CanAccess(k.FundId))
            .Distinct().ToList();
        Guid[] fundIds = [.. keys.Select(k => k.FundId).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Guid[] sponsorshipIds = [.. keys.Select(k => k.SponsorshipId).OfType<Guid>().Distinct()];
        Dictionary<Guid, SponsorPocketRef> numbers = sponsorshipIds.Length == 0 ? []
            : (await sponsorships.GetAsync(sponsorshipIds, ct)).DistinctBy(r => r.SponsorshipId).ToDictionary(r => r.SponsorshipId);

        List<PartyPocketRow> rows = [.. keys.Select(k =>
        {
            SponsorPocketRef? sp = k.SponsorshipId is Guid s ? numbers.GetValueOrDefault(s) : null;
            decimal? limit = k.SponsorshipId is Guid ls ? limits.FirstOrDefault(l => l.FundId == k.FundId && l.SponsorshipId == ls)?.SpendLimit : null;
            return new PartyPocketRow(
                k.FundId, funds.GetValueOrDefault(k.FundId) ?? string.Empty, k.SponsorshipId, sp?.Number, sp?.NameAr,
                view.Amount(posted.FirstOrDefault(p => p.FundId == k.FundId && p.SponsorshipId == k.SponsorshipId)?.Balance ?? 0m),
                view.Amount(waiting.FirstOrDefault(w => w.FundId == k.FundId && w.SponsorshipId == k.SponsorshipId)?.Amount ?? 0m),
                view.Money ? limit : null);
        })
            .OrderBy(r => r.FundNameAr, StringComparer.Ordinal).ThenBy(r => r.FundId)
            .ThenBy(r => r.SponsorshipId is not null).ThenBy(r => r.SponsorshipNumber, StringComparer.Ordinal).ThenBy(r => r.SponsorshipId)];
        return Result.Success<IReadOnlyList<PartyPocketRow>>(rows);
    }
}

internal sealed class GetPartyStatementValidator : AbstractValidator<GetPartyStatementQuery>
{
    public GetPartyStatementValidator() =>
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("From")
            .WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
}

/// <summary>
/// PTY phase 5: <c>GET /api/finance/party-accounts/{id}/statement</c> - opening (Σ before <c>from</c>), the rows of the period
/// in date order with a running balance, closing = opening + rows, and the waiting planned lines under them. On a payer's row
/// the counterpart is the family helped (the family rows of the same document, or the «صرف عن» family); on a family's row it
/// is who paid. Default period: the first of this month to today (Cairo). A fixed number of queries: rows, opening,
/// documents, the documents' other rows, waiting, funds, then one call per directory.
/// </summary>
internal sealed class GetPartyStatementHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory families, ISponsorPocketDirectory sponsorships)
    : IQueryHandler<GetPartyStatementQuery, PartyStatement>
{
    public async Task<Result<PartyStatement>> HandleAsync(GetPartyStatementQuery query, CancellationToken ct = default)
    {
        var view = PartyMoneyView.For(currentUser, fundContext);
        PartyAccount? account = await view.Accounts(db).FirstOrDefaultAsync(a => a.Id == query.Id, ct);
        if (account is null)
        {
            return Result.Failure<PartyStatement>(PartyErrors.NotFound);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly to = query.To ?? today;
        DateOnly from = query.From ?? new DateOnly(to.Year, to.Month, 1);

        IQueryable<PartyLedgerEntry> mine = view.Ledger(db).Where(e => e.PartyAccountId == account.Id)
            .Where(e => query.FundId == null || e.FundId == query.FundId)
            .Where(e => query.SponsorshipId == null || e.SponsorshipId == query.SponsorshipId);
        decimal opening = await mine.Where(e => e.Date < from).SumAsync(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount, ct);
        List<PartyLedgerEntry> entries = await mine.Where(e => e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date).ThenBy(e => e.PostedAtUtc).ThenBy(e => e.Id).ToListAsync(ct);

        Guid[] txIds = [.. entries.Select(e => e.TransactionId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> numbers = txIds.Length == 0 ? []
            : await db.FinancialTransactions.AsNoTracking().Where(t => txIds.Contains(t.Id)).ApplyFundScope(fundContext, view.Money)
                .ToDictionaryAsync(t => t.Id, t => t.Number, ct);
        var others = txIds.Length == 0 ? []
            : await db.PartyLedger.AsNoTracking().ApplyFundScope(fundContext, view.Money)
                .Where(e => e.TransactionId != null && txIds.Contains(e.TransactionId.Value) && e.PartyAccountId != account.Id)
                .Join(db.PartyAccounts, e => e.PartyAccountId, a => a.Id,
                    (e, a) => new { TransactionId = e.TransactionId!.Value, e.Direction, a.PartyType, a.PartyId })
                .ToListAsync(ct);
        Guid[] forIds = [.. entries.Select(e => e.ForPartyAccountId).OfType<Guid>().Distinct()];
        var forAccounts = forIds.Length == 0 ? []
            : await db.PartyAccounts.AsNoTracking().ApplyFundScope(db, fundContext, view.Money).Where(a => forIds.Contains(a.Id))
                .Select(a => new { a.Id, a.PartyType, a.PartyId }).ToListAsync(ct);

        var waitingLines = await db.TransactionPartyLines.AsNoTracking()
            .Where(l => l.PartyType == account.PartyType && l.PartyId == account.PartyId)
            .Where(l => query.FundId == null || l.FundId == query.FundId)
            .Where(l => query.SponsorshipId == null || l.SponsorshipId == query.SponsorshipId)
            .Join(view.Waiting(db), l => l.TransactionId, t => t.Id, (l, t) => new { l.TransactionId, t.Number, t.Date, l.FundId, l.SponsorshipId, l.Kind, l.Direction, l.Amount })
            .OrderBy(x => x.Date).ThenBy(x => x.Number)
            .ToListAsync(ct);

        Guid[] fundIds = [.. entries.Select(e => e.FundId).Concat(waitingLines.Select(w => w.FundId)).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Guid[] sponsorshipIds = [.. entries.Select(e => e.SponsorshipId).Concat(waitingLines.Select(w => w.SponsorshipId)).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> spNumbers = sponsorshipIds.Length == 0 ? []
            : (await sponsorships.GetAsync(sponsorshipIds, ct)).DistinctBy(r => r.SponsorshipId).ToDictionary(r => r.SponsorshipId, r => r.Number);
        Dictionary<(PartyType Type, Guid? Id), string> names = await PartyNames.ResolveAsync(suppliers, families,
            others.Select(o => (o.PartyType, o.PartyId)).Concat(forAccounts.Select(a => (a.PartyType, a.PartyId)))
                .Append((account.PartyType, account.PartyId)), ct);

        string? Counterpart(PartyLedgerEntry e)
        {
            if (e.ForPartyAccountId is Guid forId && forAccounts.FirstOrDefault(a => a.Id == forId) is { } helped)
            {
                return PartyNames.Of(names, helped.PartyType, helped.PartyId);
            }

            if (e.TransactionId is not Guid tx || e.Kind == PartyLedgerKind.Move)
            {
                return null;
            }

            // A family's In row: who paid (the payers' rows of the document). A payer's Out row: the families it reached.
            IEnumerable<string> parties = account.PartyType == PartyType.Family
                ? others.Where(o => o.TransactionId == tx && o.PartyType != PartyType.Family).Select(o => PartyNames.Of(names, o.PartyType, o.PartyId))
                : others.Where(o => o.TransactionId == tx && o.PartyType == PartyType.Family).Select(o => PartyNames.Of(names, o.PartyType, o.PartyId));
            string joined = string.Join("، ", parties.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal));
            return joined.Length == 0 ? null : joined;
        }

        decimal running = opening;
        List<PartyStatementRow> rows = [];
        foreach (PartyLedgerEntry e in entries)
        {
            running += e.Direction == PartyDirection.In ? e.Amount : -e.Amount;
            rows.Add(new PartyStatementRow(
                e.Date, e.TransactionId, e.TransactionId is Guid t && numbers.TryGetValue(t, out string? n) ? n : null,
                e.FundId, funds.GetValueOrDefault(e.FundId) ?? string.Empty, e.SponsorshipId,
                e.SponsorshipId is Guid s ? spNumbers.GetValueOrDefault(s) : null,
                e.Kind.ToString(), e.Direction.ToString(), Counterpart(e),
                e.Direction == PartyDirection.In ? view.Amount(e.Amount) : null,
                e.Direction == PartyDirection.Out ? view.Amount(e.Amount) : null,
                view.Amount(running)));
        }

        List<PartyStatementWaiting> waiting = [.. waitingLines.Select(w => new PartyStatementWaiting(
            w.TransactionId, w.Number, w.Date, w.FundId, funds.GetValueOrDefault(w.FundId) ?? string.Empty, w.SponsorshipId,
            w.SponsorshipId is Guid s ? spNumbers.GetValueOrDefault(s) : null, w.Kind.ToString(), w.Direction.ToString(), view.Amount(w.Amount)))];

        return Result.Success(new PartyStatement(
            account.Id, account.Number, account.PartyType.ToString(), PartyNames.Of(names, account.PartyType, account.PartyId),
            from, to, query.FundId, query.SponsorshipId, view.Amount(opening), rows, waiting, view.Amount(running)));
    }
}
