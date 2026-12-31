using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Infrastructure.Pushing;

/// <summary>What the one push of a morning is about (association_docs#308): the new morning notifications and what came since the evening
/// before, without what is read or solved.</summary>
internal sealed class MorningNews(NotificationsDbContext db, IKindRules kinds, PushHours hours)
{
    /// <param name="morning">When the push was saved: at the check that told the morning notifications.</param>
    public IQueryable<Notification> Of(DateTimeOffset morning)
    {
        DateTimeOffset since = hours.EveningBefore(morning);
        int[] onlyInform = kinds.OnlyInform;
        return db.Notifications.Where(n => n.SentAtUtc >= since && n.SentAtUtc <= morning && n.ReadAtUtc == null
            && !onlyInform.Contains(n.Kind) && n.Matters.Any(l => l.Matter.SolvedAtUtc == null));
    }
}
