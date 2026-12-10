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
            p.NeedsReviewReason?.Contains(LoanCollectionRules.ReviewReason, StringComparison.Ordinal) == true ? "AmountDiffers" : "Ok",
            p.Status.ToString(), p.NeedsReview, p.ReversedByTransactionId is not null))];
        return Result.Success(new LoanCollectionPage(items, total, query.Page, query.PageSize));
    }
}
