using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Removes the connected user from a group.
/// </summary>
public sealed class LeaveGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "LEAVE_GROUP";

    /// <summary>
    /// Validates the requester and leaves the requested group.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        var isConnected = connections.TryGetUsername(socket, out var username);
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

        var groupName = request.Payload.GroupName?.Trim();
        if (string.IsNullOrWhiteSpace(groupName))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.GroupNameRequired, "Group name is required.", cancellationToken);
            return;
        }

        if (!groups.TryLeaveGroup(groupName, username, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("GROUP_LEFT", request.RequestId, new GroupMembershipResponse(groupName)),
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
