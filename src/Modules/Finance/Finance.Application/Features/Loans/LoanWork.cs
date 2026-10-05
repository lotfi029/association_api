using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Loans;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

/// <summary>
/// R2-FIX-1 (A-2) «تنتظر اعتمادك»: the loan work waiting for the caller, in one read, fund-scoped. Each section is loaded
/// only when the caller holds its permission (payouts and collections: Transactions.Approve; the review list and the
/// concurrent loans: Loans.Approve; the write-offs: Entries.Approve) - null otherwise. Own items are shown, with
/// <c>CanApprove</c> false where the maker-checker rule applies (the transaction and concurrent-loan setting
/// <c>Finance.RequireDifferentApprover</c>; a loan write-off always). A fixed number of queries whatever the row count.
/// </summary>
internal sealed class GetLoanPendingWorkHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser)
    : IQueryHandler<GetLoanPendingWorkQuery, LoanPendingWork>
{
    public async Task<Result<LoanPendingWork>> HandleAsync(GetLoanPendingWorkQuery query, CancellationToken ct = default)
    {
        var caller = Guid.Parse(currentUser.UserId!);
        bool strict = await FinanceSettingsReader.GetBoolAsync(db, FinanceSettingKeys.RequireDifferentApprover, false, ct);
        bool documents = currentUser.HasPermission(FinancePermissions.Transactions.Approve);
        bool loans = currentUser.HasPermission(FinancePermissions.Loans.Approve);
        bool entries = currentUser.HasPermission(FinancePermissions.Entries.Approve);

        List<PendingLoanPayout>? payouts = null;
        List<PendingLoanCollection>? collections = null;
        if (documents)
        {
            var pending = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                .Where(t => t.LoanId != null && t.Status == TransactionStatus.PendingApproval
                    && (t.Type == TransactionType.Expense || t.Type == TransactionType.Income))
                .Join(db.Loans.ApplyFundScope(fundContext), t => t.LoanId, l => l.Id, (t, l) => new { t, l })
                .Join(db.Borrowers, x => x.l.BorrowerId, b => b.Id, (x, b) => new { x.t, x.l, Borrower = b.FullName })
                .OrderBy(x => x.t.CreatedAtUtc).ThenBy(x => x.t.Number)
                .ToListAsync(ct);
            bool Own(FinancialTransaction t) => strict && (t.CreatedBy ?? t.SubmittedBy) == caller;

            payouts = [.. pending.Where(x => x.t.Type == TransactionType.Expense).Select(x => new PendingLoanPayout(
                x.t.Id, x.t.Number, x.t.Date, x.l.Id, x.l.Number, x.Borrower, x.t.Amount, x.l.InstallmentCount, x.l.InstallmentAmount, !Own(x.t)))];

            // S1: each loan's pending collections are walked in creation order over its schedule, as if approved in turn.
            var incoming = pending.Where(x => x.t.Type == TransactionType.Income).ToList();
            Guid[] loanIds = [.. incoming.Select(x => x.l.Id).Distinct()];
            ILookup<Guid, LoanScheduleRow> schedules = (await db.LoanInstallments.AsNoTracking().ApplyFundScope(db, fundContext)
                    .Where(i => loanIds.Contains(i.LoanId))
                    .Select(i => new { i.LoanId, i.SeqNo, i.DueDate, i.Amount, i.PaidAmount })
                    .ToListAsync(ct))
                .ToLookup(i => i.LoanId, i => new LoanScheduleRow(i.SeqNo, i.DueDate, i.Amount, i.PaidAmount));
            collections = [];
            foreach (var group in incoming.GroupBy(x => x.l.Id))
            {
                List<LoanScheduleRow> rows = [.. schedules[group.Key].OrderBy(r => r.SeqNo)];
                Loan loan = group.First().l;
                decimal remaining = loan.Remaining;
                int count = group.Count();
                foreach (var x in group)
                {
                    CoverageResult coverage = LoanMath.Coverage(rows, Math.Min(x.t.Amount, remaining), remaining);
                    collections.Add(new PendingLoanCollection(
                        x.t.Id, x.t.Number, x.t.Date, loan.Id, loan.Number, x.Borrower, x.t.Amount, loan.InstallmentAmount,
                        [.. coverage.Lines.Select(l => new CoverageLineItem(l.SeqNo, l.Applied, l.Completes, l.PaidBefore))],
                        LoanMath.CoverageSentence(coverage.Lines), x.t.NeedsReview, count - 1, !Own(x.t)));
                    rows = [.. rows.Select(r => coverage.Lines.FirstOrDefault(l => l.SeqNo == r.SeqNo) is CoverageLine l
                        ? r with { PaidAmount = r.PaidAmount + l.Applied }
                        : r)];
                    remaining = coverage.RemainingAfter;
                }
            }

            collections = [.. collections.OrderBy(c => incoming.FindIndex(x => x.t.Id == c.TransactionId))];
        }

        List<ReviewPendingCollection>? reviewed = null;
        List<PendingConcurrentLoan>? concurrent = null;
        if (loans)
        {
            reviewed = [.. (await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                    .Where(t => t.LoanId != null && t.Type == TransactionType.Income && t.Status == TransactionStatus.Approved
                        && t.ReversedByTransactionId == null && t.NeedsReview)
                    .Join(db.Loans.ApplyFundScope(fundContext), t => t.LoanId, l => l.Id, (t, l) => new { t, l })
                    .Join(db.Borrowers, x => x.l.BorrowerId, b => b.Id, (x, b) => new { x.t, x.l, Borrower = b.FullName })
                    .OrderBy(x => x.t.Date).ThenBy(x => x.t.Number)
                    .ToListAsync(ct))
                .Select(x => new ReviewPendingCollection(
                    x.t.Id, x.t.Number, x.t.Date, x.l.Id, x.l.Number, x.Borrower, x.t.Amount, x.l.InstallmentAmount, x.t.NeedsReviewReason, true))];

            var awaiting = await db.Loans.AsNoTracking().ApplyFundScope(fundContext)
                .Where(l => l.Status == LoanStatus.AwaitingApproval)
                .Join(db.Borrowers, l => l.BorrowerId, b => b.Id, (l, b) => new { l, Borrower = b.FullName })
                .Join(db.LoanProducts, x => x.l.ProductId, p => p.Id, (x, p) => new { x.l, x.Borrower, Product = p.NameAr })
                .OrderBy(x => x.l.Number)
                .ToListAsync(ct);
            Guid[] borrowers = [.. awaiting.Select(x => x.l.BorrowerId).Distinct()];
            ILookup<Guid, Loan> others = (await db.Loans.AsNoTracking().ApplyFundScope(fundContext)
                    .Where(l => borrowers.Contains(l.BorrowerId) && l.Status != LoanStatus.Cancelled)
                    .OrderBy(l => l.Number)
                    .ToListAsync(ct))
                .ToLookup(l => l.BorrowerId);
            concurrent = [.. awaiting.Select(x => new PendingConcurrentLoan(
                x.l.Id, x.l.Number, x.l.BorrowerId, x.Borrower, x.Product, x.l.Amount, x.l.NetDue, x.l.RegistrationDate, x.l.IsOpeningBalance,
                [.. others[x.l.BorrowerId].Where(o => o.Id != x.l.Id).Select(o => new BorrowerOtherLoan(o.Id, o.Number, o.Status.ToString(), o.NetDue, o.Remaining))],
                !(strict && x.l.CreatedBy == caller)))];
        }

        List<PendingLoanWriteOff>? writeOffs = null;
        if (entries)
        {
            writeOffs = [.. (await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
                    .Where(e => e.LoanId != null && e.Template == EntryTemplate.Forgive && e.ReversalOfId == null && e.Status == EntryStatus.Pending)
                    .Join(db.Loans.ApplyFundScope(fundContext), e => e.LoanId, l => l.Id, (e, l) => new { e, l })
                    .Join(db.Borrowers, x => x.l.BorrowerId, b => b.Id, (x, b) => new { x.e, x.l, Borrower = b.FullName })
                    .OrderBy(x => x.e.Date).ThenBy(x => x.e.Number)
                    .ToListAsync(ct))
                .Select(x => new PendingLoanWriteOff(
                    x.e.Id, x.e.Number, x.e.Date, x.l.Id, x.l.Number, x.Borrower, x.e.Amount, x.l.Remaining,
                    x.l.Status != LoanStatus.Active || x.l.Remaining != x.e.Amount, (x.e.CreatedBy ?? x.e.SubmittedBy) != caller))];
        }

        int total = (payouts?.Count(p => p.CanApprove) ?? 0) + (collections?.Count(c => c.CanApprove) ?? 0) + (reviewed?.Count ?? 0)
            + (concurrent?.Count(c => c.CanApprove) ?? 0) + (writeOffs?.Count(w => w.CanApprove) ?? 0);
        return Result.Success(new LoanPendingWork(payouts, collections, reviewed, concurrent, writeOffs, total));
    }
}

