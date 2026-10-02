using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BuildingBlocks;
using Hr.Contracts;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Hr.Infrastructure.Authentication;

/// <summary>Claim shapes match dms-modular's own <c>JwtProvider</c>: <c>roles</c> is a single
/// JSON-array claim (not <see cref="ClaimTypes.Role"/> - <c>[Authorize(Roles=...)]</c> does not
/// work against this token), and one <see cref="PermissionClaim.Type"/> claim per resolved
/// permission.</summary>
internal sealed class JwtProvider(IOptions<JwtOptions> options, IEffectivePermissionService effectivePermissionService, TimeProvider timeProvider)
    : IJwtProvider
{
    private readonly JwtOptions _options = options.Value;

    public async Task<(string Token, DateTimeOffset ExpiresAt)> GenerateTokenAsync(
        Employee user, IEnumerable<string> roles, CancellationToken ct = default)
    {
        Domain.Access.PermissionSet permissions = await effectivePermissionService.GetEffectivePermissionsAsync(user.Id, ct);

        DateTimeOffset now = timeProvider.GetUtcNow(); // RV6 (HR-L6): the injected clock, so the ValidUntil clamp is testable
        // The critical requirement: this token must never outlive the permission set it carries.
        // Without this, a permission granted "until Thursday 17:00" keeps working for the whole
        // 15-minute token lifetime even after it lapses, because nothing shortens THIS token once
        // issued - see PermissionSet.ValidUntil's own doc comment.
        DateTimeOffset expiresAt = now.AddMinutes(_options.ExpiryMinutes) < permissions.ValidUntil
            ? now.AddMinutes(_options.ExpiryMinutes)
            : permissions.ValidUntil;

        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("name", user.DisplayName),
            new("roles", JsonSerializer.Serialize(roles), JsonClaimValueTypes.JsonArray),
            // SEC-1/A2: compared against the live stamp on every request by Api's
            // OnTokenValidated hook - the mechanism that makes revocation actually take effect
            // instead of waiting out the token's own expiry.
            new(TokenClaims.SecurityStamp, user.SecurityStamp ?? string.Empty),
            .. permissions.Permissions.Select(p => new Claim(PermissionClaim.Type, p)),
        ];

        // SEC-1/A4: present only when a forced change is outstanding, so the common case token
        // carries no extra claim - OnTokenValidated treats its ABSENCE as "no restriction", not
        // "false".
        if (user.MustChangePassword)
        {
            claims.Add(new Claim(TokenClaims.MustChangePassword, "true"));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            _options.Issuer,
            _options.Audience,
            claims,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    public string? ValidateToken(string token, bool validateLifetime = true)
    {
        // MapInboundClaims defaults to true, which silently renames the "sub" claim to
        // ClaimTypes.NameIdentifier during validation - matches the read side deliberately
        // (Api/HttpCurrentUser.cs reads ClaimTypes.NameIdentifier, and ASP.NET Core's own
        // AddJwtBearer middleware applies the same default mapping to every incoming request) -
        // but this method is never used for THAT path; it exists for H3's own refresh-adjacent
        // needs, and MapInboundClaims=false here keeps its "sub" read below honest regardless of
        // the ambient default.
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _options.Issuer,
            ValidateAudience = true,
            ValidAudience = _options.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key)),
            ValidateLifetime = validateLifetime,
            ClockSkew = TimeSpan.Zero,
        };

        try
        {
            ClaimsPrincipal principal = handler.ValidateToken(token, validationParameters, out _);
            return principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        }
        catch (SecurityTokenException)
        {
            return null;
        }
    }
}
