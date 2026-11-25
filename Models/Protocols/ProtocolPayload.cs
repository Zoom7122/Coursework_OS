namespace MessagingServer.Models.Protocols;

/// <summary>
/// Contains the fields used by client commands inside the common envelope.
/// </summary>
public sealed class ProtocolPayload
{
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? RecipientId { get; set; }
    public string? DeliveryMode { get; set; }
    public string? ContentType { get; set; }
    public string? GroupName { get; set; }
    public string? Content { get; set; }
}
