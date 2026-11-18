using System.Net.WebSockets;
using System.Text.Json;
using MessagingServer.Models;

namespace MessagingServer.Services;

/// <summary>
/// Parses client commands and applies the in-memory messaging protocol.
/// </summary>
public sealed class MessageHandler(ConnectionManager connections)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Parses and handles one complete text message received from a client.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        ProtocolRequest? request;

        try
        {
            request = JsonSerializer.Deserialize<ProtocolRequest>(payload.Span, JsonOptions);
        }
        catch (JsonException)
        {
            await SendErrorAsync(socket, "Invalid JSON.", cancellationToken);
            return;
        }

        if (request is null)
        {
            await SendErrorAsync(socket, "Invalid JSON.", cancellationToken);
            return;
        }

        switch (request.Type?.Trim().ToUpperInvariant())
        {
            case "CONNECT":
                await HandleConnectAsync(socket, request, cancellationToken);
                break;
            case "SEND_MESSAGE":
                await HandleSendMessageAsync(socket, request, cancellationToken);
                break;
            default:
                await SendErrorAsync(socket, "Unknown command.", cancellationToken);
                break;
        }
    }

    /// <summary>
    /// Sends an ERROR response to the socket that produced an invalid command.
    /// </summary>
    public Task<bool> SendErrorAsync(
        WebSocket socket,
        string message,
        CancellationToken cancellationToken) =>
        connections.SendJsonAsync(socket, new ErrorResponse(message), cancellationToken);

    /// <summary>
    /// Validates and registers a username before acknowledging the connection.
    /// </summary>
    private async Task HandleConnectAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        var username = request.Username?.Trim();
        if (string.IsNullOrWhiteSpace(username))
        {
            await SendErrorAsync(socket, "Username is required.", cancellationToken);
            return;
        }

        if (!connections.TryRegister(username, socket, out var error))
        {
            await SendErrorAsync(socket, error, cancellationToken);
            return;
        }

        await connections.SendJsonAsync(socket, new ConnectOkResponse(), cancellationToken);
    }

    /// <summary>
    /// Finds the sender from its socket and forwards text to the requested recipient.
    /// </summary>
    private async Task HandleSendMessageAsync(
        WebSocket socket,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        if (!connections.TryGetUsername(socket, out var sender))
        {
            await SendErrorAsync(socket, "Connect before sending messages.", cancellationToken);
            return;
        }

        var recipient = request.Recipient?.Trim();
        if (string.IsNullOrWhiteSpace(recipient))
        {
            await SendErrorAsync(socket, "Recipient is required.", cancellationToken);
            return;
        }

        if (request.Content is null)
        {
            await SendErrorAsync(socket, "Content is required.", cancellationToken);
            return;
        }

        var message = new NewMessageResponse(sender, request.Content);
        if (!await connections.SendToUserAsync(recipient, message, cancellationToken))
        {
            await SendErrorAsync(socket, "User not found.", cancellationToken);
        }
    }
}
