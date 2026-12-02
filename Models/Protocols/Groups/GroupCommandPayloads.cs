using System.Text.Json.Serialization;

namespace MessagingServer.Models.Protocols;

/// <summary>
/// Carries the name, privacy mode, and optional secret used by CREATE_GROUP.
/// </summary>
public sealed class CreateGroupPayload
{
    public string? GroupName { get; set; }
    public bool? IsPrivate { get; set; }

    private string? _password;

    /// <summary>
    /// Gets or sets the group password and tracks whether the property was supplied.
    /// </summary>
    public string? Password
    {
        get => _password;
        set
        {
            _password = value;
            IsPasswordSpecified = true;
        }
    }

    /// <summary>
    /// Indicates whether JSON contained the required password property.
    /// </summary>
    [JsonIgnore]
    public bool IsPasswordSpecified { get; private set; }
}

/// <summary>
/// Carries an optional group-name filter and the required offset value for FIND_GROUPS.
/// </summary>
public sealed class FindGroupsPayload
{
    public string? Name { get; set; }
    public int? Offset { get; set; }
}

/// <summary>
/// Carries a GUID for a group command.
/// </summary>
public sealed class GroupIdPayload
{
    public Guid GroupId { get; set; }
}

/// <summary>
/// Carries a group identifier, password, and password-field presence for JOIN_GROUP.
/// </summary>
public sealed class JoinGroupPayload
{
    public Guid GroupId { get; set; }

    private string? _password;

    /// <summary>
    /// Gets or sets the password and tracks whether the property was supplied.
    /// </summary>
    public string? Password
    {
        get => _password;
        set
        {
            _password = value;
            IsPasswordSpecified = true;
        }
    }

    /// <summary>
    /// Indicates whether JSON contained the required password property.
    /// </summary>
    [JsonIgnore]
    public bool IsPasswordSpecified { get; private set; }
}

/// <summary>
/// Carries a group GUID and text for SEND_GROUP_MESSAGE.
/// </summary>
public sealed class SendGroupMessagePayload
{
    public Guid GroupId { get; set; }
    public string? Content { get; set; }
}
