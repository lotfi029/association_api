using System.Runtime.CompilerServices;

// Every type in Kitchen.Domain is internal - only Kitchen.Contracts is the module's public
// surface, matching every other module's own convention (Hr.Domain/Inventory.Domain/
// Suppliers.Domain/Beneficiaries.Domain). Grants are to this module's own sibling projects only.
[assembly: InternalsVisibleTo("Kitchen.Infrastructure")]
[assembly: InternalsVisibleTo("Kitchen.Application")]
