using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using Hr.Contracts.Roles;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Identity.Roles.View. No validator - a parameterless query.</summary>
internal sealed class GetRolesHandler(HrDbContext db, IPermissionRegistry registry, ICurrentUser currentUser) : IQueryHandler<GetRolesQuery, IReadOnlyList<RoleSummary>>
{
    public async Task<Result<IReadOnlyList<RoleSummary>>> HandleAsync(GetRolesQuery query, CancellationToken ct = default) =>
        Result.Success(await RoleSummaries.LoadAsync(db, db.Roles, registry, currentUser, ct));
}
