using BuildingBlocks.Messaging;

namespace Hr.Contracts.Settings;

/// <summary>
/// FIX-I4: the password policy - the seven <c>Security.Password*</c> rows of <c>hr.Settings</c> that change / reset / grant
/// already enforce (HR-REDESIGN D3), read and edited from Settings «سياسة كلمة المرور». <see cref="MaxAgeDays"/> 0 = never
/// expires; <see cref="HistoryCount"/> 0 = no reuse check. <see cref="ModifiedAt"/> / <see cref="ModifiedByNameAr"/> = the
/// latest change of any of the seven.
/// </summary>
public sealed record PasswordPolicy(
    int MinLength, bool RequireUppercase, bool RequireLowercase, bool RequireDigit, bool RequireSymbol, int MaxAgeDays, int HistoryCount,
    DateTimeOffset? ModifiedAt = null, string? ModifiedByNameAr = null);

public sealed record GetPasswordPolicyQuery : IQuery<PasswordPolicy>;

public sealed record UpdatePasswordPolicyCommand(
    int MinLength, bool RequireUppercase, bool RequireLowercase, bool RequireDigit, bool RequireSymbol, int MaxAgeDays, int HistoryCount)
    : ICommand;
