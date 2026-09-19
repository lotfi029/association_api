using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

/// <summary>Settings.View. No validator - a parameterless query.</summary>
internal sealed class GetContractTypesHandler(HrDbContext db)
    : IQueryHandler<GetContractTypesQuery, IReadOnlyList<ContractTypeSummary>>
{
    public async Task<Result<IReadOnlyList<ContractTypeSummary>>> HandleAsync(GetContractTypesQuery query, CancellationToken ct = default)
    {
        List<ContractTypeSummary> contractTypes = await db.ContractTypes
            .OrderBy(c => c.NameAr)
            .Select(c => new ContractTypeSummary(c.Id, c.NameAr, c.NameEn, c.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ContractTypeSummary>>(contractTypes);
    }
}

internal sealed class GetContractTypeValidator : AbstractValidator<GetContractTypeQuery>
{
    public GetContractTypeValidator() => RuleFor(q => q.Id).GreaterThan(0);
}

/// <summary>Settings.View.</summary>
internal sealed class GetContractTypeHandler(HrDbContext db) : IQueryHandler<GetContractTypeQuery, ContractTypeSummary>
{
    public async Task<Result<ContractTypeSummary>> HandleAsync(GetContractTypeQuery query, CancellationToken ct = default)
    {
        ContractTypeSummary? contractType = await db.ContractTypes
            .Where(c => c.Id == query.Id)
            .Select(c => new ContractTypeSummary(c.Id, c.NameAr, c.NameEn, c.IsActive))
            .FirstOrDefaultAsync(ct);

        return contractType is null
            ? Result.Failure<ContractTypeSummary>(LookupErrors.ContractTypeNotFound)
            : Result.Success(contractType);
    }
}
