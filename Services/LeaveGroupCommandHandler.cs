using System.Net.WebSockets;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Removes the connected user from a group.
/// </summary>
public sealed class LeaveGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups) : IMessageCommandHandler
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
        if (!connections.TryGetUsername(socket, out var username))
        {
            await SendErrorAsync(socket, "Connect before managing groups.", cancellationToken);
            return;
        }

        var groupName = request.GroupName?.Trim();
        if (string.IsNullOrWhiteSpace(groupName))
        {
            await SendErrorAsync(socket, "Group name is required.", cancellationToken);
            return;
        }

        if (!groups.TryLeaveGroup(groupName, username, out var error))
        {
            await SendErrorAsync(socket, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new GroupMembershipResponse("GROUP_LEFT", groupName),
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
}
