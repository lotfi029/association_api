namespace Beneficiaries.Domain.Needs;

/// <summary>NWF migration (health rule F4): the id of a pre-NWF row that belonged to a sensitive (medical) need - the old
/// need, its lines and documents, their attachments, the family income / expense lines linked to such a line, and the
/// sponsorship needs tied to such a line (or to a line no longer found - fail closed). The migration fills this before it
/// wipes the old needs, because afterwards no link is left to tell those rows apart: the audit history, the money tab and
/// the SPN reads keep hiding them from a reader without Members.Health. Also written when a sensitive need is deleted
/// (<see cref="Of"/>): its own, its documents' and its money lines' ids, whose link the delete removes.</summary>
internal sealed class LegacySensitiveId
{
    private LegacySensitiveId()
    {
    }

    internal static LegacySensitiveId Of(Guid id) => new() { Id = id };

    public Guid Id { get; private set; }
}
