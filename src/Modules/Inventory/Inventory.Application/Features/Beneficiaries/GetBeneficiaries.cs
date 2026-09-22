using BuildingBlocks.Messaging;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class GetBeneficiariesHandler(InventoryDbContext db) : IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiarySummary>>
{
    public async Task<Result<IReadOnlyList<BeneficiarySummary>>> HandleAsync(GetBeneficiariesQuery query, CancellationToken ct = default)
    {
        IQueryable<Beneficiary> beneficiaries = db.Beneficiaries;
        if (!query.IncludeInactive)
        {
            beneficiaries = beneficiaries.Where(b => b.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            string search = $"%{query.SearchText}%";
            beneficiaries = beneficiaries.Where(b =>
                EF.Functions.ILike(b.FullNameAr, search)
                || b.FullNameEn != null && EF.Functions.ILike(b.FullNameEn, search)
                || EF.Functions.ILike(b.BeneficiaryNumber, search)
                || b.NationalId != null && EF.Functions.ILike(b.NationalId, search));
        }

        List<BeneficiarySummary> summaries = await beneficiaries
            .OrderBy(b => b.BeneficiaryNumber)
            .Select(b => new BeneficiarySummary(
                b.Id, b.BeneficiaryNumber, b.FullNameAr, b.FullNameEn, b.NationalId, b.DateOfBirth, b.Phone,
                b.SocialStatusId, b.CaseTypeId, b.HouseholdSize, b.Address, b.Notes, b.IsActive, b.RegisteredOn))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<BeneficiarySummary>>(summaries);
    }
}

internal sealed class GetBeneficiaryHandler(InventoryDbContext db) : IQueryHandler<GetBeneficiaryQuery, BeneficiarySummary>
{
    public async Task<Result<BeneficiarySummary>> HandleAsync(GetBeneficiaryQuery query, CancellationToken ct = default)
    {
        BeneficiarySummary? summary = await db.Beneficiaries
            .Where(b => b.Id == query.Id)
            .Select(b => new BeneficiarySummary(
                b.Id, b.BeneficiaryNumber, b.FullNameAr, b.FullNameEn, b.NationalId, b.DateOfBirth, b.Phone,
                b.SocialStatusId, b.CaseTypeId, b.HouseholdSize, b.Address, b.Notes, b.IsActive, b.RegisteredOn))
            .FirstOrDefaultAsync(ct);

        return summary is null
            ? Result.Failure<BeneficiarySummary>(BeneficiaryErrors.NotFound)
            : Result.Success(summary);
    }
}
