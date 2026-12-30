namespace Notifications.Infrastructure.Check;

/// <summary>What the check must know of the kinds. They are described in Notifications.Application, which references this project.</summary>
internal interface IKindRules
{
    /// <summary>The kinds that only inform: nothing waits in them.</summary>
    int[] OnlyInform { get; }

    /// <summary>The kinds whose records are never told together: each is a notification of its own.</summary>
    int[] OneEach { get; }
}
