namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents a text message delivered to its recipient.
/// </summary>
public sealed class NewMessageResponse(string sender, string content, bool isBroadcast = false)
{
    /// <summary>
    /// Gets the response type understood by protocol clients.
    /// </summary>
    public string Type => "NEW_MESSAGE";

    /// <summary>
    /// Gets the username of the connected sender.
    /// </summary>
    public string Sender { get; } = sender;

    /// <summary>
    /// Gets the delivered text content.
    /// </summary>
    public string Content { get; } = content;

    /// <summary>
    /// Gets whether this message was sent to every connected user.
    /// </summary>
    public bool IsBroadcast { get; } = isBroadcast;
}
