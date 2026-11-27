using System.Net.WebSockets;
using System.Text.Json;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services.CommandHandlers.Abstractions;

/// <summary>
/// Converts an untyped envelope payload into the DTO required by one command.
/// </summary>
public abstract class TypedMessageCommandHandler<TPayload> : IMessageCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Creates a typed command adapter that can return protocol errors.
    /// </summary>
    protected TypedMessageCommandHandler(ConnectionManager connections)
    {
        Connections = connections;
    }

    /// <summary>
    /// Gets the connection manager used for protocol responses.
    /// </summary>
    protected ConnectionManager Connections { get; }

    /// <inheritdoc />
    public abstract string CommandType { get; }

    /// <summary>
    /// Deserializes this command's payload and forwards a typed request to its implementation.
    /// </summary>
    public async Task HandleAsync(
        WebSocket socket,
        ProtocolRequest<JsonElement> request,
        CancellationToken cancellationToken)
    {
        TPayload? payload;
        try
        {
            payload = request.Payload.Deserialize<TPayload>(JsonOptions);
        }
        catch (JsonException)
        {
            await SendInvalidPayloadAsync(socket, request.RequestId, cancellationToken);
            return;
        }

        if (payload is null)
        {
            await SendInvalidPayloadAsync(socket, request.RequestId, cancellationToken);
            return;
        }

        await HandleTypedAsync(socket, new ProtocolRequest<TPayload>
        {
            Version = request.Version,
            Type = request.Type,
            RequestId = request.RequestId,
            Payload = payload
        }, cancellationToken);
    }

    /// <summary>
    /// Runs command logic with its concrete payload model.
    /// </summary>
    protected abstract Task HandleTypedAsync(
        WebSocket socket,
        ProtocolRequest<TPayload> request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sends the standard error for a payload that cannot be read as this command's DTO.
    /// </summary>
    private Task<bool> SendInvalidPayloadAsync(
        WebSocket socket,
        Guid requestId,
        CancellationToken cancellationToken) =>
        Connections.SendJsonAsync(
            socket,
            new ProtocolEnvelope("ERROR", requestId,
                new ErrorResponse(ProtocolErrorCodes.InvalidPayload, "Invalid command payload.")),
            cancellationToken);
}
