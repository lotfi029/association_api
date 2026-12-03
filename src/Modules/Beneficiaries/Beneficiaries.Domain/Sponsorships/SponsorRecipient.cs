using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Sponsorships;

/// <summary>SPN-R: who a sponsor need is for - a family or a sponsor (a donor supplier), exactly one.</summary>
internal static class SponsorRecipient
{
    public static Result Check(Guid? familyId, Guid? recipientSupplierId)
    {
        bool family = familyId is { } f && f != Guid.Empty;
        bool sponsor = recipientSupplierId is { } r && r != Guid.Empty;
        return family == sponsor ? SponsorErrors.RecipientRequired : Result.Success();
    }
}
