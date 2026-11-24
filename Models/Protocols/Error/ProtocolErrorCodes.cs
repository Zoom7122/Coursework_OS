namespace MessagingServer.Models.Protocols;

/// <summary>
/// Defines stable machine-readable error codes returned by the WebSocket protocol.
/// </summary>
public static class ProtocolErrorCodes
{
    public const string InvalidJson = "INVALID_JSON";
    public const string UnknownCommand = "UNKNOWN_COMMAND";
    public const string MessageTooLarge = "MESSAGE_TOO_LARGE";
    public const string UnsupportedMessageType = "UNSUPPORTED_MESSAGE_TYPE";
    public const string UsernameRequired = "USERNAME_REQUIRED";
    public const string PasswordRequired = "PASSWORD_REQUIRED";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string ConnectionAlreadyRegistered = "CONNECTION_ALREADY_REGISTERED";
    public const string UsernameTaken = "USERNAME_TAKEN";
    public const string NotConnected = "NOT_CONNECTED";
    public const string RecipientRequired = "RECIPIENT_REQUIRED";
    public const string ContentRequired = "CONTENT_REQUIRED";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string GroupNameRequired = "GROUP_NAME_REQUIRED";
    public const string GroupAlreadyExists = "GROUP_ALREADY_EXISTS";
    public const string GroupNotFound = "GROUP_NOT_FOUND";
    public const string NotGroupMember = "NOT_GROUP_MEMBER";
}
