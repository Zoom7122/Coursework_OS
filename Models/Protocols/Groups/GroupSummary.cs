namespace MessagingServer.Models.Protocols;

/// <summary>
/// Describes a group using its server-generated identifier, name, and privacy mode.
/// </summary>
public sealed record GroupSummary(Guid GroupId, string GroupName, bool IsPrivate);
