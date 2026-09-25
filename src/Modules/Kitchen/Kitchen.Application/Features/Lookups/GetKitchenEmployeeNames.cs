using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Contracts.Lookups;
using SharedKernel;

namespace Kitchen.Application.Features.Lookups;

/// <summary>Matches this repo's existing FluentValidation precedent for a plain, unlocalized
/// rejection message - no resx entry, the <c>ValidationDecorator</c> turns a failure into a 400
/// automatically.</summary>
internal sealed class GetKitchenEmployeeNamesValidator : AbstractValidator<GetKitchenEmployeeNamesQuery>
{
    public GetKitchenEmployeeNamesValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids.Count <= 200).WithMessage("Ids must not contain more than 200 entries.");
}

/// <summary>Kitchen.Kitchens.View - resolves a Kitchen document actor's name by id. No
/// <see cref="EmployeeLookupItem.IsActive"/> filter: <see cref="IEmployeeDirectory.GetAsync"/> never
/// filters on active status, so a former employee's name still resolves on an old document.</summary>
internal sealed class GetKitchenEmployeeNamesHandler(IEmployeeDirectory employeeDirectory)
    : IQueryHandler<GetKitchenEmployeeNamesQuery, IReadOnlyList<EmployeeLookupItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeLookupItem>>> HandleAsync(GetKitchenEmployeeNamesQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<EmployeeDirectoryRef> employees = await employeeDirectory.GetAsync(query.Ids, ct);

        List<EmployeeLookupItem> items = [.. employees.Select(e => new EmployeeLookupItem(e.Id, e.EmployeeNumber, e.FullNameAr, e.IsActive))];

        return Result.Success<IReadOnlyList<EmployeeLookupItem>>(items);
    }
}
