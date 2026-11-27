using System.Net.WebSockets;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Services.CommandHandlers.Messages;

/// <summary>
/// Delivers a text notification to all registered users except its sender.
/// </summary>
public sealed class BroadcastMessageCommandHandler(ConnectionManager connections)
{
    /// <summary>
    /// Sends a prepared notification to each active recipient other than the sender.
    /// </summary>
    public Task HandleAsync(WebSocket sender, ProtocolEnvelope message, CancellationToken cancellationToken) =>
        connections.SendToAllExceptAsync(sender, message, cancellationToken);
}
