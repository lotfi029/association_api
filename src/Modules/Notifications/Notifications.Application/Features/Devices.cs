using System.Text;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Domain.Errors;
using Notifications.Infrastructure;
using Notifications.Infrastructure.Pushing;
using SharedKernel;

namespace Notifications.Application.Features;

internal sealed class RegisterDeviceValidator : AbstractValidator<RegisterDeviceCommand>
{
    private const string Failed = "تعذّر تفعيل الإشعارات. حاول مرة أخرى.";

    public RegisterDeviceValidator()
    {
        RuleFor(c => c.Endpoint).NotEmpty().WithMessage(Failed).MaximumLength(1000).WithMessage(Failed).Must(e => e is null || Ascii.IsValid(e)).WithMessage(Failed);
        RuleFor(c => c.P256dh).Must(k => PushOptions.IsBytes(k, 65)).WithMessage(Failed);
        RuleFor(c => c.Auth).Must(k => PushOptions.IsBytes(k, 16)).WithMessage(Failed);
    }
}

internal sealed class RegisterDeviceHandler(
    NotificationsDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, IOptions<PushOptions> options, ILogger<RegisterDeviceHandler> logger)
    : ICommandHandler<RegisterDeviceCommand, DeviceState>
{
    private const long LockKey = 0x4E54465044; // "NTFPD"

    public async Task<Result<DeviceState>> HandleAsync(RegisterDeviceCommand command, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(command.Endpoint, UriKind.Absolute, out Uri? server) || !PushServers.Accept(server, options.Value.ExtraOrigin))
        {
            // The host only: the rest of the address is the device's own.
            logger.LogWarning("A device was refused: {Host} is not one of the push servers we send to", server?.IdnHost);
            return NotificationErrors.PushAddressRefused;
        }

        var address = new PushAddress(command.Endpoint!, command.P256dh!, command.Auth!);
        // One at a time: two pages of one browser often start together, and both would add the device.
        await AdvisoryLock.AcquireXactAsync(db, [LockKey], ct);
        List<Device> known = await db.Devices.Include(d => d.Employees)
            .Where(d => d.Number == command.Number || d.Endpoint == address.Endpoint)
            .ToListAsync(ct);

        // By its number first. Another one with this address is the same browser, from before its storage was cleared.
        Device? device = known.Find(d => d.Number == command.Number) ?? known.FirstOrDefault();
        foreach (Device before in known.Where(d => d != device))
        {
            await db.Devices.Where(d => d.Id == before.Id).ExecuteDeleteAsync(ct);
        }

        if (device is null)
        {
            device = new Device(command.Number, address);
            db.Devices.Add(device);
        }
        else
        {
            device.IsNow(command.Number, address);
        }

        DeviceEmployee mine = device.TakenBy(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return new DeviceState(mine.IsOn);
    }
}

internal sealed class TurnDeviceValidator : AbstractValidator<TurnDeviceCommand>
{
    public TurnDeviceValidator() => RuleFor(c => c.IsOn).NotNull().WithMessage("حدد إن كانت الإشعارات تظهر على هذا الجهاز أم لا.");
}

internal sealed class TurnDeviceHandler(NotificationsDbContext db, ICurrentUser currentUser, PushHours hours, TimeProvider timeProvider) : ICommandHandler<TurnDeviceCommand>
{
    public async Task<Result> HandleAsync(TurnDeviceCommand command, CancellationToken ct = default)
    {
        var me = Guid.Parse(currentUser.UserId!);
        if (await db.MineAsync(command.Number, me, ct) is not { } mine)
        {
            return Result.Failure(NotificationErrors.DeviceNotFound);
        }

        if (mine.Turn(command.IsOn == true) && mine.IsOn)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            db.Pushes.Add(Push.Trial(mine.DeviceId, me, now, hours.TrialUntil(now)));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class PauseDeviceHandler(NotificationsDbContext db, ICurrentUser currentUser) : ICommandHandler<PauseDeviceCommand>
{
    public async Task<Result> HandleAsync(PauseDeviceCommand command, CancellationToken ct = default)
    {
        if (await db.MineAsync(command.Number, Guid.Parse(currentUser.UserId!), ct) is not { } mine)
        {
            return Result.Failure(NotificationErrors.DeviceNotFound);
        }

        mine.Pause();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class MyDevice
{
    /// <summary>What the person chose on the device, while it is theirs.</summary>
    public static Task<DeviceEmployee?> MineAsync(this NotificationsDbContext db, Guid number, Guid me, CancellationToken ct) =>
        db.Devices.Where(d => d.Number == number).SelectMany(d => d.Employees).SingleOrDefaultAsync(e => e.EmployeeId == me && e.IsOwner, ct);
}
