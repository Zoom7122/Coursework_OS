namespace MessagingServer.Models.Protocols;

/// <summary>
/// Acknowledges creating, joining, or leaving a group.
/// </summary>
public sealed class GroupMembershipResponse(string groupName)
{
    /// <summary>
    /// Gets the group name associated with the response.
    /// </summary>
    public string GroupName { get; } = groupName;
}
