using System.ComponentModel.DataAnnotations;

namespace Hr.Infrastructure.Files;

/// <summary>
/// H13. CLAUDE.md's answered questions #4: server disk under a configured root, resolved once at
/// startup - not the source's own live-editable <c>Files.RootPath</c> Setting row. A filesystem
/// root is deployment configuration (which disk, which mount), not a business policy an HR admin
/// tunes at runtime - the same distinction B3 already draws for <c>JwtSettings:Key</c>. The
/// per-purpose size/extension limits below it in <see cref="Files"/> (Hr.Application) stay
/// Setting-table-driven, matching the source, because those genuinely are policy an admin might
/// reasonably change without a redeploy.
/// </summary>
internal sealed class FileStorageOptions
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
