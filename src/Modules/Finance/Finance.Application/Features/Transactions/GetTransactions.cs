using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Contracts;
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
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
    }
}

/// <summary>
/// Finance.Transactions.View - the register (plan §3): every status (FR-48), fund-scoped (a transfer from either side),
/// newest first, paged. Filters by type, status, fund (either side of a transfer), account (any side), category, kitchen,
/// season, date range, needs-review and a number/reference search. Names come from one join per page, never one query
/// per row.
/// </summary>
internal sealed class GetTransactionsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetTransactionsQuery, TransactionPage>
{
    public async Task<Result<TransactionPage>> HandleAsync(GetTransactionsQuery query, CancellationToken ct = default)
    {
        TransactionType? type = query.Type is not null && EnumInput.TryParseDefined(query.Type, out TransactionType t) ? t : null;
        TransactionStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransactionStatus s) ? s : null;
        string? pattern = LikePattern.Contains(query.Search);

        IQueryable<FinancialTransaction> q = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(x => type == null || x.Type == type)
            .Where(x => status == null || x.Status == status)
            .Where(x => query.FundId == null || x.FundId == query.FundId || x.ToFundId == query.FundId)
            .Where(x => query.AccountId == null || x.AccountId == query.AccountId || x.FromAccountId == query.AccountId || x.ToAccountId == query.AccountId)
            .Where(x => query.CategoryId == null || x.CategoryId == query.CategoryId)
            .Where(x => query.KitchenId == null || x.KitchenId == query.KitchenId)
            .Where(x => query.SeasonId == null || x.SeasonId == query.SeasonId)
            .Where(x => query.From == null || x.Date >= query.From)
            .Where(x => query.To == null || x.Date <= query.To)
            .Where(x => query.NeedsReview == null || x.NeedsReview == query.NeedsReview)
            .Where(x => pattern == null || EF.Functions.ILike(x.Number, pattern, LikePattern.EscapeChar)
                || x.Reference != null && EF.Functions.ILike(x.Reference, pattern, LikePattern.EscapeChar));

        int total = await q.CountAsync(ct);
        List<FinancialTransaction> page = await q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);

        return Result.Success(new TransactionPage(await TransactionMap.SummariesAsync(db, fundContext, page, ct), total, query.Page, query.PageSize));
    }
}

/// <summary>Finance.Transactions.View. My approval queue: PendingApproval documents in scope that I may approve - a transfer
/// needs both funds in scope, and with <c>Finance.RequireDifferentApprover</c> on my own are left out (O3). Oldest first.</summary>
internal sealed class GetApprovalsHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser) : IQueryHandler<GetApprovalsQuery, TransactionPage>
{
    public async Task<Result<TransactionPage>> HandleAsync(GetApprovalsQuery query, CancellationToken ct = default)
    {
        var caller = Guid.Parse(currentUser.UserId!);
        bool strict = await FinanceSettingsReader.GetBoolAsync(db, FinanceSettingKeys.RequireDifferentApprover, false, ct);
        List<FinancialTransaction> pending = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(x => x.Status == TransactionStatus.PendingApproval)
            .OrderBy(x => x.SubmittedAtUtc).ThenBy(x => x.Id)
            .ToListAsync(ct);
        List<FinancialTransaction> mine = [.. pending.Where(x =>
            fundContext.CanAccess(x.FundId) && (x.ToFundId is not Guid to || fundContext.CanAccess(to))
            && (!strict || (x.CreatedBy ?? x.SubmittedBy) != caller))];
        List<FinancialTransaction> page = [.. mine.Skip((Math.Max(query.Page, 1) - 1) * query.PageSize).Take(Math.Clamp(query.PageSize, 1, 200))];
        return Result.Success(new TransactionPage(await TransactionMap.SummariesAsync(db, fundContext, page, ct), mine.Count, query.Page, query.PageSize));
    }
}

