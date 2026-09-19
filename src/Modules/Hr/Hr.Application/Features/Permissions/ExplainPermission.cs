using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Permissions;
using Hr.Domain.Access;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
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
/// localization mechanism (B3) resolves, never text produced here.
/// </summary>
internal sealed class ExplainPermissionHandler(HrDbContext db, IPermissionRegistry registry, TimeProvider timeProvider)
    : IQueryHandler<ExplainPermissionQuery, PermissionExplanation>
{
    public async Task<Result<PermissionExplanation>> HandleAsync(ExplainPermissionQuery query, CancellationToken ct = default)
    {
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

        // Deny always wins (ACCESS-MANAGEMENT §6.1); a lapsed override is invisible.
        bool isGranted = overrideLive ? over!.IsGranted : grantingRoleNames.Count > 0;

        string explanationKey = overrideLive
            ? (over!.IsGranted ? "PermissionExplanation_ExplicitlyGranted" : "PermissionExplanation_ExplicitlyDenied")
            : isLapsed
                ? "PermissionExplanation_Lapsed"
                : grantingRoleNames.Count > 0
                    ? "PermissionExplanation_RoleGranted"
                    : "PermissionExplanation_NotGranted";

        return Result.Success(new PermissionExplanation(
            query.Permission, isGranted, state.ToString(), isLapsed, grantingRoleNames, explanationKey));
    }
}
