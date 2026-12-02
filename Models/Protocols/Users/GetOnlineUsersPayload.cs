using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessagingServer.Models.Protocols;

/// <summary>
/// Carries the result offset and optional username filter for GET_ONLINE_USERS.
/// </summary>
public sealed class GetOnlineUsersPayload
{
    /// <summary>
    /// Gets or sets the number of matching users to skip before returning results.
    /// </summary>
    public int? Offset { get; set; }

    private JsonElement? _fields;

    /// <summary>
    /// Gets or sets the optional username filter and records whether the field was supplied.
    /// </summary>
    public JsonElement? Fields
    {
        get => _fields;
        set
        {
            _fields = value;
            IsFieldsSpecified = true;
        }
    }

    /// <summary>
    /// Indicates whether the request included the required fields property.
    /// </summary>
    [JsonIgnore]
    public bool IsFieldsSpecified { get; private set; }
}
