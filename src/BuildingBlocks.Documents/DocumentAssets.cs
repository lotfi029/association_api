using System.Reflection;

namespace BuildingBlocks.Documents;

/// <summary>FC A4: the embedded brand images and fonts. The logo files are association_web's
/// <c>public/brand/rowad-mark.png</c> and <c>rowad-logo.png</c>, byte-for-byte (SHA-256 quoted in PROGRESS ## A4).</summary>
public static class DocumentAssets
{
    private static readonly Lazy<byte[]> Mark = new(() => Read("brand/rowad-mark.png"));
    private static readonly Lazy<byte[]> Logo = new(() => Read("brand/rowad-logo.png"));
    private static readonly Lazy<byte[]> Faded = new(() => Read("brand/rowad-watermark.png"));
    private static readonly Lazy<byte[]> Letterhead = new(() => Read("brand/rowad-letterhead.png"));

    /// <summary>The square mark used in every page header.</summary>
    public static byte[] RowadMark => Mark.Value;

    public static byte[] RowadLogo => Logo.Value;

    /// <summary>LH: the default letterhead logo - <c>rowad-logo.png</c> recoloured navy (#0B3F52) on a transparent
    /// background, cropped to the drawing (386 × 591).</summary>
    public static byte[] RowadLetterhead => Letterhead.Value;

    /// <summary>The Excel sheet background (design B): the logo's mark in navy at about 7 % on a white 1500 × 1100 canvas,
    /// made from <c>rowad-logo.png</c>.</summary>
    public static byte[] RowadWatermark => Faded.Value;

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

    internal static Stream Open(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
}
