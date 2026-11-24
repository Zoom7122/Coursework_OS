namespace MessagingServer.Services;

/// <summary>
/// Stores group membership in memory and protects changes from concurrent requests.
/// </summary>
public sealed class GroupManager
{
    private readonly Dictionary<string, HashSet<string>> _groups = new(StringComparer.Ordinal);
    private readonly object _groupsLock = new();

    /// <summary>
    /// Creates a group and adds its creator as the first member.
    /// </summary>
    public bool TryCreateGroup(string groupName, string creator, out string error)
    {
        lock (_groupsLock)
        {
            if (_groups.ContainsKey(groupName))
            {
                error = "Group already exists.";
                return false;
            }

            _groups.Add(groupName, new HashSet<string>(StringComparer.Ordinal) { creator });
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Adds a user to an existing group; joining an existing membership is idempotent.
    /// </summary>
    public bool TryJoinGroup(string groupName, string username, out string error)
    {
        lock (_groupsLock)
        {
            if (!_groups.TryGetValue(groupName, out var members))
            {
                error = "Group not found.";
                return false;
            }

            members.Add(username);
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Removes a user from a group and deletes the group when it becomes empty.
    /// </summary>
    public bool TryLeaveGroup(string groupName, string username, out string error)
    {
        lock (_groupsLock)
        {
            if (!_groups.TryGetValue(groupName, out var members))
            {
                error = "Group not found.";
                return false;
            }

            if (!members.Remove(username))
            {
                error = "You are not a member of this group.";
                return false;
            }

            if (members.Count == 0)
            {
                _groups.Remove(groupName);
            }

            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Returns a safe snapshot of a group after confirming the sender is a member.
    /// </summary>
    public bool TryGetMembers(
        string groupName,
        string username,
        out IReadOnlyList<string> members,
        out string error)
    {
        lock (_groupsLock)
        {
            if (!_groups.TryGetValue(groupName, out var groupMembers))
            {
                members = Array.Empty<string>();
                error = "Group not found.";
                return false;
            }

            if (!groupMembers.Contains(username))
            {
                members = Array.Empty<string>();
                error = "You are not a member of this group.";
                return false;
            }

            members = groupMembers.ToArray();
            error = string.Empty;
            return true;
        }
    }
}
