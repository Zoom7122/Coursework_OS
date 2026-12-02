using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Keeps active WebSocket connections and their registered usernames in memory.
/// </summary>
public sealed class ConnectionManager
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, ConnectedUser> _connections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, ConnectedUser> _usersById = new();
    private readonly ConcurrentDictionary<string, ConnectedUser> _usersByFileAccessToken = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<WebSocket, ConnectedUser> _usersBySocket = new();
    private readonly ConditionalWeakTable<WebSocket, SemaphoreSlim> _sendLocks = new();
    private readonly object _registrationLock = new();

    /// <summary>
    /// Registers a username for a socket if both are not already registered.
    /// </summary>
    public bool TryRegister(
        string username,
        WebSocket socket,
        out ConnectedUser? user,
        out string errorCode,
        out string error)
    {
        lock (_registrationLock)
        {
            if (_usersBySocket.ContainsKey(socket))
            {
                user = null;
                errorCode = ProtocolErrorCodes.AlreadyConnected;
                error = "This connection is already registered.";
                return false;
            }

            if (_connections.ContainsKey(username))
            {
                user = null;
                errorCode = ProtocolErrorCodes.UsernameTaken;
                error = "Username is already taken.";
                return false;
            }

            ConnectedUser registeredUser;
            do
            {
                registeredUser = new ConnectedUser(
                    Guid.NewGuid(), username, DateTime.UtcNow, socket, CreateFileAccessToken());
            }
            while (!_usersByFileAccessToken.TryAdd(registeredUser.FileAccessToken, registeredUser));

            user = registeredUser;
            _connections[username] = user;
            _usersById[user.UserId] = user;
            _usersBySocket[socket] = user;
            errorCode = string.Empty;
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Finds the username associated with a WebSocket connection.
    /// </summary>
    public bool TryGetUsername(WebSocket socket, out string username)
    {
        var found = _usersBySocket.TryGetValue(socket, out var user);
        username = user?.Username!;
        return found;
    }

    /// <summary>
    /// Finds the registered user and session identity associated with a socket.
    /// </summary>
    public bool TryGetUser(WebSocket socket, out ConnectedUser user) =>
        _usersBySocket.TryGetValue(socket, out user!);

    /// <summary>
    /// Finds an active user by the session UUID issued for its WebSocket connection.
    /// </summary>
    public bool TryGetUser(Guid userId, out ConnectedUser user) =>
        _usersById.TryGetValue(userId, out user!);

    /// <summary>
    /// Returns matching connected users except the requesting user, ordered by username.
    /// </summary>
    public IReadOnlyList<OnlineUserSummary> GetOnlineUsers(Guid excludedUserId, string? nameFilter, int offset) =>
        _usersById.Values
            .Where(user => user.UserId != excludedUserId && user.Socket.State == WebSocketState.Open)
            .Where(user => string.IsNullOrWhiteSpace(nameFilter)
                || user.Username.Contains(nameFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
            .Skip(offset)
            .Select(user => new OnlineUserSummary(user.UserId, user.Username))
            .ToArray();

    /// <summary>
    /// Finds an active WebSocket session by its private HTTP file access token.
    /// </summary>
    public bool TryGetUserByFileAccessToken(string token, out ConnectedUser user) =>
        _usersByFileAccessToken.TryGetValue(token, out user!);

    /// <summary>
    /// Finds the active WebSocket connection for a username.
    /// </summary>
    public bool TryGetConnection(string username, out WebSocket socket)
    {
        var found = _connections.TryGetValue(username, out var user);
        socket = user?.Socket!;
        return found;
    }

    /// <summary>
    /// Removes the username and socket association when a client disconnects.
    /// </summary>
    public bool RemoveConnection(WebSocket socket)
    {
        lock (_registrationLock)
        {
            if (!_usersBySocket.TryRemove(socket, out var user))
            {
                return false;
            }

            _connections.TryRemove(user.Username, out _);
            _usersById.TryRemove(user.UserId, out _);
            _usersByFileAccessToken.TryRemove(user.FileAccessToken, out _);
            return true;
        }
    }

    /// <summary>
    /// Creates an unguessable token for the current WebSocket session's HTTP file requests.
    /// </summary>
    private static string CreateFileAccessToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Serializes and sends one JSON response without overlapping sends on a socket.
    /// </summary>
    public async Task<bool> SendJsonAsync(
        WebSocket socket,
        ProtocolEnvelope response,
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
    /// Sends a JSON response to an active client identified by its session UUID.
    /// </summary>
    public async Task<bool> SendToUserAsync(
        Guid userId,
        ProtocolEnvelope response,
        CancellationToken cancellationToken)
    {
        return TryGetUser(userId, out var user)
            && await SendJsonAsync(user.Socket, response, cancellationToken);
    }

    /// <summary>
    /// Sends a JSON response to registered WebSocket connections except the sender.
    /// </summary>
    public async Task SendToAllExceptAsync(WebSocket sender, ProtocolEnvelope response, CancellationToken cancellationToken)
    {
        foreach (var user in _connections.Values)
        {
            if (user.Socket != sender) await SendJsonAsync(user.Socket, response, cancellationToken);
        }
    }

    /// <summary>
    /// Initiates a close while allowing the existing receive operation to finish the handshake.
    /// </summary>
    public async Task StartCloseAsync(
        WebSocket socket, WebSocketCloseStatus status, string description, CancellationToken cancellationToken)
    {
        RemoveConnection(socket);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var sendLock = _sendLocks.GetValue(socket, static _ => new SemaphoreSlim(1, 1));
        var locked = false;
        try
        {
            await sendLock.WaitAsync(timeout.Token);
            locked = true;
            if (socket.State == WebSocketState.Open)
                await socket.CloseOutputAsync(status, description, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            socket.Abort();
        }
        catch (WebSocketException)
        {
            socket.Abort();
        }
        finally
        {
            if (locked) sendLock.Release();
        }
    }

    /// <summary>
    /// Unregisters a socket and completes its close handshake without overlapping sends.
    /// </summary>
    public async Task CloseAsync(
        WebSocket socket,
        WebSocketCloseStatus status,
        string description,
        CancellationToken cancellationToken)
    {
        RemoveConnection(socket);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var sendLock = _sendLocks.GetValue(socket, static _ => new SemaphoreSlim(1, 1));
        var locked = false;

        try
        {
            await sendLock.WaitAsync(timeout.Token);
            locked = true;
            if (socket.State == WebSocketState.Open)
            {
                await socket.CloseAsync(status, description, timeout.Token);
            }
            else if (socket.State == WebSocketState.CloseReceived)
            {
                await socket.CloseOutputAsync(status, description, timeout.Token);
            }
        }
        catch (OperationCanceledException)
        {
            socket.Abort();
        }
        catch (WebSocketException)
        {
            socket.Abort();
        }
        finally
        {
            if (locked) sendLock.Release();
        }
    }
}
