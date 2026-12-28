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
using Finance.Contracts.Parties;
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
/// whether the family still has the device); a sponsorship's goods are the sponsorship's. Two exceptions: a submitted return is a row
/// beside its issue (a cancelled one is left out), and an issue amended after its cancel is a row beside its need, which stays Reversed.
/// A sponsorship's goods amended to another family are that family's distribution: the payment is not on it.</para>
/// <para>Without Members.Health these are absent, and not counted: a need of a sensitive category; the stock issues, amended issues
/// and returns made for one; a lending made for one or whose purpose is marked as health data (<see cref="ILendingDirectory"/> leaves it
/// out itself); a sponsorship payment whose need is hidden, and its goods' issue and return; every sponsorship's goods amended to this family from
/// another, because nothing here says whether the need behind them is a health need.</para>
/// Merged and paged in memory: one family's history is short, and it comes from two modules.
/// </summary>
internal sealed class GetFamilyAidHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses,
    IFamilyIssueReader issues, ILendingDirectory lendings, ISponsorshipMoneyReader sponsorshipMoney)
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
        IReadOnlyList<FamilyIssueRef> issued = currentUser.HasPermission(InventoryPermissions.StockEntries.View) ? await issues.GetAsync(ids, ct) : [];
        HashSet<Guid> lentNeeds = [.. lent.Select(l => l.NeedId).OfType<Guid>()];
        HashSet<Guid> hidden = await HiddenNeedsAsync([.. issued.SelectMany(d => d.NeedIds)], ct);
        List<NeedDto> needs = await new NeedView(db, products, supply, expenses).ReadAsync(
            db.Needs.Where(n => ids.Contains(n.FamilyId)), currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser), ct, NeedView.Caller(currentUser));
        List<Payment> payments = await PaymentsAsync(ids, ct);

        List<FamilyAidItem> rows =
        [
            .. needs.Where(n => !lentNeeds.Contains(n.Id)).Select(Row),
            .. lent.Select(Row),
            .. Distributions(issued.Where(d => !d.NeedIds.Any(hidden.Contains)), payments),
        ];
        if (currentUser.HasPermission(BeneficiariesPermissions.Sponsorships.View))
        {
            rows.AddRange(payments.Where(p => !p.Hidden).Select(p => p.Row));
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
        l.State != "open" ? "Closed" : l.IsOverdue ? "Overdue" : "Open", l.OutcomeAr, WarehouseId: l.WarehouseId);

    /// <summary>Which of these needs <see cref="NeedView.Visible"/> hides from the caller: the health rule only, whichever family the
    /// need is on.</summary>
    private async Task<HashSet<Guid>> HiddenNeedsAsync(Guid[] needIds, CancellationToken ct) =>
        needIds.Length == 0 || currentUser.HasHealth()
            ? []
            : [.. await SensitiveNeeds.NeedIds(db).Where(id => needIds.Contains(id)).ToListAsync(ct)];

    /// <summary>A stock issue the sponsorship engine asked for is its payment's row; a reader without sponsorships sees it as a
    /// distribution, unless its sponsorship need is hidden from them. When the payment is not this household's (the issue was amended to
    /// this family), it is an ordinary distribution, for a caller with Members.Health only: its need can't be checked here.
    /// A cancelled return changed nothing: the family has the goods.</summary>
    private IEnumerable<FamilyAidItem> Distributions(IEnumerable<FamilyIssueRef> issued, List<Payment> payments)
    {
        bool sponsorships = currentUser.HasPermission(BeneficiariesPermissions.Sponsorships.View);
        bool health = currentUser.HasHealth();
        HashSet<Guid> own = [.. payments.Select(p => p.IssueGroup).OfType<Guid>()];
        HashSet<Guid> hidden = [.. payments.Where(p => p.Hidden).Select(p => p.IssueGroup).OfType<Guid>()];
        return issued
            .Where(d => !d.IsReturn || d.Status == "Submitted")
            .Where(d => d.ExternalRefType != SpnDisbursement.IssueRefType
                || (d.ExternalRefId is Guid group && own.Contains(group) ? !sponsorships && !hidden.Contains(group) : health))
            .Select(d => new FamilyAidItem(
                FamilyAidKinds.Distribution, d.Id, d.Id, d.Number, string.Join("، ", d.ItemNamesAr), d.PostingDate,
                d.IsReturn ? "Returned" : d.Status, WarehouseId: d.WarehouseId));
    }

    /// <summary>The disbursement lines whose order was executed, a cash one only once its money is posted: dated by their confirmation, else by the execution.</summary>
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
                o.Kind,
                n.TitleAr,
            }).ToListAsync(ct);
        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states = await SpnFinanceStates.ReadAsync(
            sponsorshipMoney, lines.Where(l => l.Kind == OrderKind.Cash).Select(l => l.OrderId), ct);
        lines.RemoveAll(l => l.Kind == OrderKind.Cash && !SpnFinanceStates.IsPaid(states, l.OrderId));
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, lines.Select(l => l.NeedId), ct);
        return [.. lines.Select(l => new Payment(
            new FamilyAidItem(
                FamilyAidKinds.Sponsorship, l.Id, l.SponsorshipId, l.Number, l.TitleAr,
                (l.ConfirmedAtUtc ?? l.ExecutedAtUtc) is DateTime at
                    ? OrganizationCalendar.ToLocalDate(DateTime.SpecifyKind(at, DateTimeKind.Utc))
                    : l.DueDate,
                l.Delivery.ToString(), DueDate: l.DueDate),
            l.WarehouseId is Guid w ? SpnDisbursement.IssueGroup(l.OrderId, l.FamilyId, null, l.BeneficiaryId, w) : null,
            hidden.Contains(l.NeedId)))];
    }

    /// <summary><see cref="Hidden"/>: its need is hidden from the caller, so <see cref="Row"/> is never sent; it only hides its goods' issue.</summary>
    private sealed record Payment(FamilyAidItem Row, Guid? IssueGroup, bool Hidden);
}
