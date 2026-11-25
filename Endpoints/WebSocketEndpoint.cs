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
    private static readonly TimeSpan ClientIdleTimeout = TimeSpan.FromSeconds(45);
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
            await _connections.CloseAsync(
                socket,
                WebSocketCloseStatus.NormalClosure,
                "Connection closed.",
                CancellationToken.None);
        }
    }

    /// <summary>
    /// Собирает сообщение и валидирует
    /// </summary>
    private async Task ReceiveLoopAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        while (socket.State == WebSocketState.Open)
        {
            var incoming = await ReceiveWithIdleTimeoutAsync(socket, cancellationToken);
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
    /// Closes inactive clients while keeping the pending receive available for the close handshake.
    /// </summary>
    private async Task<IncomingMessage?> ReceiveWithIdleTimeoutAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var receiveTask = ReceiveMessageAsync(socket, cancellationToken);
        var idleDelay = Task.Delay(ClientIdleTimeout, delayCancellation.Token);
        if (await Task.WhenAny(receiveTask, idleDelay) == receiveTask)
        {
            delayCancellation.Cancel();
            return await receiveTask;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await _connections.StartCloseAsync(socket, WebSocketCloseStatus.NormalClosure, "Idle timeout.", cancellationToken);
        await FinishIdleCloseAsync(socket, receiveTask, cancellationToken);
        return null;
    }

    /// <summary>
    /// Waits briefly for the inactive client to acknowledge the server's close frame.
    /// </summary>
    private static async Task FinishIdleCloseAsync(
        WebSocket socket, Task<IncomingMessage?> receiveTask, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var incoming = await receiveTask.WaitAsync(timeout.Token);
            while (incoming is not null && socket.State == WebSocketState.CloseSent)
            {
                incoming = await ReceiveMessageAsync(socket, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            socket.Abort();
            try { await receiveTask; }
            catch (WebSocketException) { }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>
    /// Сбор сообщения и лимиты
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

    private sealed record IncomingMessage(WebSocketMessageType MessageType, byte[] Payload, bool TooLarge);
}
