using System.Net.WebSockets;
using System.Text.Json;
using MessagingServer.Models.Protocols;
using MessagingServer.Services.CommandHandlers;

namespace MessagingServer.Services;

/// <summary>
/// Parses client messages and dispatches commands to their dedicated handlers.
/// </summary>
public sealed class MessageHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IReadOnlyDictionary<string, IMessageCommandHandler> _commandHandlers;
    private readonly ConnectionManager _connections;

    /// <summary>
    /// Creates a dispatcher from all command handlers registered in dependency injection.
    /// </summary>
    public MessageHandler(
        IEnumerable<IMessageCommandHandler> commandHandlers,
        ConnectionManager connections)
    {
        _commandHandlers = commandHandlers.ToDictionary(
            handler => handler.CommandType,
            StringComparer.Ordinal);
        _connections = connections;
    }

    /// <summary>
    /// Parses and dispatches one complete text message received from a client.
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
            await SendErrorAsync(socket, ProtocolErrorCodes.InvalidJson, "Invalid JSON.", cancellationToken);
            return;
        }

        if (request is null)
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.InvalidJson, "Invalid JSON.", cancellationToken);
            return;
        }

        var commandType = request.Type?.Trim().ToUpperInvariant();
        if (commandType is null || !_commandHandlers.TryGetValue(commandType, out var handler))
        {
            await SendErrorAsync(socket, ProtocolErrorCodes.UnknownCommand, "Unknown command.", cancellationToken);
            return;
        }

        await handler.HandleAsync(socket, request, cancellationToken);
    }

    /// <summary>
    /// Sends an ERROR response when a message cannot be parsed or dispatched.
    /// </summary>
    public Task<bool> SendErrorAsync(
        WebSocket socket,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        _connections.SendJsonAsync(socket, new ErrorResponse(code, message), cancellationToken);
}
