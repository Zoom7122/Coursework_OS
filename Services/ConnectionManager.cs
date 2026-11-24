using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Keeps active WebSocket connections and their registered usernames in memory.
/// </summary>
public sealed class ConnectionManager
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, WebSocket> _connections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<WebSocket, string> _usernamesBySocket = new();
    private readonly ConditionalWeakTable<WebSocket, SemaphoreSlim> _sendLocks = new();
    private readonly object _registrationLock = new();

    /// <summary>
    /// Registers a username for a socket if both are not already registered.
    /// </summary>
    public bool TryRegister(
        string username,
        WebSocket socket,
        out string errorCode,
        out string error)
    {
        lock (_registrationLock)
        {
            if (_usernamesBySocket.ContainsKey(socket))
            {
                errorCode = ProtocolErrorCodes.ConnectionAlreadyRegistered;
                error = "This connection is already registered.";
                return false;
            }

            if (!_usernamesBySocket.TryAdd(socket, username))
            {
                errorCode = ProtocolErrorCodes.ConnectionAlreadyRegistered;
                error = "This connection is already registered.";
                return false;
            }

            if (_connections.TryAdd(username, socket))
            {
                errorCode = string.Empty;
                error = string.Empty;
                return true;
            }

            _usernamesBySocket.TryRemove(socket, out _);
            errorCode = ProtocolErrorCodes.UsernameTaken;
            error = "Username is already taken.";
            return false;
        }
    }

    /// <summary>
    /// Finds the username associated with a WebSocket connection.
    /// </summary>
    public bool TryGetUsername(WebSocket socket, out string username) =>
        _usernamesBySocket.TryGetValue(socket, out username!);

    /// <summary>
    /// Finds the active WebSocket connection for a username.
    /// </summary>
    public bool TryGetConnection(string username, out WebSocket socket) =>
        _connections.TryGetValue(username, out socket!);

    /// <summary>
    /// Removes the username and socket association when a client disconnects.
    /// </summary>
    public bool RemoveConnection(WebSocket socket)
    {
        lock (_registrationLock)
        {
            if (!_usernamesBySocket.TryRemove(socket, out var username))
            {
                return false;
            }

            _connections.TryRemove(username, out _);
            return true;
        }
    }

    /// <summary>
    /// Serializes and sends one JSON response without overlapping sends on a socket.
    /// </summary>
    public async Task<bool> SendJsonAsync(
        WebSocket socket,
        object response,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(response, JsonOptions);
        var sendLock = _sendLocks.GetValue(socket, static _ => new SemaphoreSlim(1, 1));
        await sendLock.WaitAsync(cancellationToken);

        try
        {
            if (socket.State != WebSocketState.Open)
            {
                return false;
            }

            await socket.SendAsync(payload, WebSocketMessageType.Text, true, cancellationToken);
            return true;
        }
        catch (WebSocketException)
        {
            return false;
        }
        finally
        {
            sendLock.Release();
        }
    }

    /// <summary>
    /// Sends a JSON response to a named client when its connection is available.
    /// </summary>
    public async Task<bool> SendToUserAsync(
        string username,
        object response,
        CancellationToken cancellationToken)
    {
        return TryGetConnection(username, out var socket)
            && await SendJsonAsync(socket, response, cancellationToken);
    }

    /// <summary>
    /// Sends a JSON response to every currently registered WebSocket connection.
    /// </summary>
    public async Task SendToAllAsync(object response, CancellationToken cancellationToken)
    {
        foreach (var socket in _connections.Values)
        {
            await SendJsonAsync(socket, response, cancellationToken);
        }
    }
}
