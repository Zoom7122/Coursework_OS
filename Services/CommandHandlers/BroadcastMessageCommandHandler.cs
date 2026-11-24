using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers;

/// <summary>
/// Broadcasts a text message from the current client to all registered users.
/// </summary>
public sealed class BroadcastMessageCommandHandler(ConnectionManager connections)
    : IMessageCommandHandler
{
    /// <inheritdoc />
    public string CommandType => "SEND_TO_ALL";

    /// <summary>
    /// Validates the sender and message content, then broadcasts the message.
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

        if (request.Content is null)
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.ContentRequired, "Content is required.", cancellationToken);
            return;
        }

        var message = new NewMessageResponse(sender, request.Content, isBroadcast: true);
        await connections.SendToAllAsync(message, cancellationToken);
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
