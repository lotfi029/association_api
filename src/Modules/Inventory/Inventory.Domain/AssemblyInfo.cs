using System.Runtime.CompilerServices;

// Every type in Inventory.Domain is internal - only Inventory.Contracts is the module's public
// surface, matching Hr.Domain's own convention. Grants are to this module's own sibling projects
// only, never another module's.
[assembly: InternalsVisibleTo("Inventory.Infrastructure")]
[assembly: InternalsVisibleTo("Inventory.Application")]
