using System.Net.WebSockets;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Confirms that a registered WebSocket connection is still responsive.
/// </summary>
public sealed class PingCommandHandler(ConnectionManager connections, UserActionLogger actionLogger)
    : IMessageCommandHandler
{
    public string CommandType => "PING";

    /// <summary>
    /// Returns a correlated PONG for registered clients or an error before registration.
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
                    new ErrorResponse(ProtocolErrorCodes.NotConnected, "Connect before sending a ping.")),
                cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("PONG", request.RequestId, new
            {
                serverTime = DateTime.UtcNow,
                userReuestId = request.RequestId.ToString()
            }),
            cancellationToken);
    }
}
