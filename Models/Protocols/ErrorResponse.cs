namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents an error returned by the WebSocket protocol.
/// </summary>
public sealed class ErrorResponse(string message)
{
    /// <summary>
    /// Gets the response type understood by protocol clients.
    /// </summary>
    public string Type => "ERROR";

    /// <summary>
    /// Gets the human-readable error description.
    /// </summary>
    public string Message { get; } = message;
}
