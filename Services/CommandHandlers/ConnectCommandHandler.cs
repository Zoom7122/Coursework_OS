using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Registers a username for the current WebSocket connection.
/// </summary>
public sealed class ConnectCommandHandler(
    ConnectionManager connections,
    InMemoryUserStore users,
    UserActionLogger actionLogger)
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
        var username = request.Payload.Username?.Trim();
        var alreadyConnected = connections.TryGetUsername(socket, out var connectedUsername);
        var actor = alreadyConnected
            ? connectedUsername
            : string.IsNullOrWhiteSpace(username) ? "unauthenticated" : username;
        await actionLogger.LogCommandAsync(actor, CommandType, request, cancellationToken);

        if (alreadyConnected)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.AlreadyConnected, "This connection is already registered.", cancellationToken);
            return;
        }

        if (string.IsNullOrWhiteSpace(username))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidUsername, "Username is required.", cancellationToken);
            return;
        }

        if (string.IsNullOrEmpty(request.Payload.Password))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.PasswordRequired, "Password is required.", cancellationToken);
            return;
        }

        if (!users.ValidateCredentials(username, request.Payload.Password))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidCredentials, "Invalid username or password.", cancellationToken);
            await connections.CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "Invalid credentials.", cancellationToken);
            return;
        }

        if (!connections.TryRegister(username, socket, out var user, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("CONNECT_ACK", request.RequestId, new
            {
                userId = user!.UserId,
                username = user.Username,
                connectedAt = user.ConnectedAt
            }),
            cancellationToken);
    }

    /// <summary>
    /// Sends an ERROR response to this command's client.
    /// </summary>
    private Task<bool> SendErrorAsync(
        WebSocket socket,
        Guid requestId,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);

}
