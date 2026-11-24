namespace MessagingServer.Models.Protocols;

/// <summary>
/// Represents a JSON command received from a WebSocket client.
/// </summary>
public sealed class ProtocolRequest
{
    /// <summary>
    /// Gets or sets the command name, such as CONNECT or SEND_MESSAGE.
    /// </summary>
    public string? Type { get; set; }

    /// <summary>
    /// Gets or sets the username requested during registration.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// Gets or sets the password supplied during connection.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets or sets the recipient username for a message command.
    /// </summary>
    public string? Recipient { get; set; }

    /// <summary>
    /// Gets or sets the group name for group commands.
    /// </summary>
    public string? GroupName { get; set; }

    /// <summary>
    /// Gets or sets the text content for a message command.
    /// </summary>
    public string? Content { get; set; }
}
