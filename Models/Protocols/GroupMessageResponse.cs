namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents a text message delivered to members of a group.
/// </summary>
public sealed record GroupMessageResponse(
    Guid MessageId,
    MessageSender Sender,
    Guid GroupId,
    string ContentType,
    string Content,
    DateTime SentAt);
