using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Groups;

/// <summary>
/// Creates a group and makes the connected user its first member.
/// </summary>
public sealed class CreateGroupCommandHandler(
    ConnectionManager connections,
    GroupManager groups,
    UserActionLogger actionLogger) : TypedMessageCommandHandler<CreateGroupPayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "CREATE_GROUP";

    /// <summary>
    /// Validates the requester and creates a named group with a server-generated identifier.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<CreateGroupPayload> request,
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
        if (!TryValidatePayload(payload, out var groupName, out var isPrivate, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        var createdGroup = groups.CreateGroup(groupName, isPrivate, payload.Password, username);

        await Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("GROUP_CREATED", request.RequestId, createdGroup),
            cancellationToken);
    }

    /// <summary>
    /// Validates and normalizes the group creation payload.
    /// </summary>
    private static bool TryValidatePayload(
        CreateGroupPayload payload,
        out string groupName,
        out bool isPrivate,
        out string errorCode,
        out string error)
    {
        groupName = payload.GroupName?.Trim() ?? string.Empty;
        isPrivate = false;
        errorCode = ProtocolErrorCodes.InvalidPayload;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(groupName))
        {
            error = "Group name is required.";
            return false;
        }

        if (payload.IsPrivate is not bool requestedPrivacy)
        {
            error = "isPrivate is required.";
            return false;
        }

        isPrivate = requestedPrivacy;
        if (isPrivate && (!payload.IsPasswordSpecified || string.IsNullOrEmpty(payload.Password)))
        {
            errorCode = ProtocolErrorCodes.GroupPasswordRequired;
            error = "Group password is required.";
            return false;
        }

        if (!isPrivate && (!payload.IsPasswordSpecified || payload.Password is not null))
        {
            error = "Password must be present and null for a public group.";
            return false;
        }

        errorCode = string.Empty;
        return true;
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
