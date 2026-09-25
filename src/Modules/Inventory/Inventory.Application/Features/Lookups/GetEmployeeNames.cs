using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts.Lookups;
using SharedKernel;

namespace Inventory.Application.Features.Lookups;

/// <summary>Matches this repo's existing FluentValidation precedent for a plain, unlocalized
/// rejection message (e.g. "'Status' must be a valid ... status.") - no resx entry, the
/// <c>ValidationDecorator</c> turns a failure into a 400 automatically.</summary>
internal sealed class GetEmployeeNamesValidator : AbstractValidator<GetEmployeeNamesQuery>
{
    public GetEmployeeNamesValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids.Count <= 200).WithMessage("Ids must not contain more than 200 entries.");
}

/// <summary>Inventory.Warehouses.View - resolves a document actor's name by id (received/issued
/// by, ...). No <see cref="EmployeeLookupItem.IsActive"/> filter: <see cref="IEmployeeDirectory.GetAsync"/>
/// never filters on active status, so a former employee's name still resolves on an old
/// document.</summary>
internal sealed class GetEmployeeNamesHandler(IEmployeeDirectory employeeDirectory)
    : IQueryHandler<GetEmployeeNamesQuery, IReadOnlyList<EmployeeLookupItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeLookupItem>>> HandleAsync(GetEmployeeNamesQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<EmployeeDirectoryRef> employees = await employeeDirectory.GetAsync(query.Ids, ct);

        List<EmployeeLookupItem> items = [.. employees.Select(e => new EmployeeLookupItem(e.Id, e.EmployeeNumber, e.FullNameAr, e.IsActive))];

        return Result.Success<IReadOnlyList<EmployeeLookupItem>>(items);
    }
}
