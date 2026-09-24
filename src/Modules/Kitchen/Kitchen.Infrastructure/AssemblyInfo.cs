using System.Runtime.CompilerServices;

// Kitchen.Application uses KitchenDbContext directly (no repository pattern) and needs
// Infrastructure-internal types the same way every other module's own Application project does.
// Grant is to this module's own sibling project only.
[assembly: InternalsVisibleTo("Kitchen.Application")]
