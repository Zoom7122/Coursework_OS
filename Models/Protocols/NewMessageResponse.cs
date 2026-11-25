namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents the text message payload delivered to an active recipient.
/// </summary>
public sealed record NewMessageResponse(
    Guid MessageId,
    Guid SenderId,
    string SenderUsername,
    string DeliveryMode,
    string ContentType,
    string Content,
    DateTime SentAt);
