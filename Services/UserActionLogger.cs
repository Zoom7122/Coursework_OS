using System.Text.Json;
using System.Text.Json.Serialization;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Appends user command activity to a JSON-lines log file.
/// </summary>
public sealed class UserActionLogger
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// Creates the log directory and selects the activity log file under the application content root.
    /// </summary>
    public UserActionLogger(IWebHostEnvironment environment)
    {
        var logDirectory = Path.Combine(environment.ContentRootPath, "logs");
        Directory.CreateDirectory(logDirectory);
        _filePath = Path.Combine(logDirectory, "user-actions.log");
    }

    /// <summary>
    /// Appends one timestamped action for a user as a single JSON line.
    /// </summary>
    public async Task LogAsync(
        string username,
        object action,
        CancellationToken cancellationToken = default)
    {
        var entry = new UserActionEntry(DateTimeOffset.Now, username, action);
        var line = JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine;

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await File.AppendAllTextAsync(_filePath, line, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Logs a command and its non-secret fields without recording the supplied password.
    /// </summary>
    public Task LogCommandAsync<T>(
        string username,
        string commandType,
        ProtocolRequest<T> request,
        CancellationToken cancellationToken)
    {
        object? payload = request.Payload;
        var action = new Dictionary<string, object?>
        {
            ["type"] = commandType,
            ["requestId"] = request.RequestId
        };

        if (payload is ConnectPayload connect && connect.Username is not null)
        {
            action["requestedUsername"] = connect.Username;
        }

        if (payload is CreateUserPayload createUser && createUser.Username is not null)
        {
            action["requestedUsername"] = createUser.Username;
        }

        if (payload is CreateGroupPayload createGroup)
        {
            action["groupName"] = createGroup.GroupName;
            action["isPrivate"] = createGroup.IsPrivate;
        }

        if (payload is FindGroupsPayload findGroups)
        {
            action["name"] = findGroups.Name;
            action["offset"] = findGroups.Offset;
        }

        if (payload is SendMessagePayload message && message.RecipientId is not null)
        {
            action["recipientId"] = message.RecipientId;
        }

        if (payload is SendMessagePayload delivery && delivery.DeliveryMode is not null)
        {
            action["deliveryMode"] = delivery.DeliveryMode;
        }

        if (payload is SendMessagePayload contentType && contentType.ContentType is not null)
        {
            action["contentType"] = contentType.ContentType;
        }

        if (payload is GroupIdPayload groupRequest)
        {
            action["groupId"] = groupRequest.GroupId;
        }

        if (payload is JoinGroupPayload joinGroup)
        {
            action["groupId"] = joinGroup.GroupId;
        }

        if (payload is GetHistoryPayload history)
        {
            action["conversationType"] = history.ConversationType;
            action["peerUsername"] = history.PeerUsername;
            action["groupId"] = history.GroupId;
            action["offset"] = history.Offset;
            action["limit"] = history.Limit;
        }

        if (payload is SendMessagePayload textMessage
            && textMessage.Content is not null
            && (textMessage.ContentType is null or "TEXT"))
        {
            action["content"] = textMessage.Content;
        }

        if (payload is SendGroupMessagePayload groupMessage)
        {
            action["groupId"] = groupMessage.GroupId;
            action["content"] = groupMessage.Content;
        }

        return LogAsync(username, action, cancellationToken);
    }

    /// <summary>
    /// Represents one timestamped user action written to the log file.
    /// </summary>
    private sealed record UserActionEntry(DateTimeOffset Time, string Username, object Action);
}
