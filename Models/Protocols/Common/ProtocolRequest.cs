namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents a protocol envelope with a payload type selected for one command.
/// </summary>
public sealed class ProtocolRequest<T>
{
    public int Version { get; set; }
    public string? Type { get; set; }
    public Guid RequestId { get; set; }
    public T Payload { get; set; } = default!;
}
