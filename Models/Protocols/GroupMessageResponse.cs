namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents a text message delivered to members of a group.
/// </summary>
public sealed class GroupMessageResponse(string sender, string groupName, string content)
{
    /// <summary>
    /// Gets the response type understood by protocol clients.
    /// </summary>
    public string Type => "GROUP_MESSAGE";

    /// <summary>
    /// Gets the username of the connected sender.
    /// </summary>
    public string Sender { get; } = sender;

    /// <summary>
    /// Gets the group receiving this message.
    /// </summary>
    public string GroupName { get; } = groupName;

    /// <summary>
    /// Gets the delivered text content.
    /// </summary>
    public string Content { get; } = content;
}
