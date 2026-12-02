namespace MessagingServer.Models.Protocols;

/// <summary>
/// Carries text delivery settings for SEND_MESSAGE.
/// </summary>
public sealed class SendMessagePayload
{
    public string? RecipientId { get; set; }
    public string? DeliveryMode { get; set; }
    public string? ContentType { get; set; }
    public string? Content { get; set; }
}

/// <summary>
/// Selects a direct or group conversation and a page of its message history.
/// </summary>
public sealed class GetHistoryPayload
{
    public string? ConversationType { get; set; }
    public string? PeerUsername { get; set; }
    public Guid? GroupId { get; set; }
    public int? Offset { get; set; }
    public int? Limit { get; set; }
}
