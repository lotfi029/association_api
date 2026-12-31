using BuildingBlocks.Messaging;

namespace Notifications.Contracts;

/// <summary>Whether the device shows the caller's notifications.</summary>
public sealed record DeviceState(bool IsOn);

/// <summary>A page of the caller has started on this device: it is theirs from now on. <see cref="Number"/> is the random number the browser
/// keeps; the rest is what the browser gives to be reached at, which it may have renewed.</summary>
public sealed record RegisterDeviceCommand(Guid Number, string? Endpoint, string? P256dh, string? Auth) : ICommand<DeviceState>, IQuietCommand;

/// <summary>For the caller on this device alone. On: the trial push is sent at once, unless it was on already.</summary>
public sealed record TurnDeviceCommand(Guid Number, bool? IsOn) : ICommand, IQuietCommand;

/// <summary>The caller leaves this device by the sign-out button: nothing is sent there for them until their page starts there again.</summary>
public sealed record PauseDeviceCommand(Guid Number) : ICommand, IQuietCommand;
