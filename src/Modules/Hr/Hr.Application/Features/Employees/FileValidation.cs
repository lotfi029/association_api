using System.Globalization;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// H13's purpose-specific checks, run on already-fully-read bytes (the endpoint's own bounded,
/// chunked copy has already enforced the outer hard cap by the time a handler sees them - see
/// <c>BuildingBlocks.Web.Files.BoundedStreamReader</c>, promoted there at N7 for Inventory's own
/// proof-of-receipt upload to share). Confirmed against Association's real
/// <c>EmployeeFileService.cs</c>/<c>FileStorage.cs</c> by a dedicated H13 research pass, not
/// assumed from the FR docs:
/// <list type="bullet">
/// <item>Profile-image extensions (.jpg/.jpeg/.png) are a hardcoded allow-list in the source, NOT
/// Setting-table-driven - only the max size is. This port matches that split exactly.</item>
/// <item>Contract extensions AND max size both come from <c>Setting</c> rows.</item>
/// <item>Both purposes get a magic-byte signature check against the claimed extension - real,
/// load-bearing source code (<c>FileStorage.cs</c>) that neither FR-EMP-002/003 nor FR §21
/// mention at all; ported anyway because skipping it would silently drop a real security check.</item>
/// </list>
/// Duplicated settings-reading helpers rather than sharing <c>PasswordComplexity.cs</c>'s own -
/// matches this module's already-established precedent (H7/H12) of a small, contained duplication
/// over touching an unrelated, already-verified feature for no functional benefit.
/// </summary>
internal static class FileValidation
{
    private static readonly string[] ProfileImageExtensions = [".jpg", ".jpeg", ".png"];

    public static async Task<Result> ValidateProfileImageAsync(HrDbContext db, string extension, byte[] content, CancellationToken ct)
    {
        if (content.Length == 0)
        {
            return Result.Failure(EmployeeErrors.EmptyFile);
        }

        if (!ProfileImageExtensions.Contains(extension))
        {
            return Result.Failure(EmployeeErrors.ExtensionNotAllowed);
        }

        int maxMb = await ReadIntSettingAsync(db, SettingKeys.FilesProfileImageMaxMb, 2, ct);
        if (content.LongLength > maxMb * 1024L * 1024L)
        {
            return Result.Failure(EmployeeErrors.ProfileImageTooLarge);
        }

        return MatchesSignature(extension, content) ? Result.Success() : Result.Failure(EmployeeErrors.ContentMismatch);
    }

    public static async Task<Result> ValidateContractAsync(HrDbContext db, string extension, byte[] content, CancellationToken ct)
    {
        if (content.Length == 0)
        {
            return Result.Failure(EmployeeErrors.EmptyFile);
        }

        string allowedRaw = await ReadStringSettingAsync(db, SettingKeys.FilesAllowedExtensions, ".pdf,.jpg,.jpeg,.png", ct);
        string[] allowed = allowedRaw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!allowed.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return Result.Failure(EmployeeErrors.ExtensionNotAllowed);
        }

        int maxMb = await ReadIntSettingAsync(db, SettingKeys.FilesMaxSizeMb, 10, ct);
        if (content.LongLength > maxMb * 1024L * 1024L)
        {
            return Result.Failure(EmployeeErrors.ContractTooLarge);
        }

        return MatchesSignature(extension, content) ? Result.Success() : Result.Failure(EmployeeErrors.ContentMismatch);
    }

    /// <summary>Server-determined, never the client's multipart <c>Content-Type</c> header - the
    /// extension has already passed the allow-list and signature checks by the time this is
    /// called.</summary>
    public static string ContentTypeFor(string extension) => extension switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };

    private static bool MatchesSignature(string extension, byte[] content) => extension switch
    {
        ".pdf" => content.Length >= 5 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46 && content[4] == 0x2D,
        ".jpg" or ".jpeg" => content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF,
        ".png" => content.Length >= 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47
            && content[4] == 0x0D && content[5] == 0x0A && content[6] == 0x1A && content[7] == 0x0A,
        _ => false,
    };

    /// <summary>FIX-9: <c>CultureInfo.InvariantCulture</c> - settings are written by
    /// <c>int.ToString()</c> (invariant), but the request culture defaults to <c>ar</c> (B3), so
    /// an unqualified <c>TryParse</c> reads under Arabic number formatting. See
    /// <c>LeavePolicyValidation</c>'s own identical fix for the full reasoning.</summary>
    private static async Task<int> ReadIntSettingAsync(HrDbContext db, string key, int fallback, CancellationToken ct)
    {
        Setting? setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
        return setting is not null && int.TryParse(setting.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;
    }

    private static async Task<string> ReadStringSettingAsync(HrDbContext db, string key, string fallback, CancellationToken ct)
    {
        Setting? setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
        return setting?.Value ?? fallback;
    }
}
