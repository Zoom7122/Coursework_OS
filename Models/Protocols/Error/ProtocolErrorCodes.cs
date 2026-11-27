namespace MessagingServer.Models.Protocols;

/// <summary>
/// Defines stable machine-readable error codes returned by the WebSocket protocol.
/// </summary>
public static class ProtocolErrorCodes
{
    public const string InvalidJson = "INVALID_JSON";
    public const string InvalidPayload = "INVALID_PAYLOAD";
    public const string InvalidRequestId = "INVALID_REQUEST_ID";
    public const string UnsupportedVersion = "UNSUPPORTED_VERSION";
    public const string InvalidDeliveryMode = "INVALID_DELIVERY_MODE";
    public const string UnsupportedContentType = "UNSUPPORTED_CONTENT_TYPE";
    public const string UnknownCommand = "UNKNOWN_COMMAND";
    public const string MessageTooLarge = "MESSAGE_TOO_LARGE";
    public const string UnsupportedMessageType = "UNSUPPORTED_MESSAGE_TYPE";
    public const string InvalidUsername = "INVALID_USERNAME";
    public const string PasswordRequired = "PASSWORD_REQUIRED";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string AlreadyConnected = "ALREADY_CONNECTED";
    public const string UsernameTaken = "USERNAME_TAKEN";
    public const string GroupPasswordRequired = "GROUP_PASSWORD_REQUIRED";
    public const string InvalidGroupPassword = "INVALID_GROUP_PASSWORD";
    public const string NotConnected = "NOT_CONNECTED";
    public const string ContentRequired = "CONTENT_REQUIRED";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string GroupIdRequired = "GROUP_ID_REQUIRED";
    public const string GroupNameRequired = "GROUP_NAME_REQUIRED";
    public const string GroupAlreadyExists = "GROUP_ALREADY_EXISTS";
    public const string GroupNotFound = "GROUP_NOT_FOUND";
    public const string NotGroupMember = "NOT_GROUP_MEMBER";
}
