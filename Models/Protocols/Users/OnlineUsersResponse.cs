namespace MessagingServer.Models.Protocols;

/// <summary>
/// Describes an online user available for a direct conversation.
/// </summary>
public sealed record OnlineUserSummary(Guid UserId, string Username);

/// <summary>
/// Contains the users currently connected to the server.
/// </summary>
public sealed class OnlineUsersResponse(IReadOnlyList<OnlineUserSummary> users)
{
    /// <summary>
    /// Gets the connected users other than the requesting user.
    /// </summary>
    public IReadOnlyList<OnlineUserSummary> Users { get; } = users;
}
