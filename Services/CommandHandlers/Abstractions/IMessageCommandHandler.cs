using System.Net.WebSockets;
using System.Text.Json;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services.CommandHandlers.Abstractions;

/// <summary>
/// Handles one command from the WebSocket messaging protocol.
/// </summary>
public interface IMessageCommandHandler
{
    /// <summary>
    /// Gets the protocol command handled by this implementation.
    /// </summary>
    string CommandType { get; }

    /// <summary>
    /// Applies the command to the current client connection.
    /// </summary>
    Task HandleAsync(
        WebSocket socket,
        ProtocolRequest<JsonElement> request,
        CancellationToken cancellationToken);
}
