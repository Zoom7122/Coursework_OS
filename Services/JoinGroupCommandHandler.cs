using System.Net.WebSockets;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Adds a connected user to an existing group.
/// </summary>
public sealed class JoinGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups) : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "JOIN_GROUP";

    /// <summary>
    /// Validates the requester and joins the requested group.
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

        if (!groups.TryJoinGroup(groupName, username, out var error))
        {
            await SendErrorAsync(socket, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new GroupMembershipResponse("GROUP_JOINED", groupName),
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
