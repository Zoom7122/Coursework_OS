namespace MessagingServer.Models.Protocols;

/// <summary>
/// Contains the groups matching a FIND_GROUPS request.
/// </summary>
public sealed class FindGroupsResponse(IReadOnlyList<GroupSummary> groups)
{
    /// <summary>
    /// Gets the matching groups.
    /// </summary>
    public IReadOnlyList<GroupSummary> Groups { get; } = groups;
}
