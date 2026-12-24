using BuildingBlocks.Messaging;

namespace Hr.Contracts.Organization;

/// <summary>LH: the letterhead values printed on every export, as the settings screen reads them. The English fields are
/// <c>*Latin</c> (the English-name gate). <see cref="IsSaved"/> is false while the defaults are in use (nothing saved yet).
/// <see cref="HasCustomLogo"/> false = the default Rowad logo. OP-80: the sign-in lines are read here for the settings screen
/// and saved by <see cref="UpdateOrganizationSignInTextCommand"/> only.</summary>
public sealed record OrganizationLetterhead(
    string NameAr,
    string? NameLatin,
    string? MinistryAr,
    string? MinistryLatin,
    string? RegistrationNo,
    string? RegistrationYear,
    string? Address,
    string? Phone,
    bool HasCustomLogo,
    Guid? LogoId,
    bool IsSaved,
    DateTime? UpdatedAtUtc,
    string? SignInLine1,
    string? SignInLine2);

public sealed record GetOrganizationLetterheadQuery : IQuery<OrganizationLetterhead>;

public sealed record UpdateOrganizationLetterheadCommand(
    string NameAr,
    string? NameLatin,
    string? MinistryAr,
    string? MinistryLatin,
    string? RegistrationNo,
    string? RegistrationYear,
    string? Address,
    string? Phone) : ICommand;

/// <summary>OP-80: the two lines about the association on the sign-in panel, each optional and at most 150 characters.</summary>
public sealed record UpdateOrganizationSignInTextCommand(string? Line1, string? Line2) : ICommand;

/// <summary>OP-80: what the sign-in panel shows, readable by anyone before sign-in. A contract of its own on purpose, never
/// <see cref="OrganizationLetterhead"/>: a field added there must not become public. Add nothing here without the owner's word.
/// </summary>
public sealed record OrganizationSignIn(
    string Name,
    string? Line1,
    string? Line2,
    string? Address,
    string? Phone,
    string? RegistrationNo);

public sealed record GetOrganizationSignInQuery : IQuery<OrganizationSignIn>;

/// <summary><see cref="Content"/> null = over the size limit (read with a bounded reader).</summary>
public sealed record UploadOrganizationLogoCommand(byte[]? Content, string? FileName) : ICommand<Guid>;

public sealed record ResetOrganizationLogoCommand : ICommand;

/// <summary>The logo printed on the letterhead: the uploaded one, else the default.</summary>
public sealed record OrganizationLogoFile(byte[] Content, string ContentType, string FileName);

public sealed record GetOrganizationLogoQuery : IQuery<OrganizationLogoFile>;
