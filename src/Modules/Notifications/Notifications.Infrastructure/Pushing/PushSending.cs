using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Sends the push that is due longest. No transaction and no connection is held while the push server is asked.</summary>
internal sealed class PushSending(
    NotificationsDbContext db, IPushSender sender, IKindRules kinds, MorningNews morningNews, PushSignal signal, TimeProvider timeProvider, ILogger<PushSending> logger)
{
    private static readonly PushMessage Trial = new("الإشعارات تعمل على هذا الجهاز.", "trial", null);

    /// <summary>Longer than one try: until then nobody else takes it, and after it one whose server stopped in the middle is sent again.</summary>
    private static readonly TimeSpan TakenFor = WebPushSender.Timeout * 3;

    /// <summary>False when none is due.</summary>
    public async Task<bool> SendNextAsync(CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset takenUntil = now + TakenFor;
        List<Guid> taken = await db.Database.SqlQuery<Guid>(
            $"""
            UPDATE ntf."Pushes" SET "Tries" = "Tries" + 1, "NextTryAtUtc" = {takenUntil}
            WHERE "Id" = (SELECT "Id" FROM ntf."Pushes" WHERE "NextTryAtUtc" <= {now} ORDER BY "NextTryAtUtc", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING "Id" AS "Value"
            """).ToListAsync(ct);
        if (taken is not [Guid id])
        {
            return false;
        }

        signal.Nudge(); // there may be more: another of the loop's senders looks
        Push? push = await db.Pushes.AsNoTracking().Include(p => p.Device).Include(p => p.Notification!.Matters)
            .SingleOrDefaultAsync(p => p.Id == id, ct);
        if (push is null)
        {
            return true; // its device or its notification went away in between
        }

        PushMessage? toSend = push.UntilUtc <= now ? null : await MessageOfAsync(push, ct);
        await EndAsync(id, toSend is { } message ? await TryAsync(push, message, ct) : PushEnd.Dropped, ct);
        return true;
    }

    private async Task<PushEnd> TryAsync(Push push, PushMessage message, CancellationToken ct)
    {
        string host = new Uri(push.Device.Endpoint).Host;
        try
        {
            int? status = await sender.SendAsync(new PushAddress(push.Device.Endpoint, push.Device.P256dh, push.Device.Auth), message, ct);
            if (status is >= 200 and < 300)
            {
                return PushEnd.Sent;
            }

            logger.LogError("The push server {Host} did not take a push: {Status}", host, status?.ToString() ?? "no answer");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Only its type: its text may hold the address or a key.
            logger.LogError("A push to {Host} could not be made: {Problem}", host, ex.GetType().Name);
        }

        return PushEnd.Failed;
    }

    /// <summary>Null when there is nothing to say any more.</summary>
    private async Task<PushMessage?> MessageOfAsync(Push push, CancellationToken ct) => push.What switch
    {
        PushWhat.Notification => MessageOf(push.Notification!),
        PushWhat.Morning => await morningNews.Of(push.SavedAtUtc).AsNoTracking().Include(n => n.Matters)
            .Where(n => n.EmployeeId == push.EmployeeId).ToListAsync(ct) switch
        {
            [] => null,
            [var only] => MessageOf(only),
            { Count: var count } => new PushMessage(
                // The mark is the push's own: with one for every morning, today's would take the place of yesterday's without a sound.
                $"لديك {ArabicCount.Of(count, "إشعار جديد", "إشعاران جديدان", "إشعارات جديدة", "إشعارًا جديدًا")}", push.Id.ToString(), null),
        },
        _ => Trial,
    };

    /// <summary>The title, and the notification's own id, which says nothing.</summary>
    private PushMessage MessageOf(Notification notification) =>
        new(kinds.PushTitleAr(notification, notification.Matters.Count), notification.Id.ToString(), notification.Id);

    private async Task EndAsync(Guid id, PushEnd end, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        await db.Pushes.Where(p => p.Id == id).ExecuteUpdateAsync(
            set => set.SetProperty(p => p.NextTryAtUtc, (DateTimeOffset?)null).SetProperty(p => p.EndedAtUtc, now).SetProperty(p => p.End, end), ct);
    }
}
