using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>Inventory.Beneficiaries.View. <c>GET /api/families/{id}/needs?beneficiaryId&amp;status</c>: the family's
/// needs (the family tab - the same rows as the dashboard, D20).</summary>
internal sealed class GetFamilyNeedsHandler(BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply)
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

        return await new NeedView(db, products, supply).ReadAsync(needs, currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser), ct);
    }
}

/// <summary>Inventory.Beneficiaries.View. <c>GET /api/needs/{id}</c>: one need and its documents; 404 for a sensitive need
/// without Members.Health. The stock card and the made-document list join in N2/N3.</summary>
internal sealed class GetNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply)
    : IQueryHandler<GetNeedQuery, NeedDetailDto>
{
    public async Task<Result<NeedDetailDto>> HandleAsync(GetNeedQuery query, CancellationToken ct = default)
    {
        List<NeedDto> rows = await new NeedView(db, products, supply).ReadAsync(
            db.Needs.Where(n => n.Id == query.NeedId), currentUser.HasHealth(), NeedView.CanSeeMoney(currentUser), ct);
        if (rows.Count == 0)
        {
            return CaseDataErrors.NeedNotFound;
        }

        ILookup<Guid, NeedDocumentDto> documents = await NeedDocumentRead.ForNeedsAsync(db, [query.NeedId], ct);
        return new NeedDetailDto(rows[0], [.. documents[query.NeedId]]);
    }
}
