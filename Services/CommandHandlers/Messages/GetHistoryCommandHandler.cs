using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Messages;

/// <summary>
/// Returns an authorized page from a direct or group message history.
/// </summary>
public sealed class GetHistoryCommandHandler(
    ConnectionManager connections,
    InMemoryUserStore users,
    GroupManager groups,
    MessageHistoryStore history,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<GetHistoryPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "GET_HISTORY";

    /// <summary>
    /// Validates the active session, target, and page parameters before returning history.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<GetHistoryPayload> request,
        CancellationToken cancellationToken)
    {
        var isConnected = Connections.TryGetUsername(socket, out var username);
        await actionLogger.LogCommandAsync(isConnected ? username : "unauthenticated", CommandType, request, cancellationToken);
        if (!isConnected)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.NotConnected, "Connect before requesting history.", cancellationToken);
            return;
        }

        if (!TryGetPageParameters(request.Payload, out var offset, out var limit))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "offset must be non-negative and limit must be between 1 and 100.", cancellationToken);
            return;
        }

        var conversationType = request.Payload.ConversationType?.Trim().ToUpperInvariant();
        if (conversationType == "DIRECT")
        {
            await HandleDirectHistoryAsync(socket, username, request, offset, limit, cancellationToken);
            return;
        }

        if (conversationType == "GROUP")
        {
            await HandleGroupHistoryAsync(socket, username, request, offset, limit, cancellationToken);
            return;
        }

        await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "conversationType must be DIRECT or GROUP.", cancellationToken);
    }

    /// <summary>
    /// Returns a direct history page after confirming that the requested account exists.
    /// </summary>
    private async Task HandleDirectHistoryAsync(
        WebSocket socket,
        string username,
        ProtocolRequest<GetHistoryPayload> request,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        var peerUsername = request.Payload.PeerUsername?.Trim();
        if (string.IsNullOrWhiteSpace(peerUsername) || request.Payload.GroupId is not null)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "peerUsername is required for direct history.", cancellationToken);
            return;
        }

        if (!users.ContainsUser(peerUsername))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.UserNotFound, "User not found.", cancellationToken);
            return;
        }

        var page = history.GetDirectPage(username, peerUsername, offset, limit);
        await Connections.SendJsonAsync(socket, new ProtocolEnvelope("MESSAGE_HISTORY", request.RequestId,
            new DirectHistoryResponse("DIRECT", peerUsername, page.Messages, page.HasMore)), cancellationToken);
    }

    /// <summary>
    /// Returns a group history page after confirming current group membership.
    /// </summary>
    private async Task HandleGroupHistoryAsync(
        WebSocket socket,
        string username,
        ProtocolRequest<GetHistoryPayload> request,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        if (request.Payload.GroupId is not Guid groupId || groupId == Guid.Empty
            || !string.IsNullOrWhiteSpace(request.Payload.PeerUsername))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "groupId is required for group history.", cancellationToken);
            return;
        }

        if (!groups.TryGetMembers(groupId, username, out _, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        var page = history.GetGroupPage(groupId, offset, limit);
        await Connections.SendJsonAsync(socket, new ProtocolEnvelope("MESSAGE_HISTORY", request.RequestId,
            new GroupHistoryResponse("GROUP", groupId, page.Messages, page.HasMore)), cancellationToken);
    }

    /// <summary>
    /// Checks that history paging parameters are present and within protocol limits.
    /// </summary>
    private static bool TryGetPageParameters(GetHistoryPayload payload, out int offset, out int limit)
    {
        offset = payload.Offset ?? -1;
        limit = payload.Limit ?? 0;
        return offset >= 0 && limit is >= 1 and <= 100;
    }

    /// <summary>
    /// Sends an ERROR response to this command's client.
    /// </summary>
    private Task<bool> SendErrorAsync(
        WebSocket socket, Guid requestId, string code, string message, CancellationToken cancellationToken) =>
        Connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);
}
