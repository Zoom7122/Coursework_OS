using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Forwards a text message directly or broadcasts it to the other active users.
/// </summary>
public sealed class SendMessageCommandHandler(
    ConnectionManager connections,
    BroadcastMessageCommandHandler broadcast,
    UserActionLogger actionLogger)
    : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "SEND_MESSAGE";

    /// <summary>
    /// Validates the sender, recipient, and content before forwarding the message.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        var isConnected = connections.TryGetUser(socket, out var sender);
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

        if (!TryValidatePayload(request.Payload, out var recipientId, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        var message = new ProtocolEnvelope("NEW_MESSAGE", null, new NewMessageResponse(
            Guid.NewGuid(), sender.UserId, sender.Username, request.Payload.DeliveryMode!,
            "TEXT", request.Payload.Content!, DateTime.UtcNow));

        if (request.Payload.DeliveryMode == "BROADCAST")
        {
            await broadcast.HandleAsync(socket, message, cancellationToken);
            return;
        }

        if (!await connections.SendToUserAsync(recipientId!.Value, message, cancellationToken))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.UserNotFound, "User not found.", cancellationToken);
        }
    }

    /// <summary>
    /// Checks the delivery mode, recipient, and supported text content for a message.
    /// </summary>
    private static bool TryValidatePayload(
        ProtocolPayload payload, out Guid? recipientId, out string errorCode, out string error)
    {
        recipientId = null;
        if (payload.DeliveryMode is not ("DIRECT" or "BROADCAST"))
        {
            errorCode = ProtocolErrorCodes.InvalidDeliveryMode;
            error = "Delivery mode must be DIRECT or BROADCAST.";
            return false;
        }

        if (string.IsNullOrEmpty(payload.ContentType) || payload.Content is null)
        {
            errorCode = ProtocolErrorCodes.InvalidPayload;
            error = "Content type and content are required.";
            return false;
        }

        if (payload.ContentType != "TEXT")
        {
            errorCode = ProtocolErrorCodes.UnsupportedContentType;
            error = "Only text messages are supported.";
            return false;
        }

        if (payload.DeliveryMode == "DIRECT")
        {
            if (!Guid.TryParse(payload.RecipientId, out var parsed) || parsed == Guid.Empty)
            {
                errorCode = ProtocolErrorCodes.InvalidPayload;
                error = "A valid recipientId is required for direct messages.";
                return false;
            }
            recipientId = parsed;
        }
        else if (payload.RecipientId is not null)
        {
            errorCode = ProtocolErrorCodes.InvalidPayload;
            error = "recipientId must be null for broadcast messages.";
            return false;
        }

        errorCode = string.Empty;
        error = string.Empty;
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
        connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);
}
