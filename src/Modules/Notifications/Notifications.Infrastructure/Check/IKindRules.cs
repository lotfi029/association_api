using Notifications.Domain;

namespace Notifications.Infrastructure.Check;

/// <summary>What the check and a push must know of the kinds. They are described in Notifications.Application, which references this project.</summary>
internal interface IKindRules
{
    /// <summary>The kinds that only inform: nothing waits in them.</summary>
    int[] OnlyInform { get; }

    /// <summary>The kinds whose records are never told together: each is a notification of its own.</summary>
    int[] OneEach { get; }

    /// <summary>The kinds that never reopen: a record that waits again is a new matter, however soon.</summary>
    int[] AlwaysNew { get; }

    /// <summary>A record of the kind asks for the permissions by which the kind is offered in «ما يصلني».</summary>
    bool Agrees(int kind, WhoMayAct who);

    /// <summary>What a push says of the notification, for so many records: its title, or less than that for some kinds.</summary>
    string PushTitleAr(Notification notification, int count);
}
