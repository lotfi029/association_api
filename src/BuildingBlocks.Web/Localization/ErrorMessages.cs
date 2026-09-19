using System.Globalization;
using System.Resources;

namespace BuildingBlocks.Web.Localization;

/// <summary>
/// Resolves an <c>Error.Code</c> to a localized string against the CURRENT request's negotiated
/// culture (<see cref="CultureInfo.CurrentUICulture"/>, set per-request by
/// <c>UseRequestLocalization</c> in <c>Api/Program.cs</c> - never read or set here). Backing
/// resources: <c>ErrorMessages.resx</c> (Arabic, the neutral culture - CLAUDE.md's Arabic-first
/// rule) and <c>ErrorMessages.en.resx</c> (English).
/// <para>
/// A plain <see cref="ResourceManager"/>, not a generated designer class or
/// <c>IStringLocalizer</c> injected through DI - <see cref="ResultHttpExtensions.ToProblem"/> is
/// a static extension method with no service provider to pull one from, and a resource key
/// (<c>Error.Code</c>) is already exactly the lookup key a <see cref="ResourceManager"/> wants.
/// </para>
/// <para>
/// <b>No entry for a code is not an error.</b> <see cref="GetString"/> returns <see langword="null"/>
/// and the caller falls back to <c>Error.Description</c> (the developer-facing English text every
/// <c>Error</c> already carries). This is deliberate: a new handler's error codes work correctly,
/// just untranslated, the moment they are written - a resource entry is added when someone gets
/// around to translating it, never a blocking prerequisite for shipping the handler. Every
/// `Error.Code` a Phase H session introduces should still get an entry here as that session lands,
/// per this file's own convention comment in <c>ErrorMessages.resx</c>.
/// </para>
/// </summary>
public static class ErrorMessages
{
    private static readonly ResourceManager Resources = new(
        "BuildingBlocks.Web.Localization.ErrorMessages", typeof(ErrorMessages).Assembly);

    /// <summary>The localized string for <paramref name="code"/> under
    /// <see cref="CultureInfo.CurrentUICulture"/>, or <see langword="null"/> if this code has no
    /// resource entry (for the negotiated culture OR the Arabic neutral fallback).</summary>
    public static string? TryGet(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        try
        {
            return Resources.GetString(code, CultureInfo.CurrentUICulture);
        }
        catch (MissingManifestResourceException)
        {
            return null;
        }
    }
}