/// <summary>Finance.Transactions.View. One document with every name the screen shows - accounts, funds, category from
/// Finance; supplier, beneficiary, kitchen, season, creator and approver through the other modules' Contracts (one call
/// each). Out of scope → 404.</summary>
internal sealed class GetTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IBeneficiaryDirectory beneficiaries,
    IKitchenDirectory kitchens, IKitchenSeasonReader seasons, IEmployeeDirectory employees) : IQueryHandler<GetTransactionQuery, TransactionDetail>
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
        string? beneficiary = t.PayeeBeneficiaryId is Guid b ? (await beneficiaries.GetAsync([b], ct)).FirstOrDefault()?.FullNameAr : null;
        string? kitchen = t.KitchenId is Guid k ? (await kitchens.GetAsync([k], ct)).FirstOrDefault()?.NameAr : null;
        string? season = t.SeasonId is Guid se ? (await seasons.GetAsync([se], ct)).FirstOrDefault()?.NameAr : null;
        var people = (await employees.GetAsync([.. new[] { t.CreatedBy, t.ApprovedBy }.OfType<Guid>()], ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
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
            t.PayeeSupplierId, Name(supplierNames, t.PayeeSupplierId), t.PayeeBeneficiaryId, beneficiary, t.PayeeText,
            t.Reference, t.Notes, t.KitchenId, kitchen, t.SeasonId, season,
            t.SponsorshipId, t.SourceReceiptId, t.SourcePurchaseOrderId, t.ProductionOrderId, t.ReconciliationId,
            t.ReversesTransactionId, Name(numbers, t.ReversesTransactionId), t.ReversedByTransactionId, Name(numbers, t.ReversedByTransactionId), t.ReversalReason,
            t.IsSystemGenerated, t.NeedsReview, t.NeedsReviewReason, t.AttachmentPath is not null, t.AttachmentFileName,
            t.CreatedBy, Name(people, t.CreatedBy), t.CreatedAtUtc, t.SubmittedBy, t.SubmittedAtUtc,
            t.ApprovedBy, Name(people, t.ApprovedBy), t.ApprovedAtUtc, t.RejectedBy, t.RejectedAtUtc, t.RejectReason,
            t.CancelledBy, t.CancelledAtUtc, t.CancelReason,
            t.LoanId, loan?.Number, loan?.BorrowerName, t.SettlesEntryId, t.PayrollPostingId));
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
    public static async Task<IReadOnlyList<TransactionSummary>> SummariesAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<FinancialTransaction> page, CancellationToken ct)
    {
        Guid[] accountIds = [.. page.SelectMany(t => new[] { t.AccountId, t.FromAccountId, t.ToAccountId }).OfType<Guid>().Distinct()];
        Guid[] fundIds = [.. page.Select(t => t.FundId).Distinct()];
        Guid[] categoryIds = [.. page.Select(t => t.CategoryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.NameAr, ct);
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext).Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Dictionary<Guid, string> categories = await db.TransactionCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Dictionary<Guid, LoanLink> loans = await LoanLinksAsync(db, fundContext, page.Select(t => t.LoanId), ct);
        static string? Name(Dictionary<Guid, string> map, Guid? id) => id is Guid g && map.TryGetValue(g, out string? n) ? n : null;

        return [.. page.Select(t => new TransactionSummary(
            t.Id, t.Number, t.Type.ToString(), t.Status.ToString(), t.Date, t.Amount,
            t.FundId, Name(funds, t.FundId) ?? string.Empty, t.ToFundId, t.IsInterFund,
            t.AccountId, Name(accounts, t.AccountId), t.FromAccountId, Name(accounts, t.FromAccountId), t.ToAccountId, Name(accounts, t.ToAccountId),
            t.CategoryId, Name(categories, t.CategoryId), t.KitchenId, t.SeasonId, t.SponsorshipId,
            t.IsSystemGenerated, t.NeedsReview, t.ReversesTransactionId, t.ReversedByTransactionId,
            t.CreatedBy, t.CreatedAtUtc, t.ApprovedBy, t.ApprovedAtUtc,
            t.LoanId, Link(loans, t.LoanId)?.Number, Link(loans, t.LoanId)?.BorrowerName, t.SettlesEntryId, t.PayrollPostingId))];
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

/// <summary>R2-FIX-1 (A-1): a document's loan, as the register shows it.</summary>
internal sealed record LoanLink(string Number, string BorrowerName);
