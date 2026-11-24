using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Creates a group and makes the connected user its first member.
/// </summary>
public sealed class CreateGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups) : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "CREATE_GROUP";

    /// <summary>
    /// Validates the requester and creates the requested group.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        if (!connections.TryGetUsername(socket, out var username))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.NotConnected, "Connect before managing groups.", cancellationToken);
            return;
        }

        var groupName = request.GroupName?.Trim();
        if (string.IsNullOrWhiteSpace(groupName))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.GroupNameRequired, "Group name is required.", cancellationToken);
            return;
        }

        if (!groups.TryCreateGroup(groupName, username, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, errorCode, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(
            socket,
            new GroupMembershipResponse("GROUP_CREATED", groupName),
            cancellationToken);
    }

    /// <summary>
    /// Sends an ERROR response to this command's client.
    /// </summary>
    private Task<bool> SendErrorAsync(
        WebSocket socket,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        connections.SendJsonAsync(socket, new ErrorResponse(code, message), cancellationToken);
}
