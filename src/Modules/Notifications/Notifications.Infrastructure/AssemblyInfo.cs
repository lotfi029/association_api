using System.Runtime.CompilerServices;

// Notifications.Application uses NotificationsDbContext directly (no repository pattern).
[assembly: InternalsVisibleTo("Notifications.Application")]
[assembly: InternalsVisibleTo("Notifications.Domain.Tests")]
