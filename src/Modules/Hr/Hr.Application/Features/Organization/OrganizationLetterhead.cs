using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Hr.Contracts.Organization;
using Hr.Domain.Errors;
using Hr.Domain.Organization;
using Hr.Infrastructure;
using Hr.Infrastructure.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SharedKernel;

namespace Hr.Application.Features.Organization;

/// <summary>LH: reads the letterhead for the settings screen - the saved row, else the defaults (<see cref="OrganizationBranding.From"/>).</summary>
internal sealed class GetOrganizationLetterheadHandler(HrDbContext db, IConfiguration configuration)
    : IQueryHandler<GetOrganizationLetterheadQuery, OrganizationLetterhead>
{
    public async Task<Result<OrganizationLetterhead>> HandleAsync(GetOrganizationLetterheadQuery query, CancellationToken ct = default)
    {
        OrganizationProfile? p = await db.OrganizationProfiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == OrganizationProfile.SingletonId, ct);
        if (p is null)
        {
            var d = OrganizationBranding.From(configuration);
            return new OrganizationLetterhead(
                d.NameAr, d.NameLatin, d.MinistryAr, d.MinistryLatin, d.RegistrationNo, d.RegistrationYear, d.Address, d.Phone,
                false, null, false, null, null, null);
        }

        return new OrganizationLetterhead(
            p.NameAr, p.NameLatin, p.MinistryAr, p.MinistryLatin, p.RegistrationNo, p.RegistrationYear, p.Address, p.Phone,
            p.LogoId is not null, p.LogoId, true, p.UpdatedAtUtc ?? p.CreatedAtUtc,
            p.SignInLine1, p.SignInLine2);
    }
}

internal sealed class UpdateOrganizationLetterheadValidator : AbstractValidator<UpdateOrganizationLetterheadCommand>
{
    public UpdateOrganizationLetterheadValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الجمعية بالعربية مطلوب.").MaximumLength(150).WithMessage("اسم الجمعية أطول من 150 حرفًا.");
        RuleFor(c => c.NameLatin).MaximumLength(150).WithMessage("الاسم بالإنجليزية أطول من 150 حرفًا.");
        RuleFor(c => c.MinistryAr).MaximumLength(150).WithMessage("اسم الجهة بالعربية أطول من 150 حرفًا.");
        RuleFor(c => c.MinistryLatin).MaximumLength(150).WithMessage("اسم الجهة بالإنجليزية أطول من 150 حرفًا.");
        RuleFor(c => c.RegistrationNo)
            .Matches("^\\s*[0-9]{1,20}\\s*$").When(c => !string.IsNullOrWhiteSpace(c.RegistrationNo))
            .WithMessage("رقم الإشهار أرقام فقط (حتى 20 رقمًا).");
        RuleFor(c => c.RegistrationYear)
            .Matches("^\\s*(19|20)[0-9]{2}\\s*$").When(c => !string.IsNullOrWhiteSpace(c.RegistrationYear))
            .WithMessage("سنة الإشهار أربعة أرقام، مثل 2014.");
        RuleFor(c => c)
            .Must(c => string.IsNullOrWhiteSpace(c.RegistrationYear) || !string.IsNullOrWhiteSpace(c.RegistrationNo))
            .WithName(nameof(UpdateOrganizationLetterheadCommand.RegistrationYear))
            .WithMessage("أدخل رقم الإشهار قبل سنته.");
        RuleFor(c => c.Address).MaximumLength(250).WithMessage("العنوان أطول من 250 حرفًا.");
        RuleFor(c => c.Phone).MaximumLength(50).WithMessage("الهاتف أطول من 50 حرفًا.");
    }
}

