namespace MessagingServer.Models.Protocols;

/// <summary>
/// Acknowledges creating, joining, or leaving a group.
/// </summary>
public sealed class GroupMembershipResponse(string type, string groupName)
{
    /// <summary>
    /// Gets the group command response type.
    /// </summary>
    public string Type { get; } = type;

    /// <summary>
    /// Gets the group name associated with the response.
    /// </summary>
    public string GroupName { get; } = groupName;
}
