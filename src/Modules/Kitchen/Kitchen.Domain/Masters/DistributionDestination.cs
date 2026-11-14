using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Masters;

/// <summary>KV2 (BRD MD-1, K6): a place meals are sent to. Distributions keep a text copy of its name.</summary>
internal sealed class DistributionDestination : Entity, IAuditable
{
    private DistributionDestination()
    {
    }

    public DestinationType Type { get; private set; }
    public string NameAr { get; private set; } = null!;
    public string? Address { get; private set; }
    public string? Contact { get; private set; }

    public static Result<DistributionDestination> Create(DestinationType type, string nameAr, string? address, string? contact)
    {
        DistributionDestination d = new();
        Result set = d.Update(type, nameAr, address, contact);
        return set.IsFailure ? set.Error : d;
    }

    public Result Update(DestinationType type, string nameAr, string? address, string? contact)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (!Enum.IsDefined(type))
        {
            return DomainErrors.ValueInvalid;
        }

        Type = type;
        NameAr = nameAr.Trim();
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        Contact = string.IsNullOrWhiteSpace(contact) ? null : contact.Trim();
        return Result.Success();
    }

    public void SetActiveFlag(bool active) => SetActive(active);
}
