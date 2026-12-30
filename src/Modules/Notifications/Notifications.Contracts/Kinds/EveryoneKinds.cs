namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of everyone, by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class EveryoneKinds
{
    /// <summary>«مسودة لك بانتظار الإكمال»; told to the person who made it; the record is the draft.</summary>
    public const int Drafts = 39;
}
