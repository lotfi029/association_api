using System.Collections.Concurrent;
using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>EXP-C (theme «الإطار», owner pick 2026-12-30): the watermark is the association's «رواد» lettering, large and
/// faint, on every PDF and Word page and behind every Excel sheet. It is made from the drawing
/// (<see cref="DocumentAssets.RowadLettering"/>, an SVG), so it is sharp at any size, painted <see cref="PdfTheme.Teal"/> at
/// <see cref="Opacity"/>. QuestPDF (its own Skia, no new dependency) draws it into a PNG, once per process.</summary>
public static class LogoWatermark
{
    /// <summary>The watermark's strength: teal at 11 %.</summary>
    public const double Opacity = 0.11;

    /// <summary>The drawing's own box (the SVG's viewBox).</summary>
    private const int BoxWidth = 280;
    private const int BoxHeight = 510;

    /// <summary>The faded PNG's height in pixels - sharp at the printed size (about 18 cm).</summary>
    private const int Height = 1700;

    /// <summary>The Excel sheet background's canvas (pixels): Excel tiles a background, so the lettering sits centred on
    /// a white canvas larger than a screen of cells - one mark in view, never a pattern.</summary>
    private const int SheetWidth = 2400;
    private const int SheetHeight = 1600;

    /// <summary>The lettering's height on the sheet canvas.</summary>
    private const int SheetMarkHeight = 900;

    private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.Ordinal);

    /// <summary>The faded lettering on a transparent ground.</summary>
    public static byte[] Png() => Cache.GetOrAdd("page", _ => Draw(Height * BoxWidth / BoxHeight, Height, Height, transparent: true));

    /// <summary>The Excel sheet background: the faded lettering centred on a white canvas.</summary>
    public static byte[] SheetPng() => Cache.GetOrAdd("sheet", _ => Draw(SheetWidth, SheetHeight, SheetMarkHeight, transparent: false));

    private static byte[] Draw(int width, int height, int markHeight, bool transparent)
    {
        DocumentFonts.EnsureRegistered();
        string svg = Svg(width, height, markHeight, transparent);
        IDocument doc = Document.Create(c => c.Page(p =>
        {
            p.Size(width, height, Unit.Point);
            p.Margin(0);
            p.Content().Svg(svg);
        }));
        return doc.GenerateImages(new ImageGenerationSettings
        {
            ImageFormat = ImageFormat.Png,
            RasterDpi = 72,
            UseTransparentBackground = transparent,
        }).First();
    }

    private static string Svg(int width, int height, int markHeight, bool transparent)
    {
        static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        double scale = (double)markHeight / BoxHeight;
        string x = N((width - BoxWidth * scale) / 2);
        string y = N((height - markHeight) / 2.0);
        string ground = transparent ? "" : $"<rect width='{width}' height='{height}' fill='#FFFFFF'/>";
        return $"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' viewBox='0 0 {width} {height}'>{ground}"
            + $"<path transform='translate({x} {y}) scale({N(scale)})' fill='{PdfTheme.Teal}' fill-opacity='{N(Opacity)}' fill-rule='evenodd' d='{DocumentAssets.RowadLetteringPath}'/></svg>";
    }
}
