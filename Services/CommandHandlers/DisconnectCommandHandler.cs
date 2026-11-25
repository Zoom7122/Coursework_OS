using System.Net.WebSockets;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Ends a WebSocket session when its client requests disconnection.
/// </summary>
public sealed class DisconnectCommandHandler(ConnectionManager connections, UserActionLogger actionLogger)
    : IMessageCommandHandler
{
    public string CommandType => "DISCONNECT";

    /// <summary>
    /// Logs the request, unregisters the client, and initiates the WebSocket close handshake.
    /// </summary>
    public async Task HandleAsync(WebSocket socket, ProtocolRequest request, CancellationToken cancellationToken)
    {
        var connected = connections.TryGetUsername(socket, out var username);
        await actionLogger.LogCommandAsync(connected ? username : "unauthenticated", CommandType, request, cancellationToken);
        if (!connected)
        {
            await connections.SendJsonAsync(
                socket,
                new ProtocolEnvelope("ERROR", request.RequestId,
                    new ErrorResponse(ProtocolErrorCodes.NotConnected, "Connect before disconnecting.")),
                cancellationToken);
            return;
        }

        await connections.CloseAsync(socket, WebSocketCloseStatus.NormalClosure, "Client disconnected.", cancellationToken);
    }
}
