namespace BuildingBlocks.Documents;

/// <summary>FC A4: the export colours (the web's navy and teal tokens, printed). EXP-C: theme «الإطار» draws with lines, so
/// no table, card or box is filled and the watermark shows through all of them.</summary>
public static class PdfTheme
{
    public const string Navy = "#0B3F52";
    public const string Teal = "#0E7C86";
    public const string Ink = "#1F2A30";
    public const string Muted = "#566269";
    public const string Line = "#D5DDE1";
    /// <summary>The lines inside a ruled table.</summary>
    public const string Rule = "#AEBCC3";
    public const string Shade = "#F2F6F7";
    public const string Paper = "#FFFFFF";
    public const string Gold = "#B8862E";

    /// <summary>The stamp of a document that is not final: the danger red at about 22 % (#AARRGGBB).</summary>
    public const string StampInk = "#38B42318";

    public const string Danger = "#B42318";
    public const string Success = "#1E7B43";
    public const string Warning = "#B54708";
}
