namespace MessagingServer.Models;

/// <summary>
/// Describes an uploaded file while it remains available in the current process.
/// </summary>
public sealed record StoredFileMetadata(
    Guid FileId,
    string StorageName,
    string FileName,
    string ContentType,
    long SizeBytes,
    string SenderUsername,
    string RecipientUsername,
    DateTimeOffset UploadedAt);
