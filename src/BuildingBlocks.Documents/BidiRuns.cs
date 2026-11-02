using System.Text;
using DocumentFormat.OpenXml.Wordprocessing;

namespace BuildingBlocks.Documents;

/// <summary>FC A5: splits a mixed Arabic/Latin string into Word runs - an Arabic run is marked <c>w:rtl</c>, a Latin/digit
/// run is not - so codes (BEN_, NED_, EXP-), ids, dates and money keep their order inside right-to-left paragraphs.
/// Neutral characters (spaces, punctuation) join the run before them. The bidi isolates the PDF uses are dropped (Word
/// orders the runs itself); left-to-right marks are kept. Line breaks become <c>w:br</c>.</summary>
public static class BidiRuns
{
    public const string Font = "Arial";

    public static IEnumerable<Run> Build(string text, bool bold = false, string? color = null, int halfPoints = 18, bool italic = false)
    {
        string clean = text.Replace("⁦", "", StringComparison.Ordinal).Replace("⁩", "", StringComparison.Ordinal);
        string[] lines = clean.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0)
            {
                yield return new Run(new Break());
            }

            foreach ((string part, bool rtl) in Split(lines[li]))
            {
                yield return Make(part, rtl, bold, color, halfPoints, italic);
            }
        }
    }

    /// <summary>One run; the properties in the schema's order (rFonts, b, bCs, i, iCs, color, sz, szCs, rtl).</summary>
    public static Run Make(string text, bool rtl, bool bold, string? color, int halfPoints, bool italic = false)
    {
        var props = new RunProperties(new RunFonts { Ascii = Font, HighAnsi = Font, ComplexScript = Font, EastAsia = Font });
        if (bold)
        {
            props.Append(new Bold(), new BoldComplexScript());
        }

        if (italic)
        {
            props.Append(new Italic(), new ItalicComplexScript());
        }

        if (color is not null)
        {
            props.Append(new Color { Val = color.TrimStart('#') });
        }

        props.Append(new FontSize { Val = halfPoints.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            new FontSizeComplexScript { Val = halfPoints.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        if (rtl)
        {
            props.Append(new RightToLeftText());
        }

        return new Run(props, new Text(text) { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve });
    }

    /// <summary>The segments: an Arabic letter starts or continues an RTL run, a Latin letter or a digit an LTR run.</summary>
    public static IEnumerable<(string Text, bool Rtl)> Split(string text)
    {
        var buffer = new StringBuilder();
        bool? current = null;
        foreach (char ch in text)
        {
            bool? kind = IsArabic(ch) ? true : char.IsLetterOrDigit(ch) ? false : null;
            if (kind is bool k && current is bool c && k != c && buffer.Length > 0)
            {
                yield return (buffer.ToString(), c);
                buffer.Clear();
            }

            if (kind is not null)
            {
                current = kind;
            }

            buffer.Append(ch);
        }

        if (buffer.Length > 0)
        {
            yield return (buffer.ToString(), current ?? true);
        }
    }

    public static bool IsArabic(char ch) => ch is >= '؀' and <= 'ۿ' or >= 'ݐ' and <= 'ݿ' or >= 'ﭐ' and <= '﷿' or >= 'ﹰ' and <= '﻿';
}
