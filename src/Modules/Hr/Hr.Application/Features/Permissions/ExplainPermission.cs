using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Hr.Domain.Access;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

internal sealed class ExplainPermissionValidator : AbstractValidator<ExplainPermissionQuery>
{
    public ExplainPermissionValidator()
    {
        RuleFor(q => q.EmployeeId).NotEmpty();
        RuleFor(q => q.Permission).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.AssignPermissions. AM.9 (S5) - "why can/can't this user do X", a tooltip on every
/// permission chip. Ported from Association's <c>PermissionEvaluatorService.ExplainAsync</c>,
/// reading live rather than from any cached set (this port has no per-process cache to begin
/// with - see PROGRESS.md's H5 entry on why the source's <c>_cache</c>/security-stamp heartbeat
/// has no equivalent here). <c>ExplanationKey</c> is one of five resource keys the API boundary's
/// localization mechanism (B3) resolves, never text produced here. SEC-2/B1: now scope-checked
/// via <c>ScopeGuard</c> - previously invisible to AMS0002 since it never touches
/// <c>DbSet&lt;Employee&gt;</c> at all (queries <c>UserRoles</c>/<c>RoleClaims</c>/
/// <c>UserPermissionOverrides</c> directly by id); closed by SEC-2/B2's rule (b). As a side
/// effect, this now correctly 404s for a nonexistent employee id, which it previously did not
/// check at all.
/// </summary>
internal sealed class ExplainPermissionHandler(
    HrDbContext db, IPermissionRegistry registry, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IEffectivePermissionService permissions)
    : IQueryHandler<ExplainPermissionQuery, PermissionExplanation>
{
    public async Task<Result<PermissionExplanation>> HandleAsync(ExplainPermissionQuery query, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, query.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<PermissionExplanation>(scoped.Error);
        }

        if (!registry.Exists(query.Permission))
        {
            return Result.Failure<PermissionExplanation>(PermissionErrors.UnknownPermission);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();

        List<string> grantingRoleNames = await (
            from ur in db.UserRoles
            join rc in db.RoleClaims on ur.RoleId equals rc.RoleId
            join r in db.Roles on rc.RoleId equals r.Id
            where ur.UserId == query.EmployeeId && rc.ClaimType == PermissionClaim.Type && rc.ClaimValue == query.Permission
            select r.Name!).ToListAsync(ct);

        Domain.Identity.UserPermissionOverride? over = await db.UserPermissionOverrides
            .FirstOrDefaultAsync(o => o.UserId == query.EmployeeId && o.Permission == query.Permission, ct);

        bool isLapsed = over is not null && over.IsExpired(now);
        bool overrideLive = over is not null && !isLapsed;

        OverrideState state = over is null
            ? OverrideState.Inherited
            : over.IsGranted ? OverrideState.Granted : OverrideState.Denied;

        // RV6 (HR-L2): granted or not is the EVALUATOR's answer (the same set the token carries) - implications
        // expanded and denials expanded upward. Before, a permission held only by implication read "not granted", and one
        // removed by a deny of the permission it implies read "granted". The roles/override below explain why.
        bool isGranted = (await permissions.GetPermissionNamesAsync(query.EmployeeId, ct)).Contains(query.Permission);

        string explanationKey = overrideLive
            ? (over!.IsGranted ? "PermissionExplanation_ExplicitlyGranted" : "PermissionExplanation_ExplicitlyDenied")
            : isLapsed
                ? "PermissionExplanation_Lapsed"
                : isGranted
                    ? "PermissionExplanation_RoleGranted"
                    : grantingRoleNames.Count > 0
                        ? "PermissionExplanation_ExplicitlyDenied" // a role grants it, a deny of what it implies removes it
                        : "PermissionExplanation_NotGranted";

        return Result.Success(new PermissionExplanation(
            query.Permission, isGranted, state.ToString(), isLapsed, grantingRoleNames, explanationKey));
    }
}
