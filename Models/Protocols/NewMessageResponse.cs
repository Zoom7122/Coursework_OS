namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents the text message payload delivered to an active recipient.
/// </summary>
public sealed record NewMessageResponse(
    Guid MessageId,
    MessageSender Sender,
    string DeliveryMode,
    string ContentType,
    string Content,
    DateTime SentAt);

/// <summary>
/// Identifies a message sender by the connection ID and stable username.
/// </summary>
public sealed record MessageSender(Guid UserId, string Username);
