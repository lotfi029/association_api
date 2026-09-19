using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Hr.Infrastructure.Files;

/// <summary>
/// H13. Writes to <c>&lt;root&gt;/HR/Employee/&lt;employeeId&gt;/&lt;guid&gt;.&lt;ext&gt;</c> (FR
/// §21, matching the source's real <c>FileStorage.cs</c> layout exactly, confirmed by research
/// rather than assumed). <c>employeeId</c> and the generated file name are the only path segments
/// derived from caller input, and neither is ever the client's original filename - path traversal
/// via a crafted upload name is structurally impossible, not merely validated against.
/// <para>
/// <b>No <c>RemoveAsync</c>/delete method exists here, deliberately</b> - BR-007 and the source's
/// own explicit design (<c>IFileStorage.RemoveAsync</c>'s doc comment: "never removes ... the file
/// from disk") mean nothing in this module ever calls <c>File.Delete</c>. A "remove" operation
/// soft-deletes the <c>EmployeeFile</c> row only (<see cref="Domain.Files.EmployeeFile.MarkRemoved"/>).
/// </para>
/// </summary>
internal sealed class FileStorage(IOptions<FileStorageOptions> options)
{
    public async Task<(string RelativePath, string Sha256)> SaveAsync(
        Guid employeeId, string extension, byte[] content, CancellationToken ct)
    {
        string root = Path.GetFullPath(options.Value.RootPath);
        string relativePath = Path.Combine("HR", "Employee", employeeId.ToString(), $"{Guid.NewGuid()}{extension}");
        string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));

        // Defense-in-depth (ported from the source's own 2026-09-10 review finding, FileStorage.cs)
        // even though employeeId/the generated name can never contain ".." - a resolved path that
        // somehow escapes the root is refused rather than trusted.
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved file path escapes the configured storage root.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, content, ct);

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        return (relativePath, sha256);
    }
}
