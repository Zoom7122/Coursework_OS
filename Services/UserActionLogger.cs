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
    public Task LogCommandAsync(
        string username,
        string commandType,
        ProtocolRequest request,
        CancellationToken cancellationToken)
    {
        var action = new Dictionary<string, object?>
        {
            ["type"] = commandType,
            ["requestId"] = request.RequestId
        };

        if (commandType == "CONNECT" && request.Payload.Username is not null)
        {
            action["requestedUsername"] = request.Payload.Username;
        }

        if (request.Payload.RecipientId is not null)
        {
            action["recipientId"] = request.Payload.RecipientId;
        }

        if (request.Payload.DeliveryMode is not null)
        {
            action["deliveryMode"] = request.Payload.DeliveryMode;
        }

        if (request.Payload.ContentType is not null)
        {
            action["contentType"] = request.Payload.ContentType;
        }

        if (request.Payload.GroupName is not null)
        {
            action["groupName"] = request.Payload.GroupName;
        }

        if (request.Payload.Content is not null && (request.Payload.ContentType is null or "TEXT"))
        {
            action["content"] = request.Payload.Content;
        }

        return LogAsync(username, action, cancellationToken);
    }

    /// <summary>
    /// Represents one timestamped user action written to the log file.
    /// </summary>
    private sealed record UserActionEntry(DateTimeOffset Time, string Username, object Action);
}
