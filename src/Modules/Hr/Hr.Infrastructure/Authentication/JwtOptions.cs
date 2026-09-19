using System.ComponentModel.DataAnnotations;

namespace Hr.Infrastructure.Authentication;

internal sealed class JwtOptions
{
    public const string SectionName = "JwtSettings";

    [Required, MinLength(32)]
    public string Key { get; init; } = null!;

    [Required]
    public string Issuer { get; init; } = null!;

    [Required]
    public string Audience { get; init; } = null!;

    [Required]
    public int ExpiryMinutes { get; init; } = 15;

    [Required]
    public int RefreshTokenExpiryDays { get; init; } = 14;
}
