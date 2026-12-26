using BuildingBlocks.Messaging;
using Hr.Contracts.Auth;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Auths;

/// <summary>The saved password rules for the change-password page: any signed-in person, also one who must change
/// their password. Read through <see cref="PasswordPolicy.ReadAsync"/>, the read the change itself enforces.</summary>
internal sealed class GetPasswordRulesHandler(HrDbContext db) : IQueryHandler<GetPasswordRulesQuery, PasswordRules>
{
    public async Task<Result<PasswordRules>> HandleAsync(GetPasswordRulesQuery query, CancellationToken ct = default)
    {
        PasswordPolicy p = await PasswordPolicy.ReadAsync(db, ct);
        return Result.Success(new PasswordRules(
            p.MinLength, p.RequireUppercase, p.RequireLowercase, p.RequireDigit, p.RequireSymbol, p.HistoryCount));
    }
}
