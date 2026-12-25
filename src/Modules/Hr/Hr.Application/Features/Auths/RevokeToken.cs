using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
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

/// <summary>Logout. SEC-3: the token comes from the caller's own HttpOnly cookie (the endpoint never
/// reads one from a body), and every still-active token of its session is revoked - so a token
/// rotated in another tab a moment earlier ends with it. An unknown or already revoked token is a
/// no-op: logout is idempotent. It takes the same employee lock as a refresh
/// (<see cref="RefreshTokenLock"/>), so a refresh in flight finishes first and its new token ends too.
/// <para>No AMS0002 exemption is needed any more: the command names no employee.</para></summary>
internal sealed class RevokeTokenHandler(HrDbContext db, TimeProvider timeProvider) : ICommandHandler<RevokeTokenCommand>
{
    public async Task<Result> HandleAsync(RevokeTokenCommand command, CancellationToken ct = default)
    {
        string hash = RefreshTokenIssuer.Hash(command.RefreshToken);
        var presented = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.EmployeeId, t.SessionId })
            .FirstOrDefaultAsync(ct);
        if (presented is null)
        {
            return Result.Success();
        }

        await AdvisoryLock.AcquireXactAsync(db, [RefreshTokenLock.KeyFor(presented.EmployeeId)], ct);

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<Domain.Identity.RefreshToken> active = await db.RefreshTokens
            .Where(t => t.SessionId == presented.SessionId && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (Domain.Identity.RefreshToken token in active)
        {
            token.Revoke(now);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A password change, reset or access revocation (they do not take the employee lock)
            // revoked one of these rows at the same moment. Try once more so logout still ends the rest.
            db.ChangeTracker.Clear();
            List<Domain.Identity.RefreshToken> again = await db.RefreshTokens
                .Where(t => t.SessionId == presented.SessionId && t.RevokedAt == null)
                .ToListAsync(ct);
            foreach (Domain.Identity.RefreshToken token in again)
            {
                token.Revoke(now);
            }

            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}
