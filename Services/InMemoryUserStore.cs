namespace MessagingServer.Services;

/// <summary>
/// Stores the application's predefined demo users in memory.
/// </summary>
public sealed class InMemoryUserStore
{
    private readonly IReadOnlyDictionary<string, string> _users =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["vlad"] = "123",
            ["alisa"] = "123",
            ["bob"] = "123",
            ["max"] = "123",
            ["kate"] = "123",
            ["john"] = "123"
        };

    /// <summary>
    /// Checks whether a predefined username and password match.
    /// </summary>
    public bool ValidateCredentials(string username, string password) =>
        _users.TryGetValue(username, out var expectedPassword)
        && string.Equals(expectedPassword, password, StringComparison.Ordinal);
}
