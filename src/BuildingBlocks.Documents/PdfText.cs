using System.Text;

namespace BuildingBlocks.Documents;

/// <summary>FC-FIX-1 (H4): the PDF draws only the embedded Tajawal + Inter subsets (system fonts are off), and QuestPDF
/// 2026.9 refuses a glyph it can't find. Text typed by users (a family name, a note, an attachment title) can carry an
/// emoji pasted from a chat, a symbol or another script - so the whole model is cleaned once, before drawing: characters
/// outside the ranges the fonts cover are dropped (the DOCX keeps the original text; Word substitutes fonts itself).
/// <see cref="DocumentFonts"/> also turns the glyph check off, as the backstop for a character inside a kept range that a
/// subset still lacks (drawn as an empty box rather than a 500).</summary>
public static class PdfText
{
    public static DocumentModel Clean(DocumentModel model) => model with
    {
        Page = model.Page with
        {
            Title = Clean(model.Page.Title),
            Reference = CleanOrNull(model.Page.Reference),
            ExportNumber = Clean(model.Page.ExportNumber),
            FooterCodes = Clean(model.Page.FooterCodes),
            ConfidentialLine = Clean(model.Page.ConfidentialLine),
        },
        Blocks = [.. model.Blocks.Select(Clean)],
    };

    public static string Clean(string text)
    {
        if (string.IsNullOrEmpty(text) || text.All(Keep))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (Keep(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    /// <summary>Basic Latin + Latin-1 (incl. « » × ·), Latin Extended-A/B, Arabic, Arabic Supplement, Arabic Presentation
    /// Forms A and B, and General Punctuation (dashes, •, LRM/RLM and the bidi isolates). A surrogate (every emoji above
    /// U+FFFF) and anything else - dingbats, variation selectors, other scripts - is dropped.</summary>
    public static bool Keep(char ch) =>
        ch is '\n' or '\t'
        || ch is >= ' ' and <= 'ɏ'
        || ch is >= '؀' and <= 'ۿ'
        || ch is >= 'ݐ' and <= 'ݿ'
        || ch is >= 'ﭐ' and <= '﷿'
        || ch is >= 'ﹰ' and <= '﻿'
        || ch is >= ' ' and <= '⁯';

    private static string? CleanOrNull(string? text) => text is null ? null : Clean(text);

    private static DocBlock Clean(DocBlock block) => block switch
    {
        DocSection s => s with { Title = Clean(s.Title), Badge = CleanOrNull(s.Badge) },
        DocTitle t => t with { Text = Clean(t.Text), Badges = [.. t.Badges.Select(b => b with { Text = Clean(b.Text) })] },
        DocKeyValues kv => kv with { Pairs = [.. kv.Pairs.Select(p => (Clean(p.Key), Clean(p.Value)))] },
        DocTable tb => tb with
        {
            Columns = [.. tb.Columns.Select(c => c with { Header = Clean(c.Header) })],
            Rows = [.. tb.Rows.Select(r => (IReadOnlyList<string>)[.. r.Select(Clean)])],
            Footer = tb.Footer is null ? null : [.. tb.Footer.Select(Clean)],
            Empty = Clean(tb.Empty),
            Title = CleanOrNull(tb.Title),
        },
        DocText t => t with { Text = Clean(t.Text) },
        DocCards cards => cards with
        {
            Cards = [.. cards.Cards.Select(c => (Clean(c.Label), Clean(c.Value), c.Negative))],
            Details = cards.Details is null ? null : [.. cards.Details.Select(CleanOrNull)],
        },
        DocBox box => box with { Blocks = [.. box.Blocks.Select(Clean)] },
        DocColumns cols => cols with { Columns = [.. cols.Columns.Select(c => (IReadOnlyList<DocBlock>)[.. c.Select(Clean)])] },
        _ => block,
    };
}
