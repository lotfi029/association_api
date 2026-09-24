using System.Runtime.CompilerServices;

// Suppliers.Application uses SuppliersDbContext directly (no repository pattern) and needs
// Infrastructure-internal types the same way Hr.Application/Inventory.Application do. Same
// reasoning as Suppliers.Domain's own AssemblyInfo.cs - grants to this module's own sibling
// project only.
[assembly: InternalsVisibleTo("Suppliers.Application")]
