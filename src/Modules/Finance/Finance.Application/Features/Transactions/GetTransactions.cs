using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Results;
using Finance.Application.Features.Parties;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Parties;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

internal sealed class GetTransactionsValidator : AbstractValidator<GetTransactionsQuery>
{
    public GetTransactionsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Type).Must(t => t is null || EnumInput.TryParseDefined(t, out TransactionType _)).WithMessage("نوع الحركة غير معروف.");
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out TransactionStatus _)).WithMessage("حالة الحركة غير معروفة.");
        RuleFor(q => q.Source).Must(s => s is null || EnumInput.TryParseDefined(s, out TransactionSource _)).WithMessage("مصدر الحركة غير معروف.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
        RuleFor(q => q.PartyType).Must(t => t is null || PartyTypes.TryParse(t, out _)).WithMessage("نوع الطرف غير معروف.");
        RuleFor(q => q).Must(q => q.PartyType is null && q.PartyId is null
                || PartyTypes.TryParse(q.PartyType, out PartyType t) && t == PartyType.Association == q.PartyId is null)
            .WithName("PartyId").WithMessage("حدّد الكفيل أو الأسرة (الجمعية بلا رقم).");
    }
}

/// <summary>
/// Finance.Transactions.View - the register (plan §3): every status (FR-48), fund-scoped (a transfer from either side),
/// newest first, paged. Filters by type, status, source, fund (either side of a transfer), account (any side), category, supplier,
/// date range, needs-review, needs-action (FRD-A2) and a search (<see cref="TransactionSearch"/>). Names come from one join per page, never one query
/// per row.
/// </summary>
/// PTY phase 5: <c>partyType</c> + <c>partyId</c> keep the documents that name that party - a posted party row, a planned
/// line, a family payee, one of an order's families or a sponsor source - filtered on the raw rows; each row carries its <c>party</c> (TransactionParties).
internal sealed class GetTransactionsHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory families, ICurrentUser currentUser) : IQueryHandler<GetTransactionsQuery, TransactionPage>
{
    public async Task<Result<TransactionPage>> HandleAsync(GetTransactionsQuery query, CancellationToken ct = default)
    {
        TransactionType? type = query.Type is not null && EnumInput.TryParseDefined(query.Type, out TransactionType t) ? t : null;
        TransactionStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransactionStatus s) ? s : null;
        TransactionSource? source = query.Source is not null && EnumInput.TryParseDefined(query.Source, out TransactionSource ms) ? ms : null;

        Guid[]? funds = await FundPockets.WithAsync(db, query.FundId, ct);
        IQueryable<FinancialTransaction> q = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .WhereCreatedByMe(query.CreatedByMe, currentUser, x => x.CreatedBy)
            .Where(x => type == null || x.Type == type)
            .Where(x => status == null || x.Status == status)
            .Where(x => source == null || x.Source == source)
            .Where(x => funds == null || funds.Contains(x.FundId) || x.ToFundId != null && funds.Contains(x.ToFundId.Value))
            .Where(x => query.AccountId == null || x.AccountId == query.AccountId || x.FromAccountId == query.AccountId || x.ToAccountId == query.AccountId)
            .Where(x => query.CategoryId == null || x.CategoryId == query.CategoryId)
            .Where(x => query.SupplierId == null || x.PayeeSupplierId == query.SupplierId || x.SourceSupplierId == query.SupplierId)
            .Where(x => query.From == null || x.Date >= query.From)
            .Where(x => query.To == null || x.Date <= query.To)
            .Where(x => query.NeedsReview == null || x.NeedsReview == query.NeedsReview);
        if (query.NeedsAction == true)
        {
            // FRD-A2 «تحتاج إجراء»: still waiting (a Draft, or a PendingApproval left from before NOAPP, which can still be
            // posted), or flagged for review and not closed (the dashboard's review count).
            q = q.Where(x => x.Status == TransactionStatus.Draft || x.Status == TransactionStatus.PendingApproval
                || x.NeedsReview && x.Status != TransactionStatus.Rejected && x.Status != TransactionStatus.Cancelled);
        }

