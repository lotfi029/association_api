namespace BuildingBlocks.Documents;

/// <summary>FC A5: one export as format-neutral blocks. A template (the dossier, the case-study form) builds this once;
/// <see cref="PdfDocumentRenderer"/> and <see cref="DocxDocumentRenderer"/> draw it - so the PDF and the DOCX carry the
/// same strings in the same order by construction.</summary>
public sealed record DocumentModel(PdfPageInfo Page, IReadOnlyList<DocBlock> Blocks);

public abstract record DocBlock;

/// <summary>A numbered (or plain, when <see cref="Number"/> is null) section title, with an optional red badge.</summary>
public sealed record DocSection(int? Number, string Title, string? Badge = null) : DocBlock;

/// <summary>The big title line with coloured badges (the family name, its status, «يتضمن بيانات صحية»).</summary>
public sealed record DocTitle(string Text, IReadOnlyList<DocBadge> Badges) : DocBlock;

public sealed record DocBadge(string Text, string Color);

public sealed record DocKeyValues(IReadOnlyList<(string Key, string Value)> Pairs, int Columns = 2) : DocBlock;

/// <summary><see cref="Title"/> stands over the table and never ends a page without it. <see cref="SmallWhenWide"/>: the text of a PDF
/// table of 8 columns or more is smaller, as on the printed page of the web (association_docs#260).</summary>
public sealed record DocTable(
    IReadOnlyList<PdfColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<string>? Footer = null,
    string Empty = PdfBlocks.Empty, string? Title = null, bool SmallWhenWide = false) : DocBlock;

public enum DocTextStyle
{
    Normal,
    Bold,
    Note,
    Small,
    Center,
}

public sealed record DocText(string Text, DocTextStyle Style = DocTextStyle.Normal) : DocBlock;

/// <summary><see cref="Details"/>: a small line under the value of each card, in the cards' order.</summary>
public sealed record DocCards(
    IReadOnlyList<(string Label, string Value, bool Negative)> Cards, IReadOnlyList<string?>? Details = null) : DocBlock;

/// <summary>A bordered group (one need: its heading, lines and documents).</summary>
public sealed record DocBox(IReadOnlyList<DocBlock> Blocks) : DocBlock;

/// <summary>Side-by-side columns (the researcher / reviewer notes and signatures).</summary>
public sealed record DocColumns(IReadOnlyList<IReadOnlyList<DocBlock>> Columns) : DocBlock;

/// <summary>Checkbox markers that exist in the embedded fonts (no ☑/☐ glyph in the OFL subsets - RUN-STATE D-12).</summary>
public static class DocMarks
{
    public const string Checked = "[×]";
    public const string Unchecked = "[  ]";

    public static string Box(bool on) => on ? Checked : Unchecked;

    /// <summary>«[×] شقة   [  ] منزل …» - each option with its box.</summary>
    public static string Choices(IEnumerable<(string Label, bool On)> options) => string.Join("   ", options.Select(o => $"{Box(o.On)} {o.Label}"));
}
