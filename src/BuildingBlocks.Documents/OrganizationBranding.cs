using Microsoft.Extensions.Configuration;

namespace BuildingBlocks.Documents;

/// <summary>LH (official letterhead): the organisation printed on every export. The right side of the letterhead is
/// Arabic (ministry, name, «المشهرة برقم … لسنة …» in Arabic-Indic digits), the centre the logo, the left side the same
/// three lines in English. The values are edited in «الإعدادات ← بيانات الجمعية والترويسة» (stored by Hr) and read through
/// <see cref="IOrganizationBrandingSource"/>; <see cref="From"/> gives the defaults when nothing has been saved.
/// <para>The English fields are named <c>*Latin</c>, never <c>*En</c>: the English-name gate (BS change #10) forbids an English
/// name column in data. These lines are the owner's explicit letterhead text, not a translated name.</para></summary>
public sealed record OrganizationBranding(
    string NameAr,
    string? NameLatin,
    string? MinistryAr,
    string? MinistryLatin,
    string? RegistrationNo,
    string? RegistrationYear,
    string? Address,
    string? Phone,
    byte[]? LogoBytes = null,
    string? LogoContentType = null)
{
    public const string DefaultNameAr = "جمعية رواد للأعمال الخيرية";
    public const string DefaultNameLatin = "Rowad for Charitable Works";
    public const string DefaultMinistryAr = "وزارة التضامن الاجتماعي";
    public const string DefaultMinistryLatin = "The Ministry of Social Solidarity";
    public const string DefaultRegistrationNo = "2157";
    public const string DefaultRegistrationYear = "2014";

    /// <summary>The name used by the watermark, the compact header and the file properties.</summary>
    public string Name => NameAr;

    /// <summary>The defaults: the image's letterhead, overridden by <c>Organization__*</c> where the deploy sets it.</summary>
    public static OrganizationBranding From(IConfiguration configuration)
    {
        IConfigurationSection s = configuration.GetSection("Organization");
        return new(
            Clean(s["Name"]) ?? DefaultNameAr,
            Clean(s["NameLatin"]) ?? DefaultNameLatin,
            Clean(s["Ministry"]) ?? DefaultMinistryAr,
            Clean(s["MinistryLatin"]) ?? DefaultMinistryLatin,
            Clean(s["RegistrationNo"]) ?? DefaultRegistrationNo,
            Clean(s["RegistrationYear"]) ?? DefaultRegistrationYear,
            Clean(s["Address"]),
            Clean(s["Phone"]));
    }

    public static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>The logo printed in the letterhead centre: the uploaded one, else the default navy Rowad letterhead logo.</summary>
    public byte[] Logo => LogoBytes ?? DocumentAssets.RowadLetterhead;

    public bool LogoIsJpeg => LogoBytes is not null && LogoContentType == "image/jpeg";

    /// <summary>The right side, top to bottom: ministry, name, «المشهرة برقم ٢١٥٧ لسنة ٢٠١٤» (Arabic-Indic digits, as on
    /// paper - only here; every other figure in the app keeps 0-9).</summary>
    public IReadOnlyList<string> ArabicLines
    {
        get
        {
            var lines = new List<string>();
            if (MinistryAr is not null)
            {
                lines.Add(MinistryAr);
            }

            lines.Add(NameAr);
            if (RegistrationNo is not null)
            {
                lines.Add(RegistrationYear is null
                    ? $"المشهرة برقم {ArabicDigits(RegistrationNo)}"
                    : $"المشهرة برقم {ArabicDigits(RegistrationNo)} لسنة {ArabicDigits(RegistrationYear)}");
            }

            return lines;
        }
    }

    /// <summary>The left side, top to bottom: ministry, name, "Registered with No. 2157 for the year 2014".</summary>
    public IReadOnlyList<string> LatinLines
    {
        get
        {
            var lines = new List<string>();
            if (MinistryLatin is not null)
            {
                lines.Add(MinistryLatin);
            }

            if (NameLatin is not null)
            {
                lines.Add(NameLatin);
            }

            if (RegistrationNo is not null)
            {
                lines.Add(RegistrationYear is null
                    ? $"Registered with No. {RegistrationNo}"
                    : $"Registered with No. {RegistrationNo} for the year {RegistrationYear}");
            }

            return lines;
        }
    }

    /// <summary>The contact line under the letterhead: «العنوان · الهاتف», only the parts that are set.</summary>
    public string ContactLine => string.Join(" · ", new[] { Address, Phone }.Where(x => x is not null));

    /// <summary>0-9 → ٠-٩, everything else kept.</summary>
    public static string ArabicDigits(string value) =>
        string.Concat(value.Select(c => c is >= '0' and <= '9' ? (char)('٠' + (c - '0')) : c));
}

/// <summary>LH: where the exports read the organisation from. Implemented by Hr (the stored letterhead, cached, the
/// defaults when nothing is saved). Every export resolves it per request, so a saved change applies to the next file.</summary>
public interface IOrganizationBrandingSource
{
    Task<OrganizationBranding> GetAsync(CancellationToken ct = default);
}