/// <summary>LH: saves the letterhead (Settings.Update). The row is created on the first save; the logo is kept.</summary>
internal sealed class UpdateOrganizationLetterheadHandler(HrDbContext db, OrganizationBrandingCache cache)
    : ICommandHandler<UpdateOrganizationLetterheadCommand>
{
    public async Task<Result> HandleAsync(UpdateOrganizationLetterheadCommand c, CancellationToken ct = default)
    {
        var values = new OrganizationValues(c.NameAr, c.NameLatin, c.MinistryAr, c.MinistryLatin, c.RegistrationNo, c.RegistrationYear, c.Address, c.Phone);
        OrganizationProfile? profile = await db.OrganizationProfiles.FirstOrDefaultAsync(p => p.Id == OrganizationProfile.SingletonId, ct);
        if (profile is null)
        {
            Result<OrganizationProfile> created = OrganizationProfile.Create(values);
            if (created.IsFailure)
            {
                return created.Error;
            }

            db.OrganizationProfiles.Add(created.Value!);
        }
        else
        {
            Result updated = profile.Update(values);
            if (updated.IsFailure)
            {
                return updated.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        cache.Invalidate();
        return Result.Success();
    }
}

/// <summary>LH: uploads a new logo (PNG or JPEG, ≤ 1 MB, checked by its bytes). The earlier logo row stays (BR-007).</summary>
internal sealed class UploadOrganizationLogoHandler(
    HrDbContext db, IConfiguration configuration, ICurrentUser currentUser, TimeProvider timeProvider, OrganizationBrandingCache cache)
    : ICommandHandler<UploadOrganizationLogoCommand, Guid>
{
    public const long MaxBytes = 1024 * 1024;
    private static readonly string[] Allowed = [".png", ".jpg", ".jpeg"];

    public async Task<Result<Guid>> HandleAsync(UploadOrganizationLogoCommand command, CancellationToken ct = default)
    {
        string fileName = Path.GetFileName(command.FileName ?? string.Empty);
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (command.Content is not { Length: > 0 } content || content.LongLength > MaxBytes
            || !Allowed.Contains(extension) || !FileSignatures.Matches(extension, content) || ImageInfo.Size(content) is null)
        {
            return OrganizationErrors.LogoInvalid;
        }

        if (fileName.Length > 255)
        {
            fileName = fileName[^255..];
        }

        Result<OrganizationLogo> logo = OrganizationLogo.Create(
            content, FileSignatures.ContentTypeFor(extension), fileName,
            Guid.TryParse(currentUser.UserId, out Guid by) ? by : Guid.Empty, timeProvider.GetUtcNow().UtcDateTime);
        if (logo.IsFailure)
        {
            return logo.Error;
        }

        db.OrganizationLogos.Add(logo.Value!);

        OrganizationProfile? profile = await db.OrganizationProfiles.FirstOrDefaultAsync(p => p.Id == OrganizationProfile.SingletonId, ct);
        if (profile is null)
        {
            // First save is a logo: keep the current (default) values with it.
            var d = OrganizationBranding.From(configuration);
            Result<OrganizationProfile> created = OrganizationProfile.Create(new OrganizationValues(
                d.NameAr, d.NameLatin, d.MinistryAr, d.MinistryLatin, d.RegistrationNo, d.RegistrationYear, d.Address, d.Phone));
            if (created.IsFailure)
            {
                return created.Error;
            }

            profile = created.Value!;
            db.OrganizationProfiles.Add(profile);
        }

        // EF inserts the logo row before the profile that points at it (the FK is mapped).
        profile.SetLogo(logo.Value!.Id);
        await db.SaveChangesAsync(ct);
        cache.Invalidate();
        return logo.Value!.Id;
    }
}

/// <summary>LH: back to the default Rowad logo. The uploaded rows stay (BR-007).</summary>
internal sealed class ResetOrganizationLogoHandler(HrDbContext db, OrganizationBrandingCache cache) : ICommandHandler<ResetOrganizationLogoCommand>
{
    public async Task<Result> HandleAsync(ResetOrganizationLogoCommand command, CancellationToken ct = default)
    {
        OrganizationProfile? profile = await db.OrganizationProfiles.FirstOrDefaultAsync(p => p.Id == OrganizationProfile.SingletonId, ct);
        if (profile?.LogoId is null)
        {
            return Result.Success();
        }

        profile.SetLogo(null);
        await db.SaveChangesAsync(ct);
        cache.Invalidate();
        return Result.Success();
    }
}

/// <summary>LH: the logo the letterhead prints (uploaded, else default) - the settings preview and the web's printed pages.</summary>
internal sealed class GetOrganizationLogoHandler(IOrganizationBrandingSource source) : IQueryHandler<GetOrganizationLogoQuery, OrganizationLogoFile>
{
    public async Task<Result<OrganizationLogoFile>> HandleAsync(GetOrganizationLogoQuery query, CancellationToken ct = default)
    {
        OrganizationBranding b = await source.GetAsync(ct);
        return b.LogoBytes is { } bytes
            ? new OrganizationLogoFile(bytes, b.LogoContentType ?? "image/png", b.LogoIsJpeg ? "logo.jpg" : "logo.png")
            : new OrganizationLogoFile(DocumentAssets.RowadLetterhead, "image/png", "logo.png");
    }
}
