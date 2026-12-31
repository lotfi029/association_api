using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Sends the push that is due longest. No transaction and no connection is held while the push server is asked.</summary>
internal sealed class PushSending(
    NotificationsDbContext db, IPushSender sender, IKindRules kinds, PushReceiver receivers, MorningNews morningNews, PushHours hours, PushSignal signal, TimeProvider timeProvider,
    ILogger<PushSending> logger)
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
        Push? push = await db.Pushes.AsNoTracking().Include(p => p.Device).SingleOrDefaultAsync(p => p.Id == id, ct);
        if (push is null)
        {
            return true; // its device or its notification went away in between
        }

        if (push.UntilUtc > now && push.Device.Address is { } address && await MessageOfAsync(push, now, ct) is { } message)
        {
            await TryAsync(push, address, message, ct);
        }
        else
        {
            await EndAsync(id, PushEnd.Dropped, ct);
        }

        return true;
    }

    private async Task TryAsync(Push push, PushAddress address, PushMessage message, CancellationToken ct)
    {
        string host = new Uri(address.Endpoint).Host;
        PushAnswer answer;
        try
        {
            answer = await sender.SendAsync(address, message, push.Id.ToString("N"), push.UntilUtc - timeProvider.GetUtcNow(), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Only its type: its text may hold the address or a key.
            logger.LogError("A push to {Host} could not be made: {Problem}", host, ex.GetType().Name);
            await EndAsync(push.Id, PushEnd.Failed, ct);
            return;
        }

        switch (answer.Status)
        {
            case >= 200 and < 300:
                await EndAsync(push.Id, PushEnd.Sent, ct);
                break;
            case 404 or 410:
                // Unless its page gave a new address meanwhile.
                await db.Devices.Where(d => d.Id == push.DeviceId && d.Endpoint == address.Endpoint)
                    .ExecuteUpdateAsync(set => set.SetProperty(d => d.Endpoint, (string?)null), ct);
                logger.LogInformation("The push server {Host} knows a device no more ({Status}): its address is removed", host, answer.Status);
                await EndAsync(push.Id, PushEnd.DeviceGone, ct);
                break;
            case null or 429 or >= 500:
                await TryAgainAsync(push, answer, host, ct);
                break;
            default:
                // Our key, our request or the message is wrong, and it would be the next time too.
                logger.LogError("The push server {Host} refused a push: {Status}", host, answer.Status);
                await EndAsync(push.Id, PushEnd.Failed, ct);
                break;
        }
    }

    private async Task TryAgainAsync(Push push, PushAnswer answer, string host, CancellationToken ct)
    {
        string status = answer.Status?.ToString() ?? "no answer";
        // Also a trial, which goes at night when a person has just asked for it, is not tried again then.
        if (Push.TryAgainAt(push.Tries, timeProvider.GetUtcNow(), answer.TryAgainAt, push.UntilUtc) is not { } next || hours.IsNight(next))
        {
            logger.LogError("The push server {Host} did not take a push: {Status}. It is given up after {Tries} tries", host, status, push.Tries);
            await EndAsync(push.Id, PushEnd.Failed, ct);
            return;
        }

        logger.LogWarning("The push server {Host} did not take a push: {Status}. It is tried again at {Next}", host, status, next);
        await db.Pushes.Where(p => p.Id == push.Id).ExecuteUpdateAsync(set => set.SetProperty(p => p.NextTryAtUtc, next), ct);
    }

    /// <summary>Null when it is for nobody there any more, or there is nothing to say: much may have changed since it was saved.</summary>
    private async Task<PushMessage?> MessageOfAsync(Push push, DateTimeOffset now, CancellationToken ct)
    {
        if (await receivers.OfAsync(push, now, ct) is not { } receiver)
        {
            return null;
        }

        if (push.What == PushWhat.Trial)
        {
            return Trial;
        }

        IQueryable<Notification> about = push.What == PushWhat.Morning
            ? morningNews.Of(push.SavedAtUtc).Where(n => n.EmployeeId == push.EmployeeId)
            : db.Notifications.Where(n => n.Id == push.NotificationId && n.ReadAtUtc == null);
        List<Notification> unread = await about.AsNoTracking().Include(n => n.Matters).ThenInclude(l => l.Matter)
            .Where(n => !db.KindsOff.Any(k => k.EmployeeId == n.EmployeeId && k.Kind == n.Kind))
            .ToListAsync(ct);

        // As in the bell: a notification is what the person may act on in it now, and one with nothing left to do is «تم».
        Func<Matter, bool> mayAct = receiver.MayAct();
        (Notification Notification, Matter[] Matters)[] news =
        [
            .. unread.Select(n => (n, n.Matters.Select(l => l.Matter).Where(mayAct).ToArray())).Where(n => n.Item2.Any(m => m.SolvedAtUtc is null)),
        ];
        return news switch
        {
            [] => null,
            // The title, and the notification's own id, which says nothing.
            [var (only, matters)] => new PushMessage(kinds.PushTitleAr(only, matters.Length), only.Id.ToString(), only.Id),
            // The mark is the push's own: with one for every morning, today's would take the place of yesterday's without a sound.
            { Length: var count } => new PushMessage(
                $"لديك {ArabicCount.Of(count, "إشعار جديد", "إشعاران جديدان", "إشعارات جديدة", "إشعارًا جديدًا")}", push.Id.ToString(), null),
        };
    }

    private async Task EndAsync(Guid id, PushEnd end, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        await db.Pushes.Where(p => p.Id == id).ExecuteUpdateAsync(
            set => set.SetProperty(p => p.NextTryAtUtc, (DateTimeOffset?)null).SetProperty(p => p.EndedAtUtc, now).SetProperty(p => p.End, end), ct);
    }
}
