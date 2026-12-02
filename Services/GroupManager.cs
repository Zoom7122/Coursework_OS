using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Stores group identifiers, names, privacy settings, and memberships in memory.
/// </summary>
public sealed class GroupManager
{
    private readonly Dictionary<Guid, GroupRecord> _groups = new();
    private readonly object _groupsLock = new();

    /// <summary>
    /// Creates a group with a server-generated identifier and registers its creator.
    /// </summary>
    public GroupSummary CreateGroup(string groupName, bool isPrivate, string? password, string creator)
    {
        var storedPassword = isPrivate ? password : null;
        lock (_groupsLock)
        {
            var groupId = CreateUniqueGroupId();
            _groups.Add(groupId, new GroupRecord(
                groupId,
                groupName,
                isPrivate,
                storedPassword,
                new HashSet<string>(StringComparer.Ordinal) { creator }));
            return new GroupSummary(groupId, groupName, isPrivate);
        }
    }

    /// <summary>
    /// Returns all groups or those whose names contain the optional case-insensitive filter.
    /// The offset is accepted for the protocol but is not applied to the results.
    /// </summary>
    public IReadOnlyList<GroupSummary> FindGroups(string? name, int offset)
    {
        _ = offset;
        var filter = name?.Trim();

        lock (_groupsLock)
        {
            return _groups.Values
                .Where(group => string.IsNullOrEmpty(filter)
                    || group.GroupName.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(group => new GroupSummary(group.GroupId, group.GroupName, group.IsPrivate))
                .ToArray();
        }
    }

    /// <summary>
    /// Adds a user to an existing group; joining an existing membership is idempotent.
    /// </summary>
    public bool TryJoinGroup(
        Guid groupId,
        string username,
        string? password,
        bool passwordSpecified,
        out string errorCode,
        out string error)
    {
        lock (_groupsLock)
        {
            if (!_groups.TryGetValue(groupId, out var group))
            {
                errorCode = ProtocolErrorCodes.GroupNotFound;
                error = "Group not found.";
                return false;
            }

            if (!TryValidateJoinPassword(group, password, passwordSpecified, out errorCode, out error))
            {
                return false;
            }

            group.Members.Add(username);
            return true;
        }
    }

    /// <summary>
    /// Validates whether a password matches the requirements for joining the specified group.
    /// </summary>
    private static bool TryValidateJoinPassword(
        GroupRecord group,
        string? password,
        bool passwordSpecified,
        out string errorCode,
        out string error)
    {
        if (!passwordSpecified)
        {
            errorCode = group.IsPrivate
                ? ProtocolErrorCodes.GroupPasswordRequired
                : ProtocolErrorCodes.InvalidPayload;
            error = group.IsPrivate ? "Group password is required." : "Password must be present and null for a public group.";
            return false;
        }

        if (group.IsPrivate && string.IsNullOrEmpty(password))
        {
            errorCode = ProtocolErrorCodes.GroupPasswordRequired;
            error = "Group password is required.";
            return false;
        }

        if (group.IsPrivate && !string.Equals(password, group.Password, StringComparison.Ordinal))
        {
            errorCode = ProtocolErrorCodes.InvalidGroupPassword;
            error = "Invalid group password.";
            return false;
        }

        if (!group.IsPrivate && password is not null)
        {
            errorCode = ProtocolErrorCodes.InvalidPayload;
            error = "Password must be null for a public group.";
            return false;
        }

        errorCode = string.Empty;
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Removes a user from a group and deletes the group when it becomes empty.
    /// </summary>
    public bool TryLeaveGroup(
        Guid groupId,
        string username,
        out string errorCode,
        out string error)
    {
        lock (_groupsLock)
        {
            if (!_groups.TryGetValue(groupId, out var group))
            {
                errorCode = ProtocolErrorCodes.GroupNotFound;
                error = "Group not found.";
                return false;
            }

            if (!group.Members.Remove(username))
            {
                errorCode = ProtocolErrorCodes.NotGroupMember;
                error = "You are not a member of this group.";
                return false;
            }

            if (group.Members.Count == 0)
            {
                _groups.Remove(groupId);
            }

            errorCode = string.Empty;
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Returns a safe membership snapshot after confirming the sender belongs to the group.
    /// </summary>
    public bool TryGetMembers(
        Guid groupId,
        string username,
        out IReadOnlyList<string> members,
        out string errorCode,
        out string error)
    {
        lock (_groupsLock)
        {
            if (!_groups.TryGetValue(groupId, out var group))
            {
                members = Array.Empty<string>();
                errorCode = ProtocolErrorCodes.GroupNotFound;
                error = "Group not found.";
                return false;
            }

            if (!group.Members.Contains(username))
            {
                members = Array.Empty<string>();
                errorCode = ProtocolErrorCodes.NotGroupMember;
                error = "You are not a member of this group.";
                return false;
            }

            members = group.Members.ToArray();
            errorCode = string.Empty;
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Generates a group identifier that does not already exist in the in-memory store.
    /// </summary>
    private Guid CreateUniqueGroupId()
    {
        Guid groupId;
        do
        {
            groupId = Guid.NewGuid();
        }
        while (_groups.ContainsKey(groupId));

        return groupId;
    }

    private sealed record GroupRecord(
        Guid GroupId,
        string GroupName,
        bool IsPrivate,
        string? Password,
        HashSet<string> Members);
}
