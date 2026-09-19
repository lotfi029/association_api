namespace Hr.Domain.Identity;

/// <summary>
/// Display-only, derived from <see cref="EgyptianNationalId"/>'s digit 13 and shown as a caption
/// next to National ID (FR-EMP-001). No backing column - nothing persists it.
/// </summary>
internal enum Gender : byte
{
    Male = 1,
    Female = 2,
}
