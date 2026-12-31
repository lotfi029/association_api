using System.Runtime.CompilerServices;

// Only Notifications.Contracts is public. The grants name this module's own projects and tests.
[assembly: InternalsVisibleTo("Notifications.Infrastructure")]
[assembly: InternalsVisibleTo("Notifications.Application")]
[assembly: InternalsVisibleTo("Notifications.Domain.Tests")]
