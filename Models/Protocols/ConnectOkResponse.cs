namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents a successful connection registration response.
/// </summary>
public sealed class ConnectOkResponse
{
    /// <summary>
    /// Gets the response type understood by protocol clients.
    /// </summary>
    public string Type => "CONNECT_OK";
}
