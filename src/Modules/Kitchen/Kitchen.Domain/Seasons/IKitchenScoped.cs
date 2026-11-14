namespace Kitchen.Domain.Seasons;

/// <summary>KV2: every new kitchen header carries its kitchen and a non-null season (BRD G-5, P7) - one
/// <c>ApplyKitchenScope</c> overload narrows them all.</summary>
internal interface IKitchenScoped
{
    Guid KitchenId { get; }

    Guid SeasonId { get; }
}
