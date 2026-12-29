using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts.Documents;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Documents;

internal sealed class GetFamilyIssuesValidator : AbstractValidator<GetFamilyIssuesQuery>
{
    public GetFamilyIssuesValidator()
    {
        RuleFor(q => q.FamilyId).NotEmpty();
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>
/// INV3-W AF-4 (WC2): a family's issue history - its submitted and cancelled stock issues to the family and the returns of
/// them, newest first. Deliberately unscoped by warehouse, the INV2 <c>GetFamilyIssueHistory</c> exemption ported: a family's
/// history spans every warehouse that ever served it and stays readable when the family is inactive (BR-INV-016). Drafts are
/// left out. Quantity and value are the document's own non-reversal ledger rows (an issue negative, a return positive).
/// </summary>
#pragma warning disable AMS0002 // org-wide by design (see the class doc comment), the INV2 GetFamilyIssueHistoryHandler's own exemption
internal sealed class GetFamilyIssuesHandler(InventoryDbContext db, ICurrentUser user) : IQueryHandler<GetFamilyIssuesQuery, IReadOnlyList<FamilyIssueItem>>
{
    public async Task<Result<IReadOnlyList<FamilyIssueItem>>> HandleAsync(GetFamilyIssuesQuery query, CancellationToken ct = default)
    {
        bool prices = StockPrices.Shown(user);
        PagedList<FamilyIssueItem> items = await db.StockDocuments.AsNoTracking()
            .Where(d => d.IsActive && d.DocType == DocType.StockIssue && d.FamilyId == query.FamilyId && d.Status != DocStatus.Draft
                && (d.IsReturn || d.IssueTo == IssueTo.Family))
            .OrderByDescending(d => d.PostingDate).ThenByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Id)
            .Select(d => new FamilyIssueItem(
                d.Id, d.Number, d.Status.ToString(), d.PostingDate, d.IsReturn, d.IsReturn ? d.TargetWarehouseId : d.SourceWarehouseId,
                d.BeneficiaryId,
                db.StockDocumentItems.Count(l => l.DocumentId == d.Id),
                db.StockLedgerEntries.Where(e => e.VoucherId == d.Id && e.VoucherType == VoucherType.StockIssue && !e.IsReversal).Sum(e => (decimal?)e.ActualQty) ?? 0,
                prices
                    ? db.StockLedgerEntries.Where(e => e.VoucherId == d.Id && e.VoucherType == VoucherType.StockIssue && !e.IsReversal).Sum(e => (decimal?)e.StockValueDifference) ?? 0
                    : (decimal?)null,
                db.Attachments.Any(a => a.OwnerType == AttachmentOwnerType.StockDocument && a.OwnerId == d.Id && a.Kind == AttachmentKind.Proof && a.IsActive),
                d.Notes, d.CreatedByEmployeeId, d.SubmittedAtUtc))
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        return Result.Success<IReadOnlyList<FamilyIssueItem>>(items);
    }
}
#pragma warning restore AMS0002
