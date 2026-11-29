using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Users;

/// <summary>
/// Authenticates a stored username and registers the current WebSocket connection.
/// </summary>
public sealed class ConnectCommandHandler(
    ConnectionManager connections,
    InMemoryUserStore users,
    UserActionLogger actionLogger)
    : TypedMessageCommandHandler<ConnectPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "CONNECT";

    /// <summary>
    /// Validates the requested username, registers it, and acknowledges success.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<ConnectPayload> request,
        CancellationToken cancellationToken)
    {
        var payload = request.Payload;
        var username = payload.Username?.Trim();
        var alreadyConnected = Connections.TryGetUsername(socket, out var connectedUsername);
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

        if (string.IsNullOrEmpty(payload.Password))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.PasswordRequired, "Password is required.", cancellationToken);
            return;
        }

        if (!users.ValidateCredentials(username, payload.Password))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidCredentials, "Invalid username or password.", cancellationToken);
            await Connections.CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "Invalid credentials.", cancellationToken);
            return;
        }

        if (!Connections.TryRegister(username, socket, out var user, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("CONNECT_ACK", request.RequestId, new
            {
                userId = user!.UserId,
                username = user.Username,
                connectedAt = user.ConnectedAt,
                fileAccessToken = user.FileAccessToken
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
        Connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);

}
