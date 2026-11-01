using Microsoft.Extensions.Configuration;

namespace BuildingBlocks.Documents;

/// <summary>FC A4 (plan §6): the organisation printed on every export. <c>Organization:Name</c> defaults to «رواد للأعمال
/// الخيرية»; address, phone and registration number are printed only when set (<c>Organization__*</c> in the deploy
/// environment).</summary>
public sealed record OrganizationBranding(string Name, string? Address, string? Phone, string? RegistrationNo)
{
    public const string DefaultName = "رواد للأعمال الخيرية";

    public static OrganizationBranding From(IConfiguration configuration)
    {
        IConfigurationSection s = configuration.GetSection("Organization");
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        return new(Clean(s["Name"]) ?? DefaultName, Clean(s["Address"]), Clean(s["Phone"]), Clean(s["RegistrationNo"]));
    }

    /// <summary>The contact line under the name: «مشهرة برقم … · العنوان · الهاتف», only the parts that are set.</summary>
    public string ContactLine => string.Join(" · ", new[]
    {
        RegistrationNo is null ? null : $"مشهرة برقم {RegistrationNo}", Address, Phone,
    }.Where(x => x is not null));
}
