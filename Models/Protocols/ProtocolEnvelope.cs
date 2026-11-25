namespace MessagingServer.Models.Protocols;

/// <summary>
/// Wraps every server response in the versioned messaging protocol.
/// </summary>
public sealed class ProtocolEnvelope(string type, Guid? requestId, object payload)
{
    public const int CurrentVersion = 1;

    public int Version => CurrentVersion;
    public string Type { get; } = type;
    public Guid? RequestId { get; } = requestId;
    public object Payload { get; } = payload;
}
