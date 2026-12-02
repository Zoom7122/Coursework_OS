using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using MessagingServer.Services.CommandHandlers.Abstractions;

namespace MessagingServer.Services.CommandHandlers.Messages;

/// <summary>
/// Forwards a text message directly or broadcasts it to the other active users.
/// </summary>
public sealed class SendMessageCommandHandler(
    ConnectionManager connections,
    BroadcastMessageCommandHandler broadcast,
    MessageHistoryStore history,
    UserActionLogger actionLogger)
    : TypedMessageCommandHandler<SendMessagePayload>(connections)
{
    /// <inheritdoc />
    public override string CommandType => "SEND_MESSAGE";

    /// <summary>
    /// Validates the sender, recipient, and content before forwarding the message.
    /// </summary>
    protected override async Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<SendMessagePayload> request,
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

        var payload = request.Payload;
        if (!TryValidatePayload(payload, out var recipientId, out var errorCode, out var error))
        {
            await SendErrorAsync(socket, request.RequestId, errorCode, error, cancellationToken);
            return;
        }

        if (payload.DeliveryMode == "BROADCAST")
        {
            var sentAt = DateTime.UtcNow;
            var messageId = Guid.NewGuid();
            var message = CreateNewMessage(messageId, sender.UserId, sender.Username, payload, sentAt);
            await broadcast.HandleAsync(socket, message, cancellationToken);
            await SendMessageSentAsync(socket, request.RequestId,
                new MessageSentResponse(messageId, null, sentAt), cancellationToken);
            return;
        }

        if (!Connections.TryGetUser(recipientId!.Value, out var recipient))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.UserNotFound, "User not found.", cancellationToken);
            return;
        }

        var directSentAt = DateTime.UtcNow;
        var directMessageId = Guid.NewGuid();
        var directMessage = CreateNewMessage(directMessageId, sender.UserId, sender.Username, payload, directSentAt);
        if (!await Connections.SendToUserAsync(recipientId.Value, directMessage, cancellationToken))
        {
            await SendErrorAsync(socket, request.RequestId, ProtocolErrorCodes.UserNotFound, "User not found.", cancellationToken);
            return;
        }

        history.AddDirect(sender.Username, recipient.Username, (NewMessageResponse)directMessage.Payload);
        await SendMessageSentAsync(socket, request.RequestId,
            new MessageSentResponse(directMessageId, new MessageRecipient(recipient.UserId, recipient.Username), directSentAt),
            cancellationToken);
    }

    /// <summary>
    /// Creates the independent notification sent to a message recipient.
    /// </summary>
    private static ProtocolEnvelope CreateNewMessage(
        Guid messageId, Guid senderId, string senderName, SendMessagePayload payload, DateTime sentAt) =>
        new("NEW_MESSAGE", null, new NewMessageResponse(
            messageId, new MessageSender(senderId, senderName), payload.DeliveryMode!,
            "TEXT", payload.Content!, sentAt));

    /// <summary>
    /// Checks the delivery mode, recipient, and supported text content for a message.
    /// </summary>
    private static bool TryValidatePayload(
        SendMessagePayload payload, out Guid? recipientId, out string errorCode, out string error)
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
        Connections.SendJsonAsync(socket, new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)), cancellationToken);

    /// <summary>
    /// Returns the server-assigned message ID and recipient details to the sender.
    /// </summary>
    private Task<bool> SendMessageSentAsync(
        WebSocket socket,
        Guid requestId,
        MessageSentResponse response,
        CancellationToken cancellationToken) =>
        Connections.SendJsonAsync(socket, new ProtocolEnvelope("MESSAGE_SENT", requestId, response), cancellationToken);
}
