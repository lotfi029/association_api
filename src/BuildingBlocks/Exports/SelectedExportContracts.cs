using FluentValidation;

namespace BuildingBlocks.Exports;

/// <summary>EXP-C: the chosen documents of one list, in one file. <c>pdf</c>: the document itself, each from a new page with the whole
/// letterhead; one that is not final is stamped «مسودة» or «ملغى». <c>xlsx</c>: one sheet with a row for each, for who holds the module's
/// <c>Reports.Export</c>. The order is the one asked for; one the caller may not open answers as if it were not there (404), and no file
/// is made. 1 to <see cref="MaxDocuments"/> documents.</summary>
public static class ExportLimits
{
    public const int MaxDocuments = 100;
}

public interface ISelectedExportQuery
{
    IReadOnlyList<Guid>? Ids { get; }

    /// <summary><c>pdf</c> | <c>xlsx</c>.</summary>
    string? Format { get; }
}

public sealed record ExportFile(byte[] Content, string ContentType, string FileName);

/// <summary>The body of every <c>POST …/export</c>.</summary>
public sealed record ExportRequest(IReadOnlyList<Guid>? Ids, string? Format);

public static class SelectedExportRules
{
    public static void Apply<T>(AbstractValidator<T> validator) where T : ISelectedExportQuery
    {
        validator.RuleFor(q => q.Ids).Must(ids => ids is { Count: > 0 } && ids.Distinct().Count() <= ExportLimits.MaxDocuments)
            .WithMessage($"اختر من مستند واحد إلى {ExportLimits.MaxDocuments} مستند.");
        validator.RuleFor(q => q.Format).Must(f => f is "pdf" or "xlsx").WithMessage("الصيغة: PDF أو Excel.");
    }
}