        if (PartyTypes.TryParse(query.PartyType, out PartyType partyType))
        {
            Guid? partyId = query.PartyId;
            q = q.Where(x => db.PartyLedger.Any(e => e.TransactionId == x.Id
                        && db.PartyAccounts.Any(a => a.Id == e.PartyAccountId && a.PartyType == partyType && a.PartyId == partyId))
                || db.TransactionPartyLines.Any(l => l.TransactionId == x.Id && l.PartyType == partyType && l.PartyId == partyId)
                || partyType == PartyType.Family && (x.PayeeFamilyId == partyId || db.TransactionFamilies.Any(f => f.TransactionId == x.Id && f.FamilyId == partyId))
                || partyType == PartyType.Sponsor && x.SourceSupplierId == partyId);
        }

        Result<IQueryable<FinancialTransaction>> searched = await TransactionSearch.ApplyAsync(db, fundContext, suppliers, families, q, query.Search, ct);
        if (searched.IsFailure)
        {
            return Result.Failure<TransactionPage>(searched.Error);
        }

        q = searched.Value!;
        int total = await q.CountAsync(ct);
        List<FinancialTransaction> page = await q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);

        IReadOnlyList<TransactionSummary> rows = await TransactionMap.SummariesAsync(db, fundContext, page, suppliers, families, ct);
        Dictionary<Guid, TransactionParty> parties = await TransactionParties.ForAsync(db, fundContext, suppliers, families, page, ct);
        return Result.Success(new TransactionPage(
            [.. rows.Select(r => parties.TryGetValue(r.Id, out TransactionParty? p) ? r with { Party = p } : r)], total, query.Page, query.PageSize));
    }
}