internal sealed class GetLoanCollectionsValidator : AbstractValidator<GetLoanCollectionsQuery>
{
    public GetLoanCollectionsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out TransactionStatus _)).WithMessage("حالة الحركة غير معروفة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
    }
}

/// <summary>
/// Finance.Loans.View. R2-FIX-1 (A-3) «التحصيلات»: the loan collections register - every Income with a LoanId in the
/// caller's funds, newest first, paged, with the borrower, the village, the installment its live allocations cover now
/// (after any re-pack), the scheduled installment and the sheet's check. Four queries whatever the page size.
/// </summary>
internal sealed class GetLoanCollectionsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetLoanCollectionsQuery, LoanCollectionPage>
{
    public async Task<Result<LoanCollectionPage>> HandleAsync(GetLoanCollectionsQuery query, CancellationToken ct = default)
    {
        TransactionStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransactionStatus st) ? st : null;
        string? pattern = LikePattern.Contains(query.Search);
        var rows = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId != null && t.Type == TransactionType.Income)
            .Where(t => query.From == null || t.Date >= query.From)
            .Where(t => query.To == null || t.Date <= query.To)
            .Where(t => status == null || t.Status == status)
            .Where(t => query.NeedsReview == null || t.NeedsReview == query.NeedsReview)
            .Join(db.Loans.ApplyFundScope(fundContext), t => t.LoanId, l => l.Id, (t, l) => new { t, l })
            .Join(db.Borrowers, x => x.l.BorrowerId, b => b.Id, (x, b) => new { x.t, x.l, b })
            .Where(x => query.CenterId == null || x.b.CenterId == query.CenterId)
            .Where(x => query.VillageId == null || x.b.VillageId == query.VillageId)
            .Where(x => pattern == null
                || EF.Functions.ILike(x.b.FullName, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(x.b.NationalId, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(x.l.Number, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(x.t.Number, pattern, LikePattern.EscapeChar));

        int total = await rows.CountAsync(ct);
        var page = await rows
            .OrderByDescending(x => x.t.Date).ThenByDescending(x => x.t.Number)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Join(db.LoanVillages, x => x.b.VillageId, v => v.Id, (x, v) => new
            {
                x.t.Id,
                x.t.Number,
                x.t.Date,
                x.t.Amount,
                x.t.Status,
                x.t.NeedsReview,
                x.t.NeedsReviewReason,
                x.t.ReversedByTransactionId,
                LoanId = x.l.Id,
                LoanNumber = x.l.Number,
                x.l.InstallmentAmount,
                BorrowerId = x.b.Id,
                x.b.FullName,
                x.b.NationalId,
                x.b.VillageId,
                Village = v.NameAr,
            })
            .ToListAsync(ct);

        Guid[] ids = [.. page.Select(p => p.Id)];
        var installmentNo = (await db.LoanAllocations.AsNoTracking().ApplyFundScope(db, fundContext)
                .Where(a => a.TransactionId != null && ids.Contains(a.TransactionId.Value) && !a.IsReversed)
                .Join(db.LoanInstallments, a => a.InstallmentId, i => i.Id, (a, i) => new { TransactionId = a.TransactionId!.Value, i.SeqNo })
                .ToListAsync(ct))
            .GroupBy(a => a.TransactionId).ToDictionary(g => g.Key, g => g.Min(a => a.SeqNo));

        List<LoanCollectionRow> items = [.. page.Select(p => new LoanCollectionRow(
            p.Id, p.Number, p.Date, p.LoanId, p.LoanNumber, p.BorrowerId, p.FullName, p.NationalId, p.VillageId, p.Village,
            installmentNo.TryGetValue(p.Id, out int no) ? no : null, p.Amount, p.InstallmentAmount,
            p.NeedsReviewReason?.Contains(LoanCollectionRules.ReviewReason, StringComparison.Ordinal) == true ? "DiffersFromInstallment" : "Match",
            p.Status.ToString(), p.NeedsReview, p.ReversedByTransactionId is not null))];
        return Result.Success(new LoanCollectionPage(items, total, query.Page, query.PageSize));
    }
}
