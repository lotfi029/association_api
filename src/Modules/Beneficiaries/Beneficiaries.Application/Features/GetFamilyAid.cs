using Beneficiaries.Application.Features.Needs;
using Beneficiaries.Application.Features.Spn;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Contracts.Needs;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class GetFamilyAidValidator : AbstractValidator<GetFamilyAidQuery>
{
    public GetFamilyAidValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>
/// Inventory.Beneficiaries.View. The family file's «المساعدات», every kind in one list, newest first. Each kind keeps the permission of
/// its own tab: sponsorships need Sponsorships.View, stock issues Inventory.StockEntries.View.
/// <para>One gift is one row. A stock issue made for a need is the need's row; a lending made for a need is the lending's (it says
/// whether the family still has the device); a sponsorship's goods are the sponsorship's.</para>
/// <para>Without Members.Health a sensitive need is absent, and so are the documents that would name it.</para>
/// Merged and paged in memory: one family's history is short, and it comes from two modules.
/// </summary>
internal sealed class GetFamilyAidHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses,
    IFamilyIssueReader issues, ILendingDirectory lendings)
    : IQueryHandler<GetFamilyAidQuery, IReadOnlyList<FamilyAidItem>>
{
    public async Task<Result<IReadOnlyList<FamilyAidItem>>> HandleAsync(GetFamilyAidQuery query, CancellationToken ct = default)
    {
        if (await FamilyHousehold.IdsAsync(db, query.FamilyId, ct) is not { } household)
        {
            return FamilyErrors.NotFound;
        }

        Guid[] ids = [.. household];
        (IReadOnlyList<FamilyLendingItem> lent, _) = await lendings.GetFamilyItemsAsync(ids, null, "all", null, null, null, null, ct);
        HashSet<Guid> lendingIds = [.. lent.Select(l => l.LendingId)];
        List<NeedDto> needs = await new NeedView(db, products, supply, expenses).ReadAsync(
            db.Needs.Where(n => ids.Contains(n.FamilyId)), currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser), ct, NeedView.Caller(currentUser));
        List<Payment> payments = await PaymentsAsync(ids, ct);

        List<FamilyAidItem> rows =
        [
            .. needs.Where(n => n.CompletedByDocType != NeedDocTypes.Lending || !lendingIds.Contains(n.CompletedByDocId ?? Guid.Empty)).Select(Row),
            .. lent.Select(Row),
            .. await DistributionsAsync(ids, payments, ct),
        ];
        if (currentUser.HasPermission(BeneficiariesPermissions.Sponsorships.View))
        {
            rows.AddRange(payments.Select(p => p.Row));
        }

        IReadOnlyList<FamilyAidItem> ordered = [.. rows
            .OrderByDescending(r => r.On).ThenBy(r => r.Kind, StringComparer.Ordinal).ThenByDescending(r => r.Number, StringComparer.Ordinal).ThenBy(r => r.Id)];
        return ordered.ToPagedList(query.Page, query.PageSize);
    }

    private static FamilyAidItem Row(NeedDto n) => new(
        FamilyAidKinds.Need, n.Id, n.Id, n.Number, n.Kind == NeedKindNames.Finance ? n.CategoryAr : n.ItemNameAr ?? n.CategoryAr, n.StatusDate, n.Status,
        Need: n);

    private static FamilyAidItem Row(FamilyLendingItem l) => new(
        FamilyAidKinds.Lending, l.LendingItemId, l.LendingId, l.LendingNumber, l.ProductNameAr, l.LentOn,
        l.State != "open" ? "Closed" : l.IsOverdue ? "Overdue" : "Open", l.OutcomeAr);

    /// <summary>A stock issue the sponsorship engine asked for is its payment's row; a reader without sponsorships sees it as a
    /// distribution, unless its sponsorship need is hidden from them.</summary>
    private async Task<IEnumerable<FamilyAidItem>> DistributionsAsync(Guid[] ids, List<Payment> payments, CancellationToken ct)
    {
        if (!currentUser.HasPermission(InventoryPermissions.StockEntries.View))
        {
            return [];
        }

        bool sponsorships = currentUser.HasPermission(BeneficiariesPermissions.Sponsorships.View);
        HashSet<Guid> hidden = [.. payments.Where(p => p.Hidden).Select(p => p.IssueGroup).OfType<Guid>()];
        return (await issues.GetAsync(ids, ct))
            .Where(d => d.ExternalRefType != SpnDisbursement.IssueRefType || !sponsorships && !hidden.Contains(d.ExternalRefId ?? Guid.Empty))
            .Select(d => new FamilyAidItem(
                FamilyAidKinds.Distribution, d.Id, d.Id, d.Number, string.Join("، ", d.ItemNamesAr), d.PostingDate,
                d.IsReturn && d.Status == "Submitted" ? "Returned" : d.Status, WarehouseId: d.WarehouseId));
    }

    /// <summary>The disbursement lines whose order was executed: dated by their confirmation, else by the execution.</summary>
    private async Task<List<Payment>> PaymentsAsync(Guid[] ids, CancellationToken ct)
    {
        var lines = await (
            from l in db.OrderLines.AsNoTracking()
            join o in db.DisbursementOrders on l.OrderId equals o.Id
            join n in db.SponsorNeeds on l.NeedId equals n.Id
            where l.FamilyId != null && ids.Contains(l.FamilyId.Value) && (o.Status == OrderStatus.Executed || o.Status == OrderStatus.Completed)
            select new
            {
                l.Id,
                l.OrderId,
                l.NeedId,
                l.SponsorshipId,
                l.FamilyId,
                l.BeneficiaryId,
                l.WarehouseId,
                l.DueDate,
                l.Delivery,
                l.ConfirmedAtUtc,
                o.ExecutedAtUtc,
                o.Number,
                n.TitleAr,
            }).ToListAsync(ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, lines.Select(l => l.NeedId), ct);
        return [.. lines.Select(l => new Payment(
            new FamilyAidItem(
                FamilyAidKinds.Sponsorship, l.Id, l.SponsorshipId, l.Number, hidden.Contains(l.NeedId) ? SpnReads.HiddenTitle : l.TitleAr,
                (l.ConfirmedAtUtc ?? l.ExecutedAtUtc) is DateTime at
                    ? OrganizationCalendar.ToLocalDate(DateTime.SpecifyKind(at, DateTimeKind.Utc))
                    : l.DueDate,
                l.Delivery.ToString(), DueDate: l.DueDate),
            l.WarehouseId is Guid w ? SpnDisbursement.IssueGroup(l.OrderId, l.FamilyId, null, l.BeneficiaryId, w) : null,
            hidden.Contains(l.NeedId)))];
    }

    private sealed record Payment(FamilyAidItem Row, Guid? IssueGroup, bool Hidden);
}
