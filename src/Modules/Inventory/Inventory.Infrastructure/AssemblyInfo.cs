using System.Runtime.CompilerServices;

// Inventory.Application uses InventoryDbContext directly (no repository pattern) and needs
// Infrastructure-internal types the same way Hr.Application does. Same reasoning as
// Inventory.Domain's own AssemblyInfo.cs - grants to this module's own sibling project only.
[assembly: InternalsVisibleTo("Inventory.Application")]
