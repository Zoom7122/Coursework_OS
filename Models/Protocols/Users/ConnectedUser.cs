using System.Net.WebSockets;

namespace MessagingServer.Models.Protocols;

/// <summary>
/// Identifies a registered user, its WebSocket, and its temporary HTTP access token.
/// </summary>
public sealed record ConnectedUser(
    Guid UserId,
    string Username,
    DateTime ConnectedAt,
    WebSocket Socket,
    string FileAccessToken);
