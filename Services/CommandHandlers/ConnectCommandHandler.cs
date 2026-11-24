using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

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
            await SendErrorAsync(socket, ProtocolErrorCodes.UsernameRequired, "Username is required.", cancellationToken);
            return;
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.PasswordRequired, "Password is required.", cancellationToken);
            return;
        }

        if (!users.ValidateCredentials(username, request.Password))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.InvalidCredentials, "Invalid username or password.", cancellationToken);
            await CloseRejectedConnectionAsync(socket, cancellationToken);
            return;
        }

        if (!connections.TryRegister(username, socket, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, errorCode, error, cancellationToken);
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
        string code,
        string message,
        CancellationToken cancellationToken) =>
        connections.SendJsonAsync(socket, new ErrorResponse(code, message), cancellationToken);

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
