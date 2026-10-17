using SharedKernel;

namespace Beneficiaries.Domain;

/// <summary>BS-A2 (change #8): one of a beneficiary's case types - a beneficiary has 1..10 (the commands check it). A plain
/// link row keyed by both ids (no own id); <see cref="IAuditable"/>, so adding or removing a link is in the audit trail.
/// Changing a beneficiary's set removes and adds link rows - an assignment row, like a warehouse keeper's (RV3 INV-F14),
/// audited, never business data of its own.</summary>
internal sealed class BeneficiaryCaseType : IAuditable
{
    private BeneficiaryCaseType()
    {
    }

    private BeneficiaryCaseType(Guid beneficiaryId, Guid caseTypeId)
    {
        BeneficiaryId = beneficiaryId;
        CaseTypeId = caseTypeId;
    }

    public Guid BeneficiaryId { get; private set; }
    public Guid CaseTypeId { get; private set; }

    public static BeneficiaryCaseType Create(Guid beneficiaryId, Guid caseTypeId)
    {
        if (beneficiaryId == Guid.Empty || caseTypeId == Guid.Empty)
        {
            throw new ArgumentException("Both ids are required.");
        }

        return new BeneficiaryCaseType(beneficiaryId, caseTypeId);
    }
}
