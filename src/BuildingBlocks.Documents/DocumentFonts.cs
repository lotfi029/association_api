using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>FC A4: registers the embedded fonts with QuestPDF once per process and sets the Community licence (decision D2).
/// The fonts are the @fontsource woff2 subsets converted to TTF with fonttools (P6 - the Google Fonts repository was not
/// reachable from the build environment), Arabic + Latin subsets merged per weight; licence texts beside them.</summary>
public static class DocumentFonts
{
    public const string Arabic = "Tajawal";
    public const string Latin = "Inter";

    private static readonly Lazy<bool> Registered = new(() =>
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = false;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false; // FC-FIX-1 (H4): the backstop - PdfText.Clean is the rule
        foreach (string name in DocumentAssets.FontResources)
        {
            using Stream stream = DocumentAssets.Open(name);
            FontManager.RegisterFontFromStream(stream);
        }

        return true;
    });

    public static void EnsureRegistered() => _ = Registered.Value;
}
