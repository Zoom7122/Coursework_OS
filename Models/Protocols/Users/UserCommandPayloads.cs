namespace MessagingServer.Models.Protocols;

/// <summary>
/// Carries credentials for CONNECT.
/// </summary>
public sealed class ConnectPayload
{
    public string? Username { get; set; }
    public string? Password { get; set; }
}

/// <summary>
/// Carries credentials for CREATE_USER.
/// </summary>
public sealed class CreateUserPayload
{
    public string? Username { get; set; }
    public string? Password { get; set; }
}
