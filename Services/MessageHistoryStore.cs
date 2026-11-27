using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Keeps direct and group message history in process memory until shutdown.
/// </summary>
public sealed class MessageHistoryStore
{
    private readonly Dictionary<ConversationKey, List<NewMessageResponse>> _directMessages = new();
    private readonly Dictionary<Guid, List<GroupMessageResponse>> _groupMessages = new();
    private readonly object _historyLock = new();

    /// <summary>
    /// Adds a successfully delivered direct message to its username-keyed conversation.
    /// </summary>
    public void AddDirect(string firstUsername, string secondUsername, NewMessageResponse message)
    {
        var key = CreateConversationKey(firstUsername, secondUsername);
        lock (_historyLock)
        {
            if (!_directMessages.TryGetValue(key, out var messages))
            {
                messages = new List<NewMessageResponse>();
                _directMessages.Add(key, messages);
            }

            InsertChronologically(messages, message, item => item.SentAt);
        }
    }

    /// <summary>
    /// Adds a group message without coupling its lifetime to the group record.
    /// </summary>
    public void AddGroup(Guid groupId, GroupMessageResponse message)
    {
        lock (_historyLock)
        {
            if (!_groupMessages.TryGetValue(groupId, out var messages))
            {
                messages = new List<GroupMessageResponse>();
                _groupMessages.Add(groupId, messages);
            }

            InsertChronologically(messages, message, item => item.SentAt);
        }
    }

    /// <summary>
    /// Returns the newest direct-message page in chronological order.
    /// </summary>
    public HistoryPage<NewMessageResponse> GetDirectPage(
        string firstUsername, string secondUsername, int offset, int limit)
    {
        var key = CreateConversationKey(firstUsername, secondUsername);
        lock (_historyLock)
        {
            _directMessages.TryGetValue(key, out var messages);
            return CreatePage(messages, offset, limit);
        }
    }

    /// <summary>
    /// Returns the newest group-message page in chronological order.
    /// </summary>
    public HistoryPage<GroupMessageResponse> GetGroupPage(Guid groupId, int offset, int limit)
    {
        lock (_historyLock)
        {
            _groupMessages.TryGetValue(groupId, out var messages);
            return CreatePage(messages, offset, limit);
        }
    }

    /// <summary>
    /// Selects a page by skipping newer entries and then restores oldest-to-newest order.
    /// </summary>
    private static HistoryPage<T> CreatePage<T>(List<T>? messages, int offset, int limit)
    {
        if (messages is null || messages.Count == 0) return new HistoryPage<T>(Array.Empty<T>(), false);

        var end = Math.Max(0, messages.Count - offset);
        var start = Math.Max(0, end - limit);
        return new HistoryPage<T>(messages.GetRange(start, end - start), start > 0);
    }

    /// <summary>
    /// Inserts a message by timestamp while preserving insertion order for equal timestamps.
    /// </summary>
    private static void InsertChronologically<T>(List<T> messages, T message, Func<T, DateTime> getSentAt)
    {
        var timestamp = getSentAt(message);
        var low = 0;
        var high = messages.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (getSentAt(messages[middle]) <= timestamp) low = middle + 1;
            else high = middle;
        }

        messages.Insert(low, message);
    }

    /// <summary>
    /// Builds a stable conversation key regardless of which participant sends a message.
    /// </summary>
    private static ConversationKey CreateConversationKey(string firstUsername, string secondUsername) =>
        string.CompareOrdinal(firstUsername, secondUsername) <= 0
            ? new ConversationKey(firstUsername, secondUsername)
            : new ConversationKey(secondUsername, firstUsername);

    private readonly record struct ConversationKey(string FirstUsername, string SecondUsername);
}

/// <summary>
/// Contains one page of messages and whether older messages remain available.
/// </summary>
public sealed record HistoryPage<T>(IReadOnlyList<T> Messages, bool HasMore);
