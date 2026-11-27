using System.Net.WebSockets;
using System.Text.Json;
using MessagingServer.Models.Protocols;
using MessagingServer.Services.CommandHandlers.Abstractions;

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
    private readonly UserActionLogger _actionLogger;

    /// <summary>
    /// Creates a dispatcher from all command handlers registered in dependency injection.
    /// </summary>
    public MessageHandler(
        IEnumerable<IMessageCommandHandler> commandHandlers,
        ConnectionManager connections,
        UserActionLogger actionLogger)
    {
        _commandHandlers = commandHandlers.ToDictionary(
            handler => handler.CommandType,
            StringComparer.Ordinal);
        _connections = connections;
        _actionLogger = actionLogger;
    }

    /// <summary>
    /// Parses and dispatches one complete text message received from a client.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payload);
        }
        catch (JsonException)
        {
            await LogAndSendErrorAsync(socket, ProtocolErrorCodes.InvalidJson, "Invalid JSON.", null, cancellationToken);
            return;
        }

        using (document)
        {
            await HandleDocumentAsync(socket, document.RootElement, cancellationToken);
        }
    }

    /// <summary>
    /// Validates a parsed envelope before dispatching the requested command.
    /// </summary>
    private async Task HandleDocumentAsync(WebSocket socket, JsonElement root, CancellationToken cancellationToken)
    {
        var requestId = await ValidateRootAsync(socket, root, cancellationToken);
        if (requestId is null)
        {
            return;
        }

        ProtocolRequest<JsonElement>? requestCandidate;
        try
        {
            requestCandidate = root.Deserialize<ProtocolRequest<JsonElement>>(JsonOptions);
        }
        catch (JsonException)
        {
            await LogAndSendErrorAsync(socket, ProtocolErrorCodes.InvalidPayload, "Invalid message envelope.", requestId, cancellationToken);
            return;
        }

        var request = await ValidateRequestAsync(socket, requestCandidate, requestId.Value, cancellationToken);
        if (request is null)
        {
            return;
        }

        var commandType = request.Type.Trim().ToUpperInvariant();
        if (!_commandHandlers.TryGetValue(commandType, out var handler))
        {
            await _actionLogger.LogAsync(
                GetUsernameOrDefault(socket),
                new { type = "UNKNOWN_COMMAND", receivedType = request.Type },
                cancellationToken);
            await SendErrorAsync(socket, ProtocolErrorCodes.UnknownCommand, "Unknown command.", cancellationToken, request.RequestId);
            return;
        }

        await handler.HandleAsync(socket, request, cancellationToken);
    }

    /// <summary>
    /// Validates the root JSON value and extracts its valid request identifier.
    /// </summary>
    private async Task<Guid?> ValidateRootAsync(
        WebSocket socket, JsonElement root, CancellationToken cancellationToken)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            await LogAndSendErrorAsync(socket, ProtocolErrorCodes.InvalidPayload, "A message object is required.", null, cancellationToken);
            return null;
        }

        var requestId = ReadRequestId(root);
        if (requestId is null)
        {
            await LogAndSendErrorAsync(socket, ProtocolErrorCodes.InvalidRequestId, "A valid requestId is required.", null, cancellationToken);
            return null;
        }

        return requestId;
    }

    /// <summary>
    /// Validates the deserialized request fields and reports invalid envelopes.
    /// </summary>
    private async Task<ProtocolRequest<JsonElement>?> ValidateRequestAsync(
        WebSocket socket,
        ProtocolRequest<JsonElement>? request,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        if (request is null || request.Payload.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(request.Type))
        {
            await LogAndSendErrorAsync(socket, ProtocolErrorCodes.InvalidPayload, "A type and object payload are required.", requestId, cancellationToken);
            return null;
        }

        if (request.Version != ProtocolEnvelope.CurrentVersion)
        {
            await LogAndSendErrorAsync(socket, ProtocolErrorCodes.UnsupportedVersion, "Unsupported protocol version.", request.RequestId, cancellationToken);
            return null;
        }

        return request;
    }

    /// <summary>
    /// Sends an ERROR response when a message cannot be parsed or dispatched.
    /// </summary>
    public Task<bool> SendErrorAsync(
        WebSocket socket,
        string code,
        string message,
        CancellationToken cancellationToken,
        Guid? requestId = null) =>
        _connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("ERROR", requestId, new ErrorResponse(code, message)),
            cancellationToken);

    /// <summary>
    /// Logs invalid input without its contents and sends a correlated protocol error.
    /// </summary>
    private async Task LogAndSendErrorAsync(
        WebSocket socket, string code, string message, Guid? requestId, CancellationToken cancellationToken)
    {
        await _actionLogger.LogAsync(GetUsernameOrDefault(socket), new { type = code }, cancellationToken);
        await SendErrorAsync(socket, code, message, cancellationToken, requestId);
    }

    /// <summary>
    /// Recovers a valid request identifier even when another envelope field is malformed.
    /// </summary>
    private static Guid? ReadRequestId(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;

        Guid? requestId = null;
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals("requestId", StringComparison.OrdinalIgnoreCase)) continue;
            requestId = property.Value.ValueKind == JsonValueKind.String
                && Guid.TryParse(property.Value.GetString(), out var value)
                && value != Guid.Empty ? value : null;
        }

        return requestId;
    }

    /// <summary>
    /// Returns the authenticated username for a socket or the unauthenticated marker.
    /// </summary>
    private string GetUsernameOrDefault(WebSocket socket) =>
        _connections.TryGetUsername(socket, out var username) ? username : "unauthenticated";
}
