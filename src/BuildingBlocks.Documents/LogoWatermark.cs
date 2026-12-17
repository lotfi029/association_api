using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>WM (2026-12-17, owner pick A): the logo itself is the watermark - the organisation's logo, centred, large and
/// very faint, on every PDF and Word page and behind every Excel sheet. One routine turns any logo (the default letterhead
/// logo, an uploaded PNG or JPEG) into a navy silhouette at <see cref="Opacity"/> on a transparent background:
/// <list type="bullet">
/// <item>an SVG filter turns each pixel's darkness into alpha (white → transparent, so a JPEG's white background goes away),
/// keeps the logo's own transparency and paints it <see cref="PdfTheme.Navy"/>;</item>
/// <item>QuestPDF (its own Skia, no new dependency) rasterises it with <c>UseTransparentBackground</c> into an RGBA PNG.</item>
/// </list>
/// The result is cached per logo (SHA-256), so a saved logo is faded once per process. A logo whose size can't be read
/// gets no watermark (null) - never a failed export.</summary>
public static class LogoWatermark
{
    /// <summary>The watermark's strength: navy at 7 %, the same as the old name watermark.</summary>
    public const double Opacity = 0.07;

    /// <summary>The faded PNG's long side in pixels - sharp at the printed size (about 12 cm).</summary>
    private const int LongSide = 1400;

    /// <summary>The Excel sheet background's canvas (pixels): Excel tiles a background, so the faded logo sits centred on
    /// a white canvas larger than a screen of cells - one mark in view, never a pattern.</summary>
    private const int SheetWidth = 2400;
    private const int SheetHeight = 1600;

    /// <summary>The logo's long side on the sheet canvas.</summary>
    private const int SheetLongSide = 900;

    private static readonly ConcurrentDictionary<string, byte[]?> Cache = new(StringComparer.Ordinal);

    /// <summary>The faded logo as a transparent PNG, or null when the logo's format or size can't be read.</summary>
    public static byte[]? Png(byte[] logo)
    {
        string key = Convert.ToHexString(SHA256.HashData(logo));
        return Cache.GetOrAdd(key, _ => Build(logo, null));
    }

    /// <summary>The Excel sheet background: the faded logo centred on a white <see cref="SheetWidth"/> ×
    /// <see cref="SheetHeight"/> canvas, or null when the logo can't be read.</summary>
    public static byte[]? SheetPng(byte[] logo)
    {
        string key = "sheet:" + Convert.ToHexString(SHA256.HashData(logo));
        return Cache.GetOrAdd(key, _ => Build(logo, (SheetWidth, SheetHeight)));
    }

    /// <summary>The faded logo's pixel size (width, height), or null.</summary>
    public static (int Width, int Height)? Size(byte[] logo) => Png(logo) is { } png ? ImageInfo.Size(png) : null;

    private static byte[]? Build(byte[] logo, (int Width, int Height)? canvas)
    {
        if (ImageInfo.Size(logo) is not (int w, int h) || w <= 0 || h <= 0)
        {
            return null;
        }

        bool png = logo.Length > 4 && logo[0] == 0x89 && logo[1] == 0x50;
        bool jpeg = logo.Length > 2 && logo[0] == 0xFF && logo[1] == 0xD8;
        if (!png && !jpeg)
        {
            return null;
        }

        double scale = (double)(canvas is null ? LongSide : SheetLongSide) / Math.Max(w, h);
        int width = Math.Max(1, (int)Math.Round(w * scale));
        int height = Math.Max(1, (int)Math.Round(h * scale));
        (int pageWidth, int pageHeight) = canvas ?? (width, height);
        string svg = Svg(logo, png ? "image/png" : "image/jpeg", width, height, pageWidth, pageHeight, canvas is not null);

        DocumentFonts.EnsureRegistered();
        try
        {
            IDocument doc = Document.Create(c => c.Page(p =>
            {
                p.Size(pageWidth, pageHeight, Unit.Point);
                p.Margin(0);
                p.Content().Svg(svg);
            }));
            byte[] image = doc.GenerateImages(new ImageGenerationSettings
            {
                ImageFormat = ImageFormat.Png,
                RasterDpi = 72,
                UseTransparentBackground = canvas is null,
            }).First();
            return image;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The tint: alpha = (1 − luminance) × the logo's own alpha, colour = navy, the whole group at <see cref="Opacity"/>.</summary>
    private static string Svg(byte[] logo, string mime, int width, int height, int pageWidth, int pageHeight, bool white)
    {
        string w = width.ToString(CultureInfo.InvariantCulture);
        string h = height.ToString(CultureInfo.InvariantCulture);
        string pw = pageWidth.ToString(CultureInfo.InvariantCulture);
        string ph = pageHeight.ToString(CultureInfo.InvariantCulture);
        string x = ((pageWidth - width) / 2).ToString(CultureInfo.InvariantCulture);
        string y = ((pageHeight - height) / 2).ToString(CultureInfo.InvariantCulture);
        string background = white ? $"<rect width='{pw}' height='{ph}' fill='#FFFFFF'/>" : "";
        string opacity = Opacity.ToString("0.###", CultureInfo.InvariantCulture);
        return
            $"<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='{pw}' height='{ph}' viewBox='0 0 {pw} {ph}'>" + background +
            "<defs><filter id='t' x='0' y='0' width='100%' height='100%' color-interpolation-filters='sRGB'>" +
            "<feColorMatrix in='SourceGraphic' type='matrix' values='0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  -0.2126 -0.7152 -0.0722 0 1' result='ink'/>" +
            "<feComposite in='ink' in2='SourceAlpha' operator='in' result='mask'/>" +
            $"<feFlood flood-color='{PdfTheme.Navy}' result='navy'/>" +
            "<feComposite in='navy' in2='mask' operator='in'/>" +
            "</filter></defs>" +
            $"<g opacity='{opacity}'><image x='{x}' y='{y}' width='{w}' height='{h}' preserveAspectRatio='none' xlink:href='data:{mime};base64,{Convert.ToBase64String(logo)}' filter='url(#t)'/></g></svg>";
    }
}
