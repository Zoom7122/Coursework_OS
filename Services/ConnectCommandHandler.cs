using System.Net.WebSockets;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Registers a username for the current WebSocket connection.
/// </summary>
public sealed class ConnectCommandHandler(
    ConnectionManager connections,
    InMemoryUserStore users)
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

        if (string.IsNullOrEmpty(request.Password))
        {
            await SendErrorAsync(socket, "Password is required.", cancellationToken);
            return;
        }

        if (!users.ValidateCredentials(username, request.Password))
        {
            await SendErrorAsync(socket, "Invalid username or password.", cancellationToken);
            await CloseRejectedConnectionAsync(socket, cancellationToken);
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

    /// <summary>
    /// Closes the WebSocket after the server rejects the supplied credentials.
    /// </summary>
    private static async Task CloseRejectedConnectionAsync(
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        if (socket.State != WebSocketState.Open)
        {
            return;
        }

        try
        {
            await socket.CloseAsync(
                WebSocketCloseStatus.PolicyViolation,
                "Invalid credentials.",
                cancellationToken);
        }
        catch (WebSocketException)
        {
            // The client may have closed the WebSocket while the rejection was sent.
        }
    }
}
