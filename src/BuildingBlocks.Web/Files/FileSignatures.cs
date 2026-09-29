namespace BuildingBlocks.Web.Files;

/// <summary>
/// Finance F3 (R12): the pure part of Hr's H13 upload check, promoted so every module's upload shares ONE magic-byte test -
/// a file whose bytes do not match its claimed extension (an <c>.exe</c> renamed <c>.pdf</c>) fails on content, not on the
/// extension string. Moved byte-for-byte from <c>Hr.Application.Features.Employees.FileValidation</c> (which now delegates
/// here); the size and extension limits stay settings-driven in each module (<c>hr.settings</c>, <c>fin.Settings</c>).
/// </summary>
public static class FileSignatures
{
    /// <summary>True when <paramref name="content"/> starts with the signature of <paramref name="extension"/>
    /// (<c>.pdf</c> <c>%PDF-</c>, <c>.jpg</c>/<c>.jpeg</c> <c>FF D8 FF</c>, <c>.png</c> the 8-byte PNG header). Any other
    /// extension never matches.</summary>
    public static bool Matches(string extension, byte[] content) => extension switch
    {
        ".pdf" => content.Length >= 5 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46 && content[4] == 0x2D,
        ".jpg" or ".jpeg" => content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF,
        ".png" => content.Length >= 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47
            && content[4] == 0x0D && content[5] == 0x0A && content[6] == 0x1A && content[7] == 0x0A,
        _ => false,
    };

    /// <summary>Server-determined, never the client's multipart <c>Content-Type</c> header.</summary>
    public static string ContentTypeFor(string extension) => extension switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };
}
