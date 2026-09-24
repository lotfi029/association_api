namespace BuildingBlocks.Web.Files;

/// <summary>Everything a caller needs to build its own file-metadata row (<c>RelativePath</c>,
/// <c>Sha256</c>) and to later call <see cref="IFileStorage.Commit"/> or
/// <see cref="IFileStorage.DeleteAsync"/>.</summary>
public readonly record struct PendingFileWrite(string RelativePath, string Sha256, string TempFullPath, string FinalFullPath);
