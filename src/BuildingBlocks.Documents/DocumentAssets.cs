using System.Reflection;
using System.Text;

namespace BuildingBlocks.Documents;

/// <summary>FC A4: the embedded brand images and fonts. The logo files are association_web's
/// <c>public/brand/rowad-mark.png</c> and <c>rowad-logo.png</c>, byte-for-byte (SHA-256 quoted in PROGRESS ## A4).</summary>
public static class DocumentAssets
{
    private static readonly Lazy<byte[]> Mark = new(() => Read("brand/rowad-mark.png"));
    private static readonly Lazy<byte[]> Logo = new(() => Read("brand/rowad-logo.png"));
    private static readonly Lazy<byte[]> Lettering = new(() => Read("brand/rowad-lettering.png"));
    private static readonly Lazy<string> LetteringPath = new(ReadLetteringPath);

    /// <summary>The square mark used in every page header.</summary>
    public static byte[] RowadMark => Mark.Value;

    public static byte[] RowadLogo => Logo.Value;

    /// <summary>EXP-C: the «رواد» lettering in navy on a transparent ground (560 × 1020), the logo in the header of every
    /// document the server makes. Drawn from <c>rowad-lettering.svg</c>, the web's <c>BRAND_MARK_PATH</c>.</summary>
    public static byte[] RowadLettering => Lettering.Value;

    /// <summary>EXP-C: the lettering's outline on its 280 × 510 box, for the watermark (<see cref="LogoWatermark"/>).</summary>
    public static string RowadLetteringPath => LetteringPath.Value;

    public static IReadOnlyList<string> FontResources =>
        [.. typeof(DocumentAssets).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("fonts/", StringComparison.Ordinal))];

    public static byte[] Read(string name)
    {
        using Stream stream = typeof(DocumentAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded document asset '{name}'.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string ReadLetteringPath()
    {
        string svg = Encoding.UTF8.GetString(Read("brand/rowad-lettering.svg"));
        int start = svg.IndexOf(" d=\"", StringComparison.Ordinal) + 4;
        return svg[start..svg.IndexOf('"', start)];
    }

    internal static Stream Open(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
}
