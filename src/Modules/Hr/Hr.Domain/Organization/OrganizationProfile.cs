using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain.Organization;

/// <summary>LH (official letterhead): the one row of organisation data every export prints - the ministry and the
/// organisation's name in Arabic and English, the registration number and year, an optional address and phone, and the
/// uploaded logo (<see cref="LogoId"/>, null = the default Rowad logo). Edited in «الإعدادات ← بيانات الجمعية والترويسة»
/// (Settings.Update); audited like any <see cref="IAuditable"/> row. The logo bytes live in <see cref="OrganizationLogo"/>,
/// so the audit log never stores an image.
/// <para>The English fields are <c>*Latin</c>, never <c>*En</c> (the English-name gate): they are the owner's letterhead text.</para></summary>
internal sealed class OrganizationProfile : Entity, IAuditable
{
    public const int MaxSignInLineLength = 150;

    /// <summary>The singleton row's id.</summary>
    public static readonly Guid SingletonId = new("0f6a1e0c-6e11-4b7f-9b2a-1e7d5c0a2157");

    private OrganizationProfile()
    {
    }

    private OrganizationProfile(Guid id) : base(id)
    {
    }

    public string NameAr { get; private set; } = null!;
    public string? NameLatin { get; private set; }
    public string? MinistryAr { get; private set; }
    public string? MinistryLatin { get; private set; }
    public string? RegistrationNo { get; private set; }
    public string? RegistrationYear { get; private set; }
    public string? Address { get; private set; }
    public string? Phone { get; private set; }
    public Guid? LogoId { get; private set; }

    /// <summary>OP-80: the two lines about the association on the sign-in panel. Not part of the letterhead: saved on their
    /// own (<see cref="SetSignInText"/>), and <see cref="Update"/> leaves them alone.</summary>
    public string? SignInLine1 { get; private set; }
    public string? SignInLine2 { get; private set; }

    public static Result<OrganizationProfile> Create(OrganizationValues values)
    {
        var profile = new OrganizationProfile(SingletonId);
        Result result = profile.Update(values);
        return result.IsFailure ? result.Error : profile;
    }

    public Result Update(OrganizationValues values)
    {
        if (DomainErrors.Blank(values.NameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = values.NameAr.Trim();
        NameLatin = Clean(values.NameLatin);
        MinistryAr = Clean(values.MinistryAr);
        MinistryLatin = Clean(values.MinistryLatin);
        RegistrationNo = Clean(values.RegistrationNo);
        RegistrationYear = Clean(values.RegistrationYear);
        Address = Clean(values.Address);
        Phone = Clean(values.Phone);
        Touch();
        return Result.Success();
    }

    public void SetLogo(Guid? logoId)
    {
        LogoId = logoId;
        Touch();
    }

    /// <summary>OP-80: replaces both lines; a blank one becomes null. The length is counted after trimming.</summary>
    public Result SetSignInText(string? line1, string? line2)
    {
        line1 = Clean(line1);
        line2 = Clean(line2);
        if (line1?.Length > MaxSignInLineLength || line2?.Length > MaxSignInLineLength)
        {
            return OrganizationErrors.SignInLineTooLong;
        }

        // One line of text each; and Postgres text can't hold U+0000.
        if (line1?.Any(char.IsControl) == true || line2?.Any(char.IsControl) == true)
        {
            return DomainErrors.ValueInvalid;
        }

        SignInLine1 = line1;
        SignInLine2 = line2;
        Touch();
        return Result.Success();
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>The editable letterhead values, as one argument.</summary>
internal sealed record OrganizationValues(
    string NameAr, string? NameLatin, string? MinistryAr, string? MinistryLatin,
    string? RegistrationNo, string? RegistrationYear, string? Address, string? Phone);

/// <summary>LH: an uploaded letterhead logo. One row per upload, never updated or deleted (BR-007) - resetting the logo only
/// clears <see cref="OrganizationProfile.LogoId"/>. Not audited (the bytes would land in the audit log); the profile's own
/// audit row records which logo id is current.</summary>
internal sealed class OrganizationLogo
{
    private OrganizationLogo()
    {
    }

    public Guid Id { get; private init; }
    public byte[] Content { get; private init; } = null!;
    public string ContentType { get; private init; } = null!;
    public string FileName { get; private init; } = null!;
    public Guid UploadedBy { get; private init; }
    public DateTime UploadedAtUtc { get; private init; }

    public static Result<OrganizationLogo> Create(byte[] content, string contentType, string fileName, Guid uploadedBy, DateTime nowUtc)
    {
        if (content.Length == 0)
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(contentType) || DomainErrors.Blank(fileName))
        {
            return DomainErrors.ValueRequired;
        }

        return new OrganizationLogo
        {
            Id = Guid.CreateVersion7(),
            Content = content,
            ContentType = contentType,
            FileName = fileName,
            UploadedBy = uploadedBy,
            UploadedAtUtc = nowUtc,
        };
    }
}
