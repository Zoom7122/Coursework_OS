using System.Buffers;
using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Endpoints;

/// <summary>
/// Accepts WebSocket clients, reads complete messages, and cleans up disconnects.
/// </summary>
public sealed class WebSocketEndpoint
{
    private const int MaximumMessageBytes = 64 * 1024;
    private const int ReceiveBufferBytes = 4096;
    private readonly ILogger<WebSocketEndpoint> _logger;
    private readonly ConnectionManager _connections;
    private readonly MessageHandler _messageHandler;

    /// <summary>
    /// Receives the services used to process and clean up WebSocket connections.
    /// </summary>
    public WebSocketEndpoint(
        ILogger<WebSocketEndpoint> logger,
        ConnectionManager connections,
        MessageHandler messageHandler)
    {
        _logger = logger;
        _connections = connections;
        _messageHandler = messageHandler;
    }

    /// <summary>
    /// Accepts a WebSocket request and runs its receive loop until the client disconnects.
    /// </summary>
    public async Task HandleAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("This endpoint requires a WebSocket connection.");
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        try
        {
            await ReceiveLoopAsync(socket, context.RequestAborted);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug("WebSocket request was cancelled by the client.");
        }
        catch (WebSocketException exception)
        {
            _logger.LogDebug(exception, "WebSocket connection ended unexpectedly.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unexpected WebSocket endpoint error.");
        }
        finally
        {
            _connections.RemoveConnection(socket);
            await CloseSocketAsync(socket);
        }
    }

    /// <summary>
    /// Receives, validates, and dispatches messages until a close frame arrives.
    /// </summary>
    private async Task ReceiveLoopAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        while (socket.State == WebSocketState.Open)
        {
            var incoming = await ReceiveMessageAsync(socket, cancellationToken);
            if (incoming is null)
            {
                return;
            }

            if (incoming.TooLarge)
            {
                await _messageHandler.SendErrorAsync(
                    socket,
                    ProtocolErrorCodes.MessageTooLarge,
                    "Message is too large.",
                    cancellationToken);
                continue;
            }

            if (incoming.MessageType != WebSocketMessageType.Text)
            {
                await _messageHandler.SendErrorAsync(
                    socket,
                    ProtocolErrorCodes.UnsupportedMessageType,
                    "Only text messages are supported.",
                    cancellationToken);
                continue;
            }

            await _messageHandler.HandleAsync(socket, incoming.Payload, cancellationToken);
        }
    }

    /// <summary>
    /// Collects one fragmented WebSocket message while enforcing the payload limit.
    /// </summary>
    private static async Task<IncomingMessage?> ReceiveMessageAsync(
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(ReceiveBufferBytes);
        using var payload = new MemoryStream();
        WebSocketMessageType? messageType = null;
        var tooLarge = false;

        try
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                messageType ??= result.MessageType;
                if (messageType == WebSocketMessageType.Text && !tooLarge)
                {
                    if (payload.Length + result.Count > MaximumMessageBytes)
                    {
                        tooLarge = true;
                    }
                    else
                    {
                        payload.Write(buffer, 0, result.Count);
                    }
                }

                if (result.EndOfMessage)
                {
                    return new IncomingMessage(messageType.Value, payload.ToArray(), tooLarge);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Completes a close handshake when possible and ignores an already-closed socket.
    /// </summary>
    private static async Task CloseSocketAsync(WebSocket socket)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        try
        {
            await socket.CloseOutputAsync(
                WebSocketCloseStatus.NormalClosure,
                "Connection closed.",
                CancellationToken.None);
        }
        catch (WebSocketException)
        {
            // The peer may have closed the transport before the close frame was sent.
        }
    }

    private sealed record IncomingMessage(WebSocketMessageType MessageType, byte[] Payload, bool TooLarge);
}
