namespace MessagingServer.Services;

/// <summary>
/// Stores predefined and newly registered users in memory.
/// </summary>
public sealed class InMemoryUserStore
{
    private readonly Dictionary<string, string> _users = new(StringComparer.Ordinal);
    private readonly object _usersLock = new();

    /// <summary>
    /// Initializes the in-memory store with the application's demo accounts.
    /// </summary>
    public InMemoryUserStore()
    {
        foreach (var username in new[] { "vlad", "alisa", "bob", "max", "kate", "john" })
        {
            _users.Add(username, "123");
        }
    }

    /// <summary>
    /// Checks whether a username and password match an account in memory.
    /// </summary>
    public bool ValidateCredentials(string username, string password)
    {
        string? storedPassword;
        lock (_usersLock)
        {
            _users.TryGetValue(username, out storedPassword);
        }

        return string.Equals(password, storedPassword, StringComparison.Ordinal);
    }

    /// <summary>
    /// Adds a new user when the username has not already been registered.
    /// </summary>
    public bool TryCreateUser(string username, string password)
    {
        lock (_usersLock)
        {
            if (_users.ContainsKey(username)) return false;
            _users.Add(username, password);
            return true;
        }
    }

    /// <summary>
    /// Checks whether the in-memory account store contains a username.
    /// </summary>
    public bool ContainsUser(string username)
    {
        lock (_usersLock)
        {
            return _users.ContainsKey(username);
        }
    }
}
