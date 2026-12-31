namespace BuildingBlocks.Messaging;

/// <summary>Marks a command (<see cref="ICommand"/> or <see cref="ICommand{TResponse}"/>) whose save changes nothing that another part of the system waits for, such as marking a notification read:
/// <see cref="SaveSignal"/> says nothing after it.</summary>
public interface IQuietCommand;
