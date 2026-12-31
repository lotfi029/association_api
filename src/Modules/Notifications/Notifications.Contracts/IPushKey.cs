namespace Notifications.Contracts;

/// <summary>The public key a browser asks for before it takes a push (association_docs#306).</summary>
public interface IPushKey
{
    /// <summary>Null while the server has none: then nothing about push shows in the web.</summary>
    string? PublicKey { get; }
}
