using System.IO.Compression;

namespace BuildingBlocks.Web.Files;

/// <summary>
/// Finance F3 (R12): the pure part of Hr's H13 upload check, promoted so every module's upload shares ONE magic-byte test -
/// a file whose bytes do not match its claimed extension (an <c>.exe</c> renamed <c>.pdf</c>) fails on content, not on the
/// extension string. Moved byte-for-byte from <c>Hr.Application.Features.Employees.FileValidation</c> (removed with HR
/// employee files, HR-REDESIGN); the size and extension limits stay settings-driven in each module (<c>hr.settings</c>, <c>fin.Settings</c>).
/// </summary>
public static class FileSignatures
{
    /// <summary>True when <paramref name="content"/> starts with the signature of <paramref name="extension"/>
    /// (<c>.pdf</c> <c>%PDF-</c>, <c>.jpg</c>/<c>.jpeg</c> <c>FF D8 FF</c>, <c>.png</c> the 8-byte PNG header). Any other
    /// extension never matches.
    /// <para>BS-A3 (beneficiary attachments, A2): <c>.webp</c> (<c>RIFF</c> … <c>WEBP</c>); <c>.doc</c>/<c>.xls</c> (the OLE
    /// compound-file header <c>D0 CF 11 E0 A1 B1 1A E1</c> - the two share it); <c>.docx</c>/<c>.xlsx</c> (a ZIP that holds
    /// <c>word/document.xml</c> / <c>xl/workbook.xml</c> - a bare ZIP or the other Office type does not match). The existing
    /// four cases are unchanged, and each module still decides which extensions it accepts.</para></summary>
    public static bool Matches(string extension, byte[] content) => extension switch
    {
        ".webp" => content.Length >= 12 && content[0] == 0x52 && content[1] == 0x49 && content[2] == 0x46 && content[3] == 0x46
            && content[8] == 0x57 && content[9] == 0x45 && content[10] == 0x42 && content[11] == 0x50,
        ".doc" or ".xls" => content.Length >= 8 && content[0] == 0xD0 && content[1] == 0xCF && content[2] == 0x11 && content[3] == 0xE0
            && content[4] == 0xA1 && content[5] == 0xB1 && content[6] == 0x1A && content[7] == 0xE1,
        ".docx" => ZipHolds(content, "word/document.xml"),
        ".xlsx" => ZipHolds(content, "xl/workbook.xml"),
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
        ".webp" => "image/webp",
        ".doc" => "application/msword",
        ".xls" => "application/vnd.ms-excel",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "application/octet-stream",
    };

    private static bool ZipHolds(byte[] content, string entryName)
    {
        if (content.Length < 4 || content[0] != 0x50 || content[1] != 0x4B || content[2] != 0x03 || content[3] != 0x04)
        {
            return false;
        }

        try
        {
            using var zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
            return zip.GetEntry(entryName) is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
