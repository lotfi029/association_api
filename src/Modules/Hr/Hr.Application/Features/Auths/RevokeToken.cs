using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Auth;
using Hr.Infrastructure;
using Hr.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Auths;

internal sealed class RevokeTokenValidator : AbstractValidator<RevokeTokenCommand>
{
    public RevokeTokenValidator() => RuleFor(c => c.RefreshToken).NotEmpty();
}

/// <summary>Logout. Only revokes a token that belongs to <see cref="RevokeTokenCommand.EmployeeId"/>
/// - the endpoint resolves that id from the caller's own authenticated claims (never the request
/// body), so this can only ever revoke the caller's own session, and a token hash that resolves
/// to someone else's row is treated as not found rather than revoked.
/// <para>
/// AMS0002-exempt (SEC-2/B3): same reasoning as <c>ChangePasswordHandler</c> - <c>EmployeeId</c>
/// is never bound from the request, only from the caller's own claims, so a scope check against
/// it would always trivially pass.
/// </para>
/// </summary>
#pragma warning disable AMS0002
internal sealed class RevokeTokenHandler(HrDbContext db, TimeProvider timeProvider) : ICommandHandler<RevokeTokenCommand>
{
    public async Task<Result> HandleAsync(RevokeTokenCommand command, CancellationToken ct = default)
    {
        string hash = RefreshTokenIssuer.Hash(command.RefreshToken);
        Domain.Identity.RefreshToken? token = await db.RefreshTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.EmployeeId == command.EmployeeId, ct);

        if (token is null || token.IsRevoked)
        {
            // Already gone, or never existed, or belongs to someone else - a logout call is
            // idempotent either way; there is nothing left to revoke and no error a caller needs
            // to act on.
            return Result.Success();
        }

        token.Revoke(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
#pragma warning restore AMS0002
