using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Users;

/// <summary>
/// Ends a WebSocket session when its client requests disconnection.
/// </summary>
public sealed class DisconnectCommandHandler(ConnectionManager connections, UserActionLogger actionLogger)
    : TypedMessageCommandHandler<EmptyProtocolPayload>(connections)
{
    public override string CommandType => "DISCONNECT";

    /// <summary>
    /// Logs the request, unregisters the client, and initiates the WebSocket close handshake.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<EmptyProtocolPayload> request,
        CancellationToken cancellationToken)
    {
        var connected = Connections.TryGetUsername(socket, out var username);
        await actionLogger.LogCommandAsync(connected ? username : "unauthenticated", CommandType, request, cancellationToken);
        if (!connected)
        {
            await Connections.SendJsonAsync(
                socket,
                new ProtocolEnvelope("ERROR", request.RequestId,
                    new ErrorResponse(ProtocolErrorCodes.NotConnected, "Connect before disconnecting.")),
                cancellationToken);
            return;
        }

        await Connections.CloseAsync(socket, WebSocketCloseStatus.NormalClosure, "Client disconnected.", cancellationToken);
    }
}
