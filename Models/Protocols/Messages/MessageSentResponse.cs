namespace MessagingServer.Models.Protocols;

/// <summary>
/// Confirms that a text message was delivered and identifies its recipient.
/// </summary>
public sealed record MessageSentResponse(
    Guid MessageId,
    MessageRecipient? Recipient,
    DateTime SentAt);

/// <summary>
/// Identifies a message recipient by the active connection ID and username.
/// </summary>
public sealed record MessageRecipient(Guid UserId, string Username);
