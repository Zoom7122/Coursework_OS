using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Creates a group and makes the connected user its first member.
/// </summary>
public sealed class CreateGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<CreateGroupPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "CREATE_GROUP";

    /// <summary>
    /// Validates the requester and creates a named group with a server-generated identifier.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<CreateGroupPayload> request,
        CancellationToken cancellationToken)
    {
        var isConnected = Connections.TryGetUsername(socket, out var username);
        await actionLogger.LogCommandAsync(
            isConnected ? username : "unauthenticated",
            CommandType,
            request,
            cancellationToken);

        if (!isConnected)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.NotConnected, "Connect before managing groups.", cancellationToken);
            return;
        }

        var payload = request.Payload;
        var groupName = payload.GroupName?.Trim();
        if (string.IsNullOrWhiteSpace(groupName))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "Group name is required.", cancellationToken);
            return;
        }

        if (payload.IsPrivate is not bool isPrivate)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "isPrivate is required.", cancellationToken);
            return;
        }

        if (isPrivate && (!payload.IsPasswordSpecified || string.IsNullOrEmpty(payload.Password)))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.GroupPasswordRequired, "Group password is required.", cancellationToken);
            return;
        }

        if (!isPrivate && (!payload.IsPasswordSpecified || payload.Password is not null))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "Password must be present and null for a public group.", cancellationToken);
            return;
        }

        var createdGroup = groups.CreateGroup(groupName, isPrivate, payload.Password, username);

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("GROUP_CREATED", request.RequestId, createdGroup),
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
