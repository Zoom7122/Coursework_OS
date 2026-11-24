using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Forwards a text message from the current client to a named recipient.
/// </summary>
public sealed class SendMessageCommandHandler(ConnectionManager connections)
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
        if (!connections.TryGetUsername(socket, out var sender))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.NotConnected, "Connect before sending messages.", cancellationToken);
            return;
        }

        var recipient = request.Recipient?.Trim();
        if (string.IsNullOrWhiteSpace(recipient))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.RecipientRequired, "Recipient is required.", cancellationToken);
            return;
        }

        if (request.Content is null)
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.ContentRequired, "Content is required.", cancellationToken);
            return;
        }

        var message = new NewMessageResponse(sender, request.Content);
        if (!await connections.SendToUserAsync(recipient, message, cancellationToken))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.UserNotFound, "User not found.", cancellationToken);
        }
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
