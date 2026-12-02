namespace MessagingServer.Models.Protocols;

/// <summary>
/// Acknowledges creating, joining, or leaving a group.
/// </summary>
public sealed class GroupMembershipResponse(Guid groupId)
{
    /// <summary>
    /// Gets the GUID associated with the group.
    /// </summary>
    public Guid GroupId { get; } = groupId;
}
