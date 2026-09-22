using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using Hr.Contracts.Permissions;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

/// <summary>HR.Employees.AssignPermissions. Association has no dispatched query for this - its
/// WPF UI reads <c>IPermissionRegistry.All</c> in-process (same singleton, same process). A
/// stateless API has no in-process registry the client can read, so this is a genuinely new query
/// this port adds, not a port of an existing one - see PROGRESS.md's H5 entry.</summary>
internal sealed class GetPermissionCatalogHandler(IPermissionRegistry registry)
    : IQueryHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionCatalogEntry>>
{
    public Task<Result<IReadOnlyList<PermissionCatalogEntry>>> HandleAsync(GetPermissionCatalogQuery query, CancellationToken ct = default)
    {
        List<PermissionCatalogEntry> entries = [.. registry.All
            .OrderBy(p => p.Permission)
            .Select(p => new PermissionCatalogEntry(
                p.Permission, p.Module, p.Entity, p.Action, p.LabelAr, p.LabelEn, p.IsDangerous, p.ImpliedBy))];

        return Task.FromResult(Result.Success<IReadOnlyList<PermissionCatalogEntry>>(entries));
    }
}
