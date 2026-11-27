using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Groups;

/// <summary>
/// Forwards a text message to the active members of a group.
/// </summary>
public sealed class SendGroupMessageCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    MessageHistoryStore history,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<SendGroupMessagePayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "SEND_GROUP_MESSAGE";

    /// <summary>
    /// Validates membership and sends the message to each online group member.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<SendGroupMessagePayload> request,
        CancellationToken cancellationToken)
    {
        var isConnected = Connections.TryGetUser(socket, out var sender);
        await actionLogger.LogCommandAsync(
            isConnected ? sender.Username : "unauthenticated",
            CommandType,
            request,
            cancellationToken);

        if (!isConnected)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.NotConnected, "Connect before sending messages.", cancellationToken);
            return;
        }

        var groupId = request.Payload.GroupId;
        if (groupId == Guid.Empty)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.GroupIdRequired, "Group ID is required.", cancellationToken);
            return;
        }

        if (request.Payload.Content is null)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.ContentRequired, "Content is required.", cancellationToken);
            return;
        }

        if (!groups.TryGetMembers(groupId, sender.Username, out var members, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        var messagePayload = new GroupMessageResponse(
            Guid.NewGuid(),
            new MessageSender(sender.UserId, sender.Username),
            groupId,
            "TEXT",
            request.Payload.Content!,
            DateTime.UtcNow);
        history.AddGroup(groupId, messagePayload);
        await SendToMembersAsync(members, new ProtocolEnvelope("GROUP_MESSAGE", null, messagePayload), cancellationToken);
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
            if (Connections.TryGetConnection(member, out var recipientSocket))
            {
                await Connections.SendJsonAsync(recipientSocket, message, cancellationToken);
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
        Connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);
}
