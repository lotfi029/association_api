using System.Runtime.CompilerServices;

// Finance.Application uses FinanceDbContext directly (no repository pattern) and needs
// Infrastructure-internal types the same way every other module's own Application project does.
[assembly: InternalsVisibleTo("Finance.Application")]
