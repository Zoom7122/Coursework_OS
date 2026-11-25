namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents the common envelope received from a WebSocket client.
/// </summary>
public sealed class ProtocolRequest
{
    public int Version { get; set; }
    public string? Type { get; set; }
    public Guid RequestId { get; set; }
    public ProtocolPayload Payload { get; set; } = null!;
}
