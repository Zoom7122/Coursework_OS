using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Groups;

/// <summary>
/// Removes the connected user from a group.
/// </summary>
public sealed class LeaveGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<GroupIdPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "LEAVE_GROUP";

    /// <summary>
    /// Validates the requester and leaves the requested group.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<GroupIdPayload> request,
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

        var groupId = request.Payload.GroupId;
        if (groupId == Guid.Empty)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.GroupIdRequired, "Group ID is required.", cancellationToken);
            return;
        }

        if (!groups.TryLeaveGroup(groupId, username, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("GROUP_LEFT", request.RequestId, new GroupMembershipResponse(groupId)),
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
