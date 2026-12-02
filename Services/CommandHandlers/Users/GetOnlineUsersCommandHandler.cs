using System.Net.WebSockets;
using System.Text.Json;
using MessagingServer.Models.Protocols;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Users;

/// <summary>
/// Returns registered users whose WebSocket connections are currently open.
/// </summary>
public sealed class GetOnlineUsersCommandHandler(
    ConnectionManager connections,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<GetOnlineUsersPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "GET_ONLINE_USERS";

    /// <summary>
    /// Sends the connected-user list to the requesting registered client.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<GetOnlineUsersPayload> request,
        CancellationToken cancellationToken)
    {
        var connected = Connections.TryGetUser(socket, out var user);
        await actionLogger.LogCommandAsync(
            connected ? user.Username : "unauthenticated",
            CommandType,
            request,
            cancellationToken);

        if (!connected)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.NotConnected,
                "Connect before requesting online users.", cancellationToken);
            return;
        }

        if (request.Payload.Offset is not int offset || offset < 0 || !request.Payload.IsFieldsSpecified
            || !TryReadNameFilter(request.Payload.Fields, out var nameFilter))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload,
                "A non-negative offset and a valid name filter are required.", cancellationToken);
            return;
        }

        var users = Connections.GetOnlineUsers(user.UserId, nameFilter, offset);
        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("ONLINE_USERS_FOUND", request.RequestId, new OnlineUsersResponse(users)),
            cancellationToken);
    }

    /// <summary>
    /// Reads an optional name substring and rejects unsupported filter fields or value types.
    /// </summary>
    private static bool TryReadNameFilter(JsonElement? fields, out string? nameFilter)
    {
        nameFilter = null;
        if (fields is null || fields.Value.ValueKind == JsonValueKind.Null) return true;

        var value = fields.Value;
        if (value.ValueKind == JsonValueKind.String)
        {
            nameFilter = value.GetString();
            return true;
        }
        if (value.ValueKind != JsonValueKind.Object) return false;

        foreach (var field in value.EnumerateObject())
        {
            if (!field.Name.Equals("name", StringComparison.OrdinalIgnoreCase)) return false;
            if (field.Value.ValueKind == JsonValueKind.Null) continue;
            if (field.Value.ValueKind != JsonValueKind.String) return false;
            nameFilter = field.Value.GetString();
        }
        return true;
    }

    /// <summary>
    /// Sends a correlated error for a failed online-user request.
    /// </summary>
    private Task<bool> SendErrorAsync(
        WebSocket socket,
        Guid requestId,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        Connections.SendJsonAsync(
            socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)),
            cancellationToken);
}
