using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Needs;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>Inventory.Beneficiaries.View. <c>GET /api/families/{id}/needs?beneficiaryId&amp;status</c>: the family's
/// needs (the family tab - the same rows as the dashboard, D20).</summary>
internal sealed class GetFamilyNeedsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses)
    : IQueryHandler<GetFamilyNeedsQuery, IReadOnlyList<NeedDto>>
{
    public async Task<Result<IReadOnlyList<NeedDto>>> HandleAsync(GetFamilyNeedsQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return FamilyErrors.NotFound;
        }

        IQueryable<Need> needs = db.Needs.Where(n => n.FamilyId == query.FamilyId);
        if (query.BeneficiaryId is Guid person)
        {
            needs = needs.Where(n => n.BeneficiaryId == person);
        }

        if (query.Status is not null)
        {
            if (!EnumInput.TryParseDefined(query.Status, out NeedStatus status))
            {
                return CaseDataErrors.EnumInvalid;
            }

            needs = needs.Where(n => n.Status == status);
        }

        return await new NeedView(db, products, supply, expenses).ReadAsync(needs, currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser), ct, NeedView.Caller(currentUser));
    }
}

/// <summary>Inventory.Beneficiaries.View, or Needs.ViewMoney (a money need, without its attachments). <c>GET /api/needs/{id}</c>: one need, its attachments, the stock card of a Draft
/// inventory need (free per warehouse, D7) and every document made from it (Inventory + Finance, N4); 404 for a sensitive
/// need without Members.Health.</summary>
internal sealed class GetNeedHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses)
    : IQueryHandler<GetNeedQuery, NeedDetailDto>
{
    public async Task<Result<NeedDetailDto>> HandleAsync(GetNeedQuery query, CancellationToken ct = default)
    {
        List<NeedDto> rows = await new NeedView(db, products, supply, expenses).ReadAsync(
            NeedView.Readable(db.Needs.Where(n => n.Id == query.NeedId), currentUser), currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser), ct,
            NeedView.Caller(currentUser));
        if (rows.Count == 0)
        {
            return CaseDataErrors.NeedNotFound;
        }

        NeedDto need = rows[0];
        ILookup<Guid, NeedDocumentDto> documents = await NeedDocumentRead.ForNeedsAsync(db, [query.NeedId], ct);
        NeedStockCard? stock = null;
        if (need is { Status: NeedStatusNames.Draft, ItemId: Guid item } && need.Kind != NeedKindNames.Finance)
        {
            NeedItemSupply? s = (await supply.GetItemsAsync([item], ct)).FirstOrDefault();
            stock = s is null
                ? new NeedStockCard(0, 0, [], [])
                : new NeedStockCard(s.FreeQty, s.FreeUnits, [.. s.Warehouses.Select(w => new NeedStockWarehouse(w.WarehouseId, w.WarehouseNameAr, w.FreeQty, w.FreeUnits))], s.OpenOrderNumbers);
        }

        List<NeedMadeDocument> made = need.Kind == NeedKindNames.Finance
            ? [.. (await expenses.GetAsync([query.NeedId], ct)).Select(e => new NeedMadeDocument("Finance", NeedDocTypes.Expense, e.ExpenseId, e.Number, e.State))]
            : [.. (await supply.GetDocumentsAsync([query.NeedId], ct)).Select(d => new NeedMadeDocument("Inventory", d.DocType, d.DocId, d.Number, d.Status))];
        return new NeedDetailDto(need, NeedView.MoneyOnly(currentUser) ? [] : [.. documents[query.NeedId]], stock, made);
    }
}
