using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

/// <summary>FIX-K1: a generated sponsor letter - the bytes, their content type and the download name.</summary>
public sealed record SponsorLetterFile(byte[] Content, string ContentType, string FileName);

/// <summary>FIX-K1 «خطاب الكافل»: the letter to one line sponsor for a date range (D15), built from the production report of
/// that sponsor's lines. <c>Format</c> is <c>pdf</c> (default) or <c>docx</c>.</summary>
public sealed record GetSponsorLetterQuery(Guid SupplierId, DateOnly From, DateOnly To, string? Format) : IQuery<SponsorLetterFile>;
