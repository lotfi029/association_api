using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

/// <summary>FIX-K1: a generated sponsor letter - the bytes, their content type and the download name.</summary>
public sealed record SponsorLetterFile(byte[] Content, string ContentType, string FileName);

/// <summary>FIX-K1 «خطاب الكافل»: the letter to one season sponsor, built from the season report (the frozen snapshot of a closed
/// season, live before). <c>Format</c> is <c>pdf</c> (default) or <c>docx</c>.</summary>
public sealed record GetSponsorLetterQuery(Guid SeasonId, Guid SupplierId, string? Format) : IQuery<SponsorLetterFile>;
