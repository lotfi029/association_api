using BuildingBlocks.Messaging;

namespace Hr.Contracts.Organization;

/// <summary>LH: the letterhead values printed on every export, as the settings screen reads them. The English fields are
/// <c>*Latin</c> (the English-name gate). <see cref="IsSaved"/> is false while the defaults are in use (nothing saved yet).
/// <see cref="HasCustomLogo"/> false = the default Rowad logo.</summary>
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
    DateTime? UpdatedAtUtc);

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

/// <summary><see cref="Content"/> null = over the size limit (read with a bounded reader).</summary>
public sealed record UploadOrganizationLogoCommand(byte[]? Content, string? FileName) : ICommand<Guid>;

public sealed record ResetOrganizationLogoCommand : ICommand;

/// <summary>The logo printed on the letterhead: the uploaded one, else the default.</summary>
public sealed record OrganizationLogoFile(byte[] Content, string ContentType, string FileName);

public sealed record GetOrganizationLogoQuery : IQuery<OrganizationLogoFile>;