/// <summary>Finance.Transactions.View. One document with every name the screen shows - accounts, funds, category from
/// Finance; supplier, beneficiary, creator and approver through the other modules' Contracts (one call
/// each). Out of scope → 404.</summary>
internal sealed class GetTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
    IEmployeeDirectory employees, INeedDirectory needs, ICurrentUser user) : IQueryHandler<GetTransactionQuery, TransactionDetail>
{
    public async Task<Result<TransactionDetail>> HandleAsync(GetTransactionQuery query, CancellationToken ct = default)
    {
        FinancialTransaction? t = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (t is null)
        {
            return Result.Failure<TransactionDetail>(TransactionErrors.NotFound);
        }

        Guid[] accountIds = [.. new[] { t.AccountId, t.FromAccountId, t.ToAccountId }.OfType<Guid>()];
        Dictionary<Guid, string> accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.NameAr, ct);
        Guid[] fundIds = [.. new[] { (Guid?)t.FundId, t.ToFundId }.OfType<Guid>()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext).Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        string? category = t.CategoryId is Guid c ? await db.TransactionCategories.AsNoTracking().Where(x => x.Id == c).Select(x => x.NameAr).FirstOrDefaultAsync(ct) : null;
        Guid[] linked = [.. new[] { t.ReversesTransactionId, t.ReversedByTransactionId }.OfType<Guid>()];
        Dictionary<Guid, string> numbers = await db.FinancialTransactions.AsNoTracking().Where(x => linked.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);

        var supplierNames = (await suppliers.GetAsync([.. new[] { t.SourceSupplierId, t.PayeeSupplierId }.OfType<Guid>()], ct)).ToDictionary(x => x.Id, x => x.NameAr);
        string? beneficiary = t.PayeeFamilyId is Guid b ? (await beneficiaries.GetAsync([b], ct)).FirstOrDefault()?.FullNameAr : null;
        var people = (await employees.GetAsync([.. new[] { t.CreatedBy, t.ApprovedBy, t.BelowZeroConfirmedBy }.OfType<Guid>()], ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        Dictionary<Guid, LoanLink> loans = await TransactionMap.LoanLinksAsync(db, fundContext, [t.LoanId], ct);
        LoanLink? loan = TransactionMap.Link(loans, t.LoanId);

        static string? Name(Dictionary<Guid, string> map, Guid? id) => id is Guid g && map.TryGetValue(g, out string? n) ? n : null;
        FundKind kind = t.FundKind;

        return Result.Success(new TransactionDetail(
            t.Id, t.Number, t.Type.ToString(), t.Status.ToString(), t.Date, t.Amount,
            t.FundId, Name(funds, t.FundId) ?? string.Empty, kind.ToString(), t.ToFundId, Name(funds, t.ToFundId), t.IsInterFund,
            t.AccountId, Name(accounts, t.AccountId), t.FromAccountId, Name(accounts, t.FromAccountId), t.ToAccountId, Name(accounts, t.ToAccountId),
            t.CategoryId, category, t.AdjustmentSign, t.PaymentMethod?.ToString(),
            t.SourceSupplierId, Name(supplierNames, t.SourceSupplierId), t.SourceText,
            t.PayeeSupplierId, Name(supplierNames, t.PayeeSupplierId), t.PayeeFamilyId, beneficiary, t.PayeeText,
            t.Reference, t.Notes,
            t.SourceReceiptId, t.SourcePurchaseOrderId, t.ReconciliationId,
            t.ReversesTransactionId, Name(numbers, t.ReversesTransactionId), t.ReversedByTransactionId, Name(numbers, t.ReversedByTransactionId), t.ReversalReason,
            t.IsSystemGenerated, t.NeedsReview, t.NeedsReviewReason, t.AttachmentPath is not null, t.AttachmentFileName,
            t.CreatedBy, Name(people, t.CreatedBy), t.CreatedAtUtc, t.SubmittedBy, t.SubmittedAtUtc,
            t.ApprovedBy, Name(people, t.ApprovedBy), t.ApprovedAtUtc, t.RejectedBy, t.RejectedAtUtc, t.RejectReason,
            t.CancelledBy, t.CancelledAtUtc, t.CancelReason, t.Source.ToString(),
            t.LoanId, loan?.Number, loan?.BorrowerName, t.SettlesEntryId, t.PayrollPostingId,
            // INT: the module that owns this document's amount and fund («Sponsorship» / «KitchenCost»), null when Finance does.
            t.IsSponsorshipDocument ? "Sponsorship" : t.IsKitchenCost ? "KitchenCost" : null,
            await TransactionParties.LinesAsync(db, fundContext, beneficiaries, suppliers, t.Id, ct),
            await NeedChipsAsync(t.Id, ct),
            await ReverseBlockedAsync(t, ct),
            await LinksAsync(t, ct), t.BelowZeroConfirmedBy, Name(people, t.BelowZeroConfirmedBy)));
    }

    /// <summary>association_docs#157: the document this one is part of, or the transfer that brought its fund the rest (on a reversal:
    /// that transfer's own reversal). Whoever sees one of the pair sees the other: they share a fund.</summary>
    private async Task<IReadOnlyList<LinkedDocument>> LinksAsync(FinancialTransaction t, CancellationToken ct)
    {
        List<FinancialTransaction> linked = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(x => x.PartOfTransactionId == t.Id || x.Id == t.PartOfTransactionId).ToListAsync(ct);
        Guid[] fundIds = [.. linked.Select(x => x.FundId).Distinct()];
        Dictionary<Guid, string> names = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        return [.. linked.Select(x => new LinkedDocument(
            x.Id, x.Number, x.Type.ToString(), x.Amount, names.GetValueOrDefault(x.FundId), x.Id == t.PartOfTransactionId))];
    }

    /// <summary>Why «عكس» would refuse this posted document now, from the command's own rules (<see cref="ReversalRules"/>). Null
    /// when they allow it, and on a document that is not posted.</summary>
    private async Task<ReverseBlock?> ReverseBlockedAsync(FinancialTransaction t, CancellationToken ct)
    {
        if (t.Status != TransactionStatus.Approved)
        {
            return null;
        }

        Result allowed = await ReversalRules.CheckAsync(db, fundContext, t, ct);
        return allowed.IsFailure ? new ReverseBlock(allowed.Error.Code, allowed.Error.LocalizedMessage()) : null;
    }

    /// <summary>NWF N3 (05): the needs this expense pays for, as chips. A need the caller can't read (health-sensitive without
    /// Members.Health) is a hidden chip with no id and no number; one call each to Finance and the need directory.</summary>
    private async Task<IReadOnlyList<TransactionNeedChip>> NeedChipsAsync(Guid transactionId, CancellationToken ct)
    {
        List<Guid> ids = await db.TransactionNeeds.AsNoTracking().Where(n => n.TransactionId == transactionId)
            .OrderBy(n => n.NeedId).Select(n => n.NeedId).ToListAsync(ct);
        if (ids.Count == 0)
        {
            return [];
        }

        // A caller who can't read needs at all (neither Inventory.Beneficiaries.View nor Needs.ViewMoney) gets every chip hidden: no id, no number.
        Dictionary<Guid, string> visible = !user.HasPermission(BeneficiariesPermissions.Beneficiaries.View) && !user.HasPermission(BeneficiariesPermissions.Needs.ViewMoney)
            ? []
            : (await needs.GetAsync(ids, user.HasPermission(BeneficiariesPermissions.Members.Health), ct)).ToDictionary(n => n.Id, n => n.Number);
        return [.. ids.Where(visible.ContainsKey).Select(id => new TransactionNeedChip(id, visible[id], false)).OrderBy(c => c.Number, StringComparer.Ordinal)
            .Concat(ids.Where(id => !visible.ContainsKey(id)).Select(_ => new TransactionNeedChip(null, null, true)))];
    }
}

/// <summary>Finance.Transactions.View (FR-51). The document's trail: every status change (with who and why) plus the audit
/// interceptor's rows for the document itself (<c>shared.audit_logs</c>, entity <c>FinancialTransaction</c>), oldest first.</summary>
internal sealed class GetTransactionHistoryHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetTransactionHistoryQuery, IReadOnlyList<TransactionHistoryItem>>
{
    public async Task<Result<IReadOnlyList<TransactionHistoryItem>>> HandleAsync(GetTransactionHistoryQuery query, CancellationToken ct = default)
    {
        if (!await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).AnyAsync(t => t.Id == query.Id, ct))
        {
            return Result.Failure<IReadOnlyList<TransactionHistoryItem>>(TransactionErrors.NotFound);
        }

        List<TransactionStatusHistory> statuses = await db.TransactionStatusHistory.AsNoTracking()
            .Where(h => h.TransactionId == query.Id).OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);
        string entityId = query.Id.ToString();
        List<AuditLog> audits = await db.Set<AuditLog>().AsNoTracking()
            .Where(a => a.EntityName == nameof(FinancialTransaction) && a.EntityId == entityId)
            .OrderBy(a => a.Timestamp).ToListAsync(ct);

        Guid[] people = [.. statuses.Select(h => h.EmployeeId).OfType<Guid>()
            .Concat(audits.Select(a => Guid.TryParse(a.UserId, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty)).Distinct()];
        var names = (await employees.GetAsync(people, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        IEnumerable<TransactionHistoryItem> statusItems = statuses.Select(h => new TransactionHistoryItem(
            h.AtUtc, "Status", h.FromStatus?.ToString(), h.ToStatus.ToString(), h.EmployeeId,
            h.EmployeeId is Guid e && names.TryGetValue(e, out string? n) ? n : null, h.Reason, null, null));
        IEnumerable<TransactionHistoryItem> auditItems = audits.Select(a =>
        {
            Guid? who = Guid.TryParse(a.UserId, out Guid g) ? g : null;
            return new TransactionHistoryItem(
                a.Timestamp.UtcDateTime, "Audit", null, null, who, who is Guid w && names.TryGetValue(w, out string? n) ? n : null, null,
                a.Action.ToString(), a.ChangedColumns);
        });

        return Result.Success<IReadOnlyList<TransactionHistoryItem>>([.. statusItems.Concat(auditItems).OrderBy(i => i.AtUtc).ThenBy(i => i.Kind)]);
    }
}

/// <summary>The register row, in one place (the list, the approvals queue, the reports' register), built from a page of
/// documents with one query per name table - never one per row.</summary>
internal static class TransactionMap
{
    /// FRD-A1: <paramref name="suppliers"/> / <paramref name="families"/> name each row's counterparty (one call per directory
    /// per page); pass null to skip the names.
    public static async Task<IReadOnlyList<TransactionSummary>> SummariesAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<FinancialTransaction> page,
        ISupplierDirectory? suppliers, IFamilyDirectory? families, CancellationToken ct)
    {
        Guid[] accountIds = [.. page.SelectMany(t => new[] { t.AccountId, t.FromAccountId, t.ToAccountId }).OfType<Guid>().Distinct()];
        Guid[] fundIds = [.. page.Select(t => t.FundId).Concat(page.Where(t => t.IsInterFund).Select(t => t.ToFundId).OfType<Guid>()).Distinct()];
        Guid[] categoryIds = [.. page.Select(t => t.CategoryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.NameAr, ct);
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext).Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Dictionary<Guid, string> categories = await db.TransactionCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Dictionary<Guid, LoanLink> loans = await LoanLinksAsync(db, fundContext, page.Select(t => t.LoanId), ct);
        // A reversal carries no other party of its own: its original names it, read in the caller's scope like the row itself.
        Guid[] originalIds = [.. page.Where(t => t.Type == TransactionType.Reversal).Select(t => t.ReversesTransactionId).OfType<Guid>().Distinct()];
        Dictionary<Guid, FinancialTransaction> originals = originalIds.Length == 0 ? []
            : await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext).Where(t => originalIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        FinancialTransaction[] naming = [.. page, .. originals.Values];
        Guid[] supplierIds = [.. naming.SelectMany(t => new[] { t.SourceSupplierId, t.PayeeSupplierId }).OfType<Guid>().Distinct()];
        Guid[] familyIds = [.. naming.Select(t => t.PayeeFamilyId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> supplierNames = suppliers is null || supplierIds.Length == 0 ? []
            : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(x => x.Id, x => x.NameAr);
        Dictionary<Guid, string> familyNames = families is null || familyIds.Length == 0 ? []
            : (await families.GetAsync(familyIds, ct)).ToDictionary(x => x.Id, x => x.FullNameAr);
        static string? Name(Dictionary<Guid, string> map, Guid? id) => id is Guid g && map.TryGetValue(g, out string? n) ? n : null;

        // The register's search (TransactionSearch) matches these same names: change both together.
        // FRD-A1: income → its source; expense → its supplier, else its family, else the free text; reversal → its original's;
        // other types → null.
        string? Counterparty(FinancialTransaction t) => t.Type switch
        {
            TransactionType.Income => Name(supplierNames, t.SourceSupplierId) ?? t.SourceText,
            TransactionType.Expense => Name(supplierNames, t.PayeeSupplierId) ?? Name(familyNames, t.PayeeFamilyId) ?? t.PayeeText,
            TransactionType.Reversal => t.ReversesTransactionId is Guid o && originals.TryGetValue(o, out FinancialTransaction? original) ? Counterparty(original) : null,
            _ => null,
        };

        return [.. page.Select(t => new TransactionSummary(
            t.Id, t.Number, t.Type.ToString(), t.Status.ToString(), t.Date, t.Amount,
            t.FundId, Name(funds, t.FundId) ?? string.Empty, t.ToFundId, t.IsInterFund,
            t.AccountId, Name(accounts, t.AccountId), t.FromAccountId, Name(accounts, t.FromAccountId), t.ToAccountId, Name(accounts, t.ToAccountId),
            t.CategoryId, Name(categories, t.CategoryId),
            t.IsSystemGenerated, t.NeedsReview, t.ReversesTransactionId, t.ReversedByTransactionId,
            t.CreatedBy, t.CreatedAtUtc, t.ApprovedBy, t.ApprovedAtUtc, t.Source.ToString(),
            t.LoanId, Link(loans, t.LoanId)?.Number, Link(loans, t.LoanId)?.BorrowerName, t.SettlesEntryId, t.PayrollPostingId,
            Party: null, CounterpartyNameAr: Counterparty(t), Notes: t.Notes,
            ToFundNameAr: t.IsInterFund ? Name(funds, t.ToFundId) : null))];
    }

    /// <summary>R2-FIX-1 (A-1): the loan number and borrower of the documents' loans - one query, none when no document
    /// carries a loan.</summary>
    public static async Task<Dictionary<Guid, LoanLink>> LoanLinksAsync(FinanceDbContext db, IFundContext fundContext, IEnumerable<Guid?> loanIds, CancellationToken ct)
    {
        Guid[] ids = [.. loanIds.OfType<Guid>().Distinct()];
        return ids.Length == 0
            ? []
            : await db.Loans.AsNoTracking().ApplyFundScope(fundContext).Where(l => ids.Contains(l.Id))
                .Join(db.Borrowers, l => l.BorrowerId, b => b.Id, (l, b) => new { l.Id, l.Number, b.FullName })
                .ToDictionaryAsync(x => x.Id, x => new LoanLink(x.Number, x.FullName), ct);
    }

    public static LoanLink? Link(Dictionary<Guid, LoanLink> map, Guid? id) => id is Guid g && map.TryGetValue(g, out LoanLink? l) ? l : null;
}

/// <summary>PTY phase 5: the party of each register row and the party lines of one document - a fixed number of queries
/// (posted rows, planned lines, one call per directory), never one per row.</summary>
internal static class TransactionParties
{
    /// <summary>The sponsor (preferred) or family each document names: its posted party rows, else its planned lines, else its
    /// family payee or a sponsor-capable source. The association alone gives no party. An order for many families names one of them and
    /// says there are more («وأسر أخرى»); the document's page lists them all. The register's search
    /// (<see cref="TransactionSearch"/>) follows the same choice: change both together.</summary>
    public static async Task<Dictionary<Guid, TransactionParty>> ForAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory families,
        IReadOnlyList<FinancialTransaction> page, CancellationToken ct)
    {
        Guid[] ids = [.. page.Select(t => t.Id)];
        if (ids.Length == 0)
        {
            return [];
        }

        var posted = await db.PartyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.TransactionId != null && ids.Contains(e.TransactionId.Value))
            .Join(db.PartyAccounts.AsNoTracking().Where(a => a.PartyType != PartyType.Association), e => e.PartyAccountId, a => a.Id,
                (e, a) => new { TransactionId = e.TransactionId!.Value, a.PartyType, a.PartyId })
            .Distinct().ToListAsync(ct);
        var planned = await db.TransactionPartyLines.AsNoTracking()
            .Where(l => ids.Contains(l.TransactionId) && l.PartyType != PartyType.Association)
            .Select(l => new { l.TransactionId, l.PartyType, l.PartyId })
            .Distinct().ToListAsync(ct);
        Guid[] sources = [.. page.Select(t => t.SourceSupplierId).OfType<Guid>().Distinct()];
        HashSet<Guid> sponsorSources = sources.Length == 0 ? []
            : [.. (await suppliers.GetAsync(sources, ct)).Where(s => s.Allows(SupplierFeatures.Sponsorship)).Select(s => s.Id)];

        Dictionary<Guid, (PartyType Type, Guid? Id)> chosen = [];
        HashSet<Guid> manyFamilies = [];
        foreach (FinancialTransaction t in page)
        {
            var named = posted.Where(p => p.TransactionId == t.Id).Select(p => (p.PartyType, p.PartyId)).ToList();
            if (named.Count == 0)
            {
                named = [.. planned.Where(p => p.TransactionId == t.Id).Select(p => (p.PartyType, p.PartyId))];
            }

            if (named.Count == 0 && t.PayeeFamilyId is Guid payee)
            {
                named.Add((PartyType.Family, payee));
            }

            if (named.Count == 0 && t.SourceSupplierId is Guid source && sponsorSources.Contains(source))
            {
                named.Add((PartyType.Sponsor, source));
            }

            if (named.Count > 0)
            {
                chosen[t.Id] = named.OrderBy(n => n.PartyType == PartyType.Sponsor ? 0 : 1).ThenBy(n => n.PartyId).First();
                if (chosen[t.Id].Type == PartyType.Family && named.Distinct().Count() > 1)
                {
                    manyFamilies.Add(t.Id);
                }
            }
        }

        Dictionary<(PartyType Type, Guid? Id), string> names = await PartyNames.ResolveAsync(suppliers, families, chosen.Values, ct);
        return chosen.ToDictionary(c => c.Key, c => new TransactionParty(
            c.Value.Type.ToString(), c.Value.Id,
            PartyNames.Of(names, c.Value.Type, c.Value.Id) + (manyFamilies.Contains(c.Key) ? " وأسر أخرى" : string.Empty)));
    }

    /// <summary>One document's party lines: the posted rows when it has any, else its planned lines (a Draft).</summary>
    public static async Task<IReadOnlyList<TransactionPartyLineItem>> LinesAsync(
        FinanceDbContext db, IFundContext fundContext, IFamilyDirectory families, ISupplierDirectory suppliers, Guid transactionId, CancellationToken ct)
    {
        var posted = await db.PartyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.TransactionId == transactionId)
            .Join(db.PartyAccounts.AsNoTracking(), e => e.PartyAccountId, a => a.Id, (e, a) => new { e, a.PartyType, a.PartyId })
            .OrderBy(x => x.e.Direction).ThenBy(x => x.PartyType).ThenBy(x => x.e.Id)
            .ToListAsync(ct);
        Guid[] forIds = [.. posted.Select(p => p.e.ForPartyAccountId).OfType<Guid>().Distinct()];
        List<HelpedAccount> forAccounts = await HelpedAccountsAsync(db, forIds, ct);
        List<TransactionPartyLine> planned = posted.Count > 0 ? []
            : await db.TransactionPartyLines.AsNoTracking().Where(l => l.TransactionId == transactionId).OrderBy(l => l.Id).ToListAsync(ct);

        Dictionary<(PartyType Type, Guid? Id), string> names = await PartyNames.ResolveAsync(suppliers, families,
            posted.Select(p => (p.PartyType, p.PartyId))
                .Concat(forAccounts.Select(a => (a.PartyType, a.PartyId)))
                .Concat(planned.Select(l => (l.PartyType, l.PartyId)))
                .Concat(planned.Where(l => l.ForPartyType is not null).Select(l => (l.ForPartyType!.Value, l.ForPartyId))), ct);

        if (posted.Count > 0)
        {
            return [.. posted.Select(p =>
            {
                HelpedAccount? helped = p.e.ForPartyAccountId is Guid f ? forAccounts.FirstOrDefault(a => a.Id == f) : null;
                return new TransactionPartyLineItem(
                    true, p.PartyType.ToString(), p.PartyId, PartyNames.Of(names, p.PartyType, p.PartyId), p.e.FundId, p.e.SponsorshipId,
                    p.e.Kind.ToString(), p.e.Direction.ToString(), p.e.Amount, helped is null ? null : PartyNames.Of(names, helped.PartyType, helped.PartyId));
            })];
        }

        return [.. planned.Select(l => new TransactionPartyLineItem(
            false, l.PartyType.ToString(), l.PartyId, PartyNames.Of(names, l.PartyType, l.PartyId), l.FundId, l.SponsorshipId,
            l.Kind.ToString(), l.Direction.ToString(), l.Amount,
            l.ForPartyType is PartyType ft ? PartyNames.Of(names, ft, l.ForPartyId) : null))];
    }

    /// <summary>The "for" accounts (the family helped) of a document's party rows - their type and party id, for the names.</summary>
#pragma warning disable AMS0002 // names only, for ids taken from fund-scoped rows (the caller's PartyLedger read is gated)
    private static async Task<List<HelpedAccount>> HelpedAccountsAsync(FinanceDbContext db, Guid[] ids, CancellationToken ct) =>
        ids.Length == 0 ? []
            : await db.PartyAccounts.AsNoTracking().Where(a => ids.Contains(a.Id))
                .Select(a => new HelpedAccount(a.Id, a.PartyType, a.PartyId)).ToListAsync(ct);
#pragma warning restore AMS0002

    private sealed record HelpedAccount(Guid Id, PartyType PartyType, Guid? PartyId);
}

/// <summary>R2-FIX-1 (A-1): a document's loan, as the register shows it.</summary>
internal sealed record LoanLink(string Number, string BorrowerName);
