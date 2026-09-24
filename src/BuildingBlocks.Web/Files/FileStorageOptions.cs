using System.ComponentModel.DataAnnotations;

namespace BuildingBlocks.Web.Files;

/// <summary>
/// H13. CLAUDE.md's answered questions #4: server disk under a configured root, resolved once at
/// startup - not a live-editable Setting row. A filesystem root is deployment configuration (which
/// disk, which mount), not a business policy an admin tunes at runtime - the same distinction B3
/// already draws for <c>JwtSettings:Key</c>. Promoted to BuildingBlocks.Web (N0.3) - every module
/// sharing <see cref="IFileStorage"/> shares this one configured root too.
/// </summary>
public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    [Required]
    public string RootPath { get; init; } = null!;

    /// <summary>The hard, outer HTTP-level cap - <c>FormOptions.MultipartBodyLengthLimit</c> and
    /// the endpoint's own chunked-read guard both enforce this before any Setting-table policy is
    /// even read, so an oversized body is rejected without buffering it in full first.</summary>
    [Range(1, long.MaxValue)]
    public long MaxUploadBytes { get; init; } = 10 * 1024 * 1024;
}
