using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>
/// FAM-A1 (plan §2.4): «سجل الأسرة» - one row per structural change on each family involved (a move writes one on each
/// side). Insert-only: the <c>FamiliesV1</c> migration adds the trigger that refuses UPDATE, DELETE and TRUNCATE, like
/// <c>fin.TransactionStatusHistory</c>. Not an <c>Entity</c> - no active flag, never updated. <see cref="Payload"/> is
/// jsonb: the member ids and numbers, the from/to head, the other family's id and number, relations before and after.
/// </summary>
internal sealed class FamilyEvent
{
    public const int ReasonTextMin = 3;
    public const int ReasonTextMax = 500;

    private FamilyEvent()
    {
    }

    public Guid Id { get; private set; }
    public Guid FamilyId { get; private set; }
    public FamilyEventKind Kind { get; private set; }
    public FamilyReasonKind ReasonKind { get; private set; }
    public string ReasonText { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public Guid? ActorId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static Result<FamilyEvent> Record(
        Guid familyId, FamilyEventKind kind, FamilyReasonKind reasonKind, string reasonText, string payloadJson, Guid? actorId,
        DateTime atUtc)
    {
        if (familyId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(reasonText))
        {
            return DomainErrors.EventReasonRequired;
        }

        if (DomainErrors.Blank(payloadJson))
        {
            return DomainErrors.EventPayloadRequired;
        }

        return new FamilyEvent
        {
            Id = Guid.CreateVersion7(),
            FamilyId = familyId,
            Kind = kind,
            ReasonKind = reasonKind,
            ReasonText = reasonText,
            Payload = payloadJson,
            ActorId = actorId,
            AtUtc = atUtc,
        };
    }
}
