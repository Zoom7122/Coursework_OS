using System.Net.WebSockets;

namespace MessagingServer.Models.Protocols;

/// <summary>
/// Identifies a registered user and the WebSocket used by the active session.
/// </summary>
public sealed record ConnectedUser(Guid UserId, string Username, DateTime ConnectedAt, WebSocket Socket);
