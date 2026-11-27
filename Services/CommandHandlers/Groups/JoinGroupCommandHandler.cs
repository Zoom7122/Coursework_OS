using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Groups;

/// <summary>
/// Adds a connected user to an existing group.
/// </summary>
public sealed class JoinGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<JoinGroupPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "JOIN_GROUP";

    /// <summary>
    /// Validates the requester and joins the requested group.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<JoinGroupPayload> request,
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
        var groupId = payload.GroupId;
        if (groupId == Guid.Empty)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.GroupIdRequired, "Group ID is required.", cancellationToken);
            return;
        }

        if (!groups.TryJoinGroup(
            groupId,
            username,
            payload.Password,
            payload.IsPasswordSpecified,
            out var errorCode,
            out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("GROUP_JOINED", request.RequestId, new GroupMembershipResponse(groupId)),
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
