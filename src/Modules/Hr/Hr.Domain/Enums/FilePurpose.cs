namespace Hr.Domain.Enums;

/// <summary>H13. Matches the two purposes this port stores files for - Association's own
/// <c>Purpose</c> discriminator on <c>shared.StoredFiles</c> has more values (e.g.
/// <c>LeaveAttachment</c>), all out of scope here.</summary>
internal enum FilePurpose
{
    ProfileImage = 0,
    Contract = 1,
}
