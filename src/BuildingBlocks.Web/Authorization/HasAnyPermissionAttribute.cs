using BuildingBlocks;
using Microsoft.AspNetCore.Authorization;

namespace BuildingBlocks.Web.Authorization;

/// <summary>KS-A1 (S8): an authorization requirement satisfied by ANY one of several permissions -
/// the metadata behind <see cref="EndpointAuthorizationExtensions.RequireAnyPermission{TBuilder}"/>.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class HasAnyPermissionAttribute(params string[] permissions)
    : Attribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public IReadOnlyList<string> Permissions { get; } = permissions;

    public IEnumerable<IAuthorizationRequirement> GetRequirements()
    {
        yield return this;
    }
}

/// <summary>KS-A1 (S8): succeeds when the authenticated caller holds at least one of the listed
/// permission claims.</summary>
public sealed class AnyPermissionAuthorizationHandler : AuthorizationHandler<HasAnyPermissionAttribute>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, HasAnyPermissionAttribute requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && requirement.Permissions.Any(p => context.User.HasClaim(PermissionClaim.Type, p)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
