using System.Net.WebSockets;
using MessagingServer.Models;

namespace MessagingServer.Services;

/// <summary>
/// Registers a username for the current WebSocket connection.
/// </summary>
public sealed class ConnectCommandHandler(ConnectionManager connections)
    : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "CONNECT";

    /// <summary>
    /// Validates the requested username, registers it, and acknowledges success.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        var username = request.Username?.Trim();
        if (string.IsNullOrWhiteSpace(username))
        {
            await SendErrorAsync(socket, "Username is required.", cancellationToken);
            return;
        }

        if (!connections.TryRegister(username, socket, out var error))
        {
            await SendErrorAsync(socket, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new ConnectOkResponse(),
            cancellationToken);
    }

    /// <summary>
    /// Sends an ERROR response to this command's client.
    /// </summary>
    private Task<bool> SendErrorAsync(
        WebSocket socket,
        string message,
        CancellationToken cancellationToken) =>
        connections.SendJsonAsync(socket, new ErrorResponse(message), cancellationToken);
}
