using BuildingBlocks;
using Hr.Contracts;
using Hr.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Infrastructure.Access;

/// <summary>
/// FR-SCP-003: "a user shall never see or act on records outside scope even if a direct ID is
/// supplied." Ported from Association's real <c>ScopeGuard.EnsureInScopeAsync</c> - a plain static
/// helper called from inside a write-path handler that needs a second, separately-tracked fetch
/// for its actual update (not a CQRS pipeline decorator; no such decorator exists in the source -
/// see PROGRESS.md's H8 entry for the research finding that corrected the plan's original,
/// speculative "EmployeeScopeDecorator" design before any of it was built).
/// <para>
/// <b>Deliberately reuses <c>ScopeExtensions.ApplyScope</c> rather than re-deriving the rule</b> -
/// matches the source's own reasoning verbatim: there is
/// exactly one definition of "employees this caller may act on," and the list-narrowing and
/// single-row paths must both resolve through it or they drift apart. A query handler that already
/// has the row it needs from an <c>ApplyScope</c>-narrowed query should chain
/// <c>.Where(id == ...)</c> directly instead of calling this - this helper exists specifically for
/// the case a plain existence probe first, tracked fetch second shape needs (an update that must
/// load the entity for EF's own change tracking).
/// </para>
/// <para>
/// <b><c>NotFound</c>, never <c>Forbidden</c></b> - matches the source's own explicit reasoning:
/// an out-of-scope employee must be indistinguishable from one that does not exist, or the error
/// itself confirms a given id is a real employee to someone not allowed to know that.
/// </para>
/// <para>
/// <b>The scope permission is a caller-supplied literal, not derived from the command being
/// executed.</b> Association's own call sites all pass <c>HrPermissions.Employees.View</c>
/// regardless of the actual operation's own gating permission (e.g. an update gated on
/// <c>.Update</c> still scope-checks against <c>.View</c>) - "can this caller see this employee at
/// all" is a different, narrower question than "can they do this specific thing to them," and the
/// source never varies it for Employee. This port keeps that same choice for Employee/H12; H15-17
/// (Leave) match the source's own different choice there instead, where the scope permission does
/// vary per operation (Approve/Reject/Cancel/View) - recorded here so a future session porting
/// H12/H15 does not have to rediscover which one applies where.
/// </para>
/// <para>
/// <b>SEC-2/R1: a caller acting on their own id is always in scope.</b> <c>ApplyScope</c>'s
/// department branch excludes the caller from their own managed-department query by construction
/// (<c>e.Id != employeeContext.EmployeeId</c>, H8) - correct for "list the people I manage," wrong
/// for a by-id self-service call routed through THIS helper, which would otherwise always resolve
/// to <see cref="EmployeeErrors.NotFound"/> for a manager acting on themselves. Confirmed as a real
/// bug (implementation review's H-4), not a hypothetical: seven handlers already calling this
/// helper before SEC-2 - <c>UpdateEmployee</c>/<c>UpdateEmployeeIdentity</c>/
/// <c>ChangeEmployeeStatus</c>/<c>UploadProfileImage</c>/<c>UploadContract</c>/
/// <c>RemoveProfileImage</c>/<c>RemoveContract</c> - could not be called by a scope-limited manager
/// against their own record, a regression against the source, which has no such restriction. Fixed
/// here, once, rather than at each of SEC-2's 14 newly-scoped call sites. Safe by construction:
/// every genuinely dangerous self-operation this helper newly guards
/// (<c>AssignRole</c>/<c>RemoveRole</c>/all four override commands) already carries its own G5
/// self-check UPSTREAM of this call and never reaches here for its own id;
/// <c>RevokeEmployeeAccess</c> adds an explicit self-lockout check for the same reason, since
/// nothing else would stop an admin revoking their own access.
/// </para>
/// </summary>
internal static class ScopeGuard
{
    public static async Task<Result> EnsureInScopeAsync(
        HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, string viewAllPermission, Guid employeeId, CancellationToken ct)
    {
        if (employeeId == employeeContext.EmployeeId)
        {
            return Result.Success();
        }

        bool inScope = await db.Users
            .ApplyScope(currentUser, employeeContext, viewAllPermission)
            .AnyAsync(e => e.Id == employeeId, ct);

        return inScope ? Result.Success() : Result.Failure(EmployeeErrors.NotFound);
    }
}
