using BuildingBlocks.Messaging;

namespace Hr.Contracts.Policy;

/// <summary>The 7 <c>Security.Password*</c> settings (H6's seeded defaults), as one screen reads
/// and writes them - matches Association's own <c>PasswordPolicySettings</c> record exactly.</summary>
public sealed record PasswordPolicySettings(
    int MinLength,
    bool RequireUppercase,
    bool RequireLowercase,
    bool RequireDigit,
    bool RequireSymbol,
    int HistoryCount,
    int MaxAgeDays);

public sealed record GetPasswordPolicyQuery : IQuery<PasswordPolicySettings>;

public sealed record UpdatePasswordPolicyCommand(PasswordPolicySettings Settings) : ICommand;
