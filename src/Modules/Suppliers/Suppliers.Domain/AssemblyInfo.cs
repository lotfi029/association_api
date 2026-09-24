using System.Runtime.CompilerServices;

// Every type in Suppliers.Domain is internal - only Suppliers.Contracts is the module's public
// surface, matching Hr.Domain's/Inventory.Domain's own convention. Grants are to this module's
// own sibling projects only, never another module's.
[assembly: InternalsVisibleTo("Suppliers.Infrastructure")]
[assembly: InternalsVisibleTo("Suppliers.Application")]
