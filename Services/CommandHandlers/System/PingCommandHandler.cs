using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.System;

/// <summary>
/// Confirms that a registered WebSocket connection is still responsive.
/// </summary>
public sealed class PingCommandHandler(ConnectionManager connections, UserActionLogger actionLogger)
    : TypedMessageCommandHandler<EmptyProtocolPayload>(connections)
{
    public override string CommandType => "PING";

    /// <summary>
    /// Returns a correlated PONG for registered clients or an error before registration.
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
                    new ErrorResponse(ProtocolErrorCodes.NotConnected, "Connect before sending a ping.")),
                cancellationToken);
            return;
        }

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("PONG", request.RequestId, new
            {
                serverTime = DateTime.UtcNow,
                userReuestId = request.RequestId.ToString()
            }),
            cancellationToken);
    }
}
