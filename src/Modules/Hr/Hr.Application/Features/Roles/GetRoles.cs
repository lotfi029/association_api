using BuildingBlocks.Messaging;
using Hr.Contracts.Roles;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Identity.Roles.View. No validator - a parameterless query.</summary>
internal sealed class GetRolesHandler(HrDbContext db) : IQueryHandler<GetRolesQuery, IReadOnlyList<RoleSummary>>
{
    public async Task<Result<IReadOnlyList<RoleSummary>>> HandleAsync(GetRolesQuery query, CancellationToken ct = default)
    {
        List<RoleSummary> roles = await db.Roles
            .OrderBy(r => r.Name)
            .Select(r => new RoleSummary(r.Id, r.Name!, r.NameAr, r.Description, r.IsSystemRole))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<RoleSummary>>(roles);
    }
}
