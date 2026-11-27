using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Users;

/// <summary>
/// Creates an in-memory user account without opening a session.
/// </summary>
public sealed class CreateUserCommandHandler(
    ConnectionManager connections,
    InMemoryUserStore users,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<CreateUserPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "CREATE_USER";

    /// <summary>
    /// Validates new credentials, stores a salted password hash, and confirms the username.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<CreateUserPayload> request,
        CancellationToken cancellationToken)
    {
        var isConnected = Connections.TryGetUsername(socket, out var connectedUsername);
        var username = request.Payload.Username?.Trim();
        await actionLogger.LogCommandAsync(
            isConnected ? connectedUsername : username ?? "unauthenticated",
            CommandType,
            request,
            cancellationToken);

        if (isConnected)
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

        if (!users.TryCreateUser(username, request.Payload.Password))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.UsernameTaken, "Username is already registered.", cancellationToken);
            return;
        }

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("USER_CREATED", request.RequestId, new { username }),
            cancellationToken);
    }

    /// <summary>
    /// Sends an ERROR response to this command's client.
    /// </summary>
    private Task<bool> SendErrorAsync(
        WebSocket socket, Guid requestId, string code, string message, CancellationToken cancellationToken) =>
        Connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);
}
