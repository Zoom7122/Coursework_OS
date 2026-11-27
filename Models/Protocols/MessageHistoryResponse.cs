namespace MessagingServer.Models.Protocols;

/// <summary>
/// Returns a correlated page of a direct conversation's messages.
/// </summary>
public sealed record DirectHistoryResponse(
    string ConversationType,
    string PeerUsername,
    IReadOnlyList<NewMessageResponse> Messages,
    bool HasMore);

/// <summary>
/// Returns a correlated page of a group's messages.
/// </summary>
public sealed record GroupHistoryResponse(
    string ConversationType,
    Guid GroupId,
    IReadOnlyList<GroupMessageResponse> Messages,
    bool HasMore);
