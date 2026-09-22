namespace SharedKernel;

/// <summary>
/// Display-only, derived from <see cref="EgyptianNationalId"/>'s digit 13 and shown as a caption
/// next to National ID (FR-EMP-001). No backing column - nothing persists it. Promoted to
/// SharedKernel alongside <see cref="EgyptianNationalId"/> (N0.2) - <see cref="NationalIdInfo"/>
/// is typed with this enum, and leaving it behind in Hr.Domain would create an illegal backward
/// reference from SharedKernel.
/// </summary>
public enum Gender : byte
{
    Male = 1,
    Female = 2,
}
