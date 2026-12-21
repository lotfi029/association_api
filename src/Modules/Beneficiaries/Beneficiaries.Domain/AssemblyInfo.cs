using System.Runtime.CompilerServices;

// Every type in Beneficiaries.Domain is internal - only Beneficiaries.Contracts is the module's
// public surface, matching Hr.Domain's/Inventory.Domain's/Suppliers.Domain's own convention.
// Grants are to this module's own sibling projects only, never another module's.
[assembly: InternalsVisibleTo("Beneficiaries.Infrastructure")]
[assembly: InternalsVisibleTo("Beneficiaries.Application")]

// NWF N1: the domain unit tests (no database).
[assembly: InternalsVisibleTo("Beneficiaries.Domain.Tests")]
