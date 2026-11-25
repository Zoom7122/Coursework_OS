using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Forwards a text message to the active members of a group.
/// </summary>
public sealed class SendGroupMessageCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "SEND_GROUP_MESSAGE";

    /// <summary>
    /// Validates membership and sends the message to each online group member.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        var isConnected = connections.TryGetUsername(socket, out var sender);
        await actionLogger.LogCommandAsync(
            isConnected ? sender : "unauthenticated",
            CommandType,
            request,
            cancellationToken);

        if (!isConnected)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.NotConnected, "Connect before sending messages.", cancellationToken);
            return;
        }

        var groupName = request.Payload.GroupName?.Trim();
        if (string.IsNullOrWhiteSpace(groupName))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.GroupNameRequired, "Group name is required.", cancellationToken);
            return;
        }

        if (request.Payload.Content is null)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.ContentRequired, "Content is required.", cancellationToken);
            return;
        }

        if (!groups.TryGetMembers(groupName, sender, out var members, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        await SendToMembersAsync(
            members,
            new ProtocolEnvelope("GROUP_MESSAGE", null, new GroupMessageResponse(sender, groupName, request.Payload.Content)),
            cancellationToken);
    }

    /// <summary>
    /// Sends the group message to every member with an active WebSocket.
    /// </summary>
    private async Task SendToMembersAsync(
        IReadOnlyList<string> members,
        ProtocolEnvelope message,
        CancellationToken cancellationToken)
    {
        foreach (var member in members)
        {
            if (connections.TryGetConnection(member, out var recipientSocket))
            {
                await connections.SendJsonAsync(recipientSocket, message, cancellationToken);
            }
        }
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
