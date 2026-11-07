using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts.StockEntries;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

internal sealed class GetFamilyIssueHistoryValidator : AbstractValidator<GetFamilyIssueHistoryQuery>
{
    public GetFamilyIssueHistoryValidator()
    {
        RuleFor(q => q.FamilyId).NotEmpty();
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>INV2-S5 review R-1 (P4): the old FR-DST-011 distribution history, ported to stock entries - a family's
/// submitted and cancelled Family issues, newest number first. Deliberately unscoped by warehouse: a family's history spans
/// every warehouse that ever served it, readable even when the family is inactive (BR-INV-016). Drafts are left out.</summary>
#pragma warning disable AMS0002 // org-wide by design (see the class doc comment), the old GetBeneficiaryDistributionHistoryHandler's own exemption
internal sealed class GetFamilyIssueHistoryHandler(InventoryDbContext db)
    : IQueryHandler<GetFamilyIssueHistoryQuery, IReadOnlyList<FamilyIssueHistoryItem>>
{
    public async Task<Result<IReadOnlyList<FamilyIssueHistoryItem>>> HandleAsync(GetFamilyIssueHistoryQuery query, CancellationToken ct = default)
    {
        PagedList<FamilyIssueHistoryItem> items = await db.StockEntries
            .Where(e => e.IsActive && e.FamilyId == query.FamilyId && e.Purpose == StockEntryPurpose.Family && e.Status != StockEntryStatus.Draft)
            .OrderByDescending(e => e.Number).ThenBy(e => e.Id)
            .Select(e => new FamilyIssueHistoryItem(
                e.Id, e.Number, e.FamilyId!.Value, e.SourceWarehouseId, e.PostingDate, e.Status.ToString(), e.CreatedByEmployeeId,
                db.Attachments.Any(a => a.OwnerType == AttachmentOwnerType.StockEntry && a.OwnerId == e.Id && a.Kind == AttachmentKind.Proof && a.IsActive),
                e.Notes, e.StockSource == null ? null : e.StockSource.ToString(), e.StockSourceSupplierId))
            .ToPagedListAsync(query.Page, query.PageSize, ct);

        return Result.Success<IReadOnlyList<FamilyIssueHistoryItem>>(items);
    }
}
#pragma warning restore AMS0002
