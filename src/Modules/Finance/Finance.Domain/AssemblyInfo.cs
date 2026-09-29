using System.Runtime.CompilerServices;

// Every type in Finance.Domain is internal - only Finance.Contracts is the module's public surface,
// matching every other module's own convention. Grants are to this module's own sibling projects only.
[assembly: InternalsVisibleTo("Finance.Infrastructure")]
[assembly: InternalsVisibleTo("Finance.Application")]
