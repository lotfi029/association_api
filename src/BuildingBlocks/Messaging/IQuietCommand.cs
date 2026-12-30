namespace BuildingBlocks.Messaging;

/// <summary>A command whose save changes nothing that another part of the system waits for, such as marking a notification read:
/// <see cref="SaveSignal"/> says nothing after it.</summary>
public interface IQuietCommand : ICommand;
