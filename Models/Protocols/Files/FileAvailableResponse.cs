namespace MessagingServer.Models.Protocols;

/// <summary>
/// Describes a file that the server made available to one or more online recipients.
/// </summary>
public sealed record FileAvailableResponse(
    Guid MessageId,
    Guid FileId,
    MessageSender Sender,
    string FileName,
    long SizeBytes,
    string ContentType,
    string DownloadUrl,
    DateTimeOffset SentAt,
    string Caption,
    string DeliveryMode,
    Guid? GroupId);
