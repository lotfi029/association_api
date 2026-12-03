using Kitchen.Contracts;

namespace Kitchen.Infrastructure.Access;

/// <summary><see cref="IKitchenContext"/>'s implementation. KST: no kitchen staff - every caller is all-kitchens.</summary>
internal sealed class KitchenContext : IKitchenContext
{
}
