using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Groups;

/// <summary>
/// Searches server-stored groups by their optional name filter.
/// </summary>
public sealed class FindGroupsCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<FindGroupsPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "FIND_GROUPS";

    /// <summary>
    /// Returns matching groups and forwards the required offset without applying it.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<FindGroupsPayload> request,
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
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.NotConnected, "Connect before finding groups.", cancellationToken);
            return;
        }

        if (request.Payload.Offset is not int offset)
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.InvalidPayload, "An integer offset is required.", cancellationToken);
            return;
        }

        var foundGroups = groups.FindGroups(request.Payload.Name, offset);
        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("GROUPS_FOUND", request.RequestId, new FindGroupsResponse(foundGroups)),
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
