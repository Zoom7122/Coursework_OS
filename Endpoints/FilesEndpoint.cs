using System.Net.Http.Headers;
using System.Net.WebSockets;
using MessagingServer.Models;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;

namespace MessagingServer.Endpoints;

/// <summary>
/// Handles temporary HTTP file uploads and authorized downloads.
/// </summary>
public sealed class FilesEndpoint
{
    private const string MultipartContentType = "multipart/form-data";
    private readonly TemporaryFileStore _files;
    private readonly ConnectionManager _connections;
    private readonly GroupManager _groups;

    /// <summary>
    /// Receives temporary storage, active sessions, and group membership services.
    /// </summary>
    public FilesEndpoint(TemporaryFileStore files, ConnectionManager connections, GroupManager groups)
    {
        _files = files;
        _connections = connections;
        _groups = groups;
    }

    /// <summary>
    /// Validates, stores, and notifies the selected direct, broadcast, or group recipients.
    /// </summary>
    public async Task<IResult> UploadAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!TryGetAuthenticatedUser(context.Request, out var sender)) return Results.Unauthorized();

        var parsed = await ParseUploadAsync(context.Request, cancellationToken);
        if (parsed.Error is not null) return parsed.Error;
        if (!TryResolveRecipients(sender, parsed, out var recipients, out var recipientError)) return recipientError!;
        if (recipients.Count == 0)
        {
            return Error(StatusCodes.Status409Conflict, "NO_RECIPIENTS", "No group members or other users are connected.");
        }

        var metadata = await _files.SaveAsync(
            parsed.File!, sender, recipients.Select(recipient => recipient.Username), cancellationToken);
        return await NotifyRecipientsAsync(metadata, sender, parsed, recipients, cancellationToken);
    }

    /// <summary>
    /// Parses and validates the multipart form fields and uploaded file.
    /// </summary>
    private static async Task<ParsedUpload> ParseUploadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!IsMultipartRequest(request))
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status415UnsupportedMediaType,
                "MULTIPART_REQUIRED", "Send a multipart/form-data request."));
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest,
                "INVALID_MULTIPART", "The multipart request is invalid."));
        }

        return ValidateUploadForm(form);
    }

    /// <summary>
    /// Validates the delivery target, caption, and single uploaded file.
    /// </summary>
    private static ParsedUpload ValidateUploadForm(IFormCollection form)
    {
        var deliveryMode = form["deliveryMode"].ToString().Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(deliveryMode)) deliveryMode = "DIRECT";
        if (deliveryMode is not ("DIRECT" or "BROADCAST" or "GROUP"))
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest,
                "INVALID_DELIVERY_MODE", "deliveryMode must be DIRECT, BROADCAST, or GROUP."));
        }

        var recipientId = ParseOptionalGuid(form["recipientId"].ToString());
        var groupId = ParseOptionalGuid(form["groupId"].ToString());
        if (deliveryMode == "DIRECT" && recipientId is null)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest,
                "INVALID_RECIPIENT_ID", "A valid recipientId is required for DIRECT delivery."));
        }
        if (deliveryMode == "GROUP" && groupId is null)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest,
                "INVALID_GROUP_ID", "A valid groupId is required for GROUP delivery."));
        }
        if ((deliveryMode != "DIRECT" && form["recipientId"].Count > 0)
            || (deliveryMode != "GROUP" && form["groupId"].Count > 0))
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest,
                "CONFLICTING_UPLOAD_TARGET", "Send only the target field required by deliveryMode."));
        }

        if (form.Files.Count != 1 || form.Files.GetFile("file") is not { } upload)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest,
                "FILE_REQUIRED", "Send exactly one file in the file field."));
        }
        if (upload.Length == 0)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest, "EMPTY_FILE", "The uploaded file is empty."));
        }
        if (upload.Length > TemporaryFileStore.MaximumFileSizeBytes)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status413PayloadTooLarge,
                "FILE_TOO_LARGE", "The maximum file size is 25 MiB."));
        }

        return new ParsedUpload(deliveryMode, recipientId, groupId, upload, form["caption"].ToString().Trim(), null);
    }

    /// <summary>
    /// Resolves active direct, broadcast, or group members and verifies group membership.
    /// </summary>
    private bool TryResolveRecipients(
        ConnectedUser sender,
        ParsedUpload upload,
        out List<DeliveryRecipient> recipients,
        out IResult? error)
    {
        recipients = new List<DeliveryRecipient>();
        error = null;

        if (upload.DeliveryMode == "DIRECT")
        {
            if (!_connections.TryGetUser(upload.RecipientId!.Value, out var recipient))
            {
                error = Error(StatusCodes.Status404NotFound, "RECIPIENT_NOT_FOUND", "The recipient is not connected.");
                return false;
            }
            recipients.Add(new DeliveryRecipient(recipient.Username, recipient.Socket));
            return true;
        }

        if (upload.DeliveryMode == "BROADCAST")
        {
            foreach (var online in _connections.GetOnlineUsers(sender.UserId, null, 0))
            {
                if (_connections.TryGetUser(online.UserId, out var recipient))
                    recipients.Add(new DeliveryRecipient(recipient.Username, recipient.Socket));
            }
            return true;
        }

        if (!_groups.TryGetMembers(upload.GroupId!.Value, sender.Username,
                out var members, out var errorCode, out var message))
        {
            var statusCode = errorCode == ProtocolErrorCodes.GroupNotFound
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status403Forbidden;
            error = Error(statusCode, errorCode, message);
            return false;
        }

        foreach (var member in members)
        {
            if (_connections.TryGetConnection(member, out var socket))
                recipients.Add(new DeliveryRecipient(member, socket));
        }
        return true;
    }

    /// <summary>
    /// Sends one FILE_AVAILABLE event to each selected recipient and returns upload metadata.
    /// </summary>
    private async Task<IResult> NotifyRecipientsAsync(
        StoredFileMetadata metadata,
        ConnectedUser sender,
        ParsedUpload upload,
        IReadOnlyList<DeliveryRecipient> recipients,
        CancellationToken cancellationToken)
    {
        var notification = CreateNotification(metadata, sender, upload);
        var delivered = new List<string>();
        foreach (var recipient in recipients)
        {
            if (await _connections.SendJsonAsync(recipient.Socket, notification, cancellationToken))
                delivered.Add(recipient.Username);
        }

        if (delivered.Count == 0)
        {
            _files.Remove(metadata.FileId);
            return Error(StatusCodes.Status409Conflict, "RECIPIENTS_DISCONNECTED", "No recipient remained connected for delivery.");
        }

        _files.SetRecipients(metadata.FileId, delivered);
        return Results.Created($"/api/files/{metadata.FileId:D}", new
        {
            metadata.FileId,
            metadata.FileName,
            metadata.SizeBytes,
            metadata.ContentType,
            upload.Caption,
            upload.DeliveryMode,
            upload.GroupId,
            recipientCount = delivered.Count,
            sentAt = metadata.UploadedAt,
            downloadUrl = $"/api/files/{metadata.FileId:D}"
        });
    }

    /// <summary>
    /// Creates the common attachment notification with delivery context for the client UI.
    /// </summary>
    private static ProtocolEnvelope CreateNotification(StoredFileMetadata metadata, ConnectedUser sender, ParsedUpload upload) =>
        new("FILE_AVAILABLE", null, new FileAvailableResponse(
            metadata.FileId,
            metadata.FileId,
            new MessageSender(sender.UserId, sender.Username),
            metadata.FileName,
            metadata.SizeBytes,
            metadata.ContentType,
            $"/api/files/{metadata.FileId:D}",
            metadata.UploadedAt,
            upload.Caption,
            upload.DeliveryMode,
            upload.GroupId));

    /// <summary>
    /// Parses an optional non-empty GUID form field.
    /// </summary>
    private static Guid? ParseOptionalGuid(string value) =>
        Guid.TryParse(value.ToString(), out var parsed) && parsed != Guid.Empty ? parsed : null;

    /// <summary>
    /// Checks that the request uses the multipart encoding required for file uploads.
    /// </summary>
    private static bool IsMultipartRequest(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out var parsed)
        && string.Equals(parsed.MediaType, MultipartContentType, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Streams a temporary file to its sender or an explicitly notified recipient.
    /// </summary>
    public IResult DownloadAsync(HttpContext context, Guid fileId)
    {
        if (!TryGetAuthenticatedUser(context.Request, out var requester)) return Results.Unauthorized();
        if (!_files.TryGetFile(fileId, out var metadata)) return Results.NotFound();
        if (requester.Username != metadata.SenderUsername && !metadata.RecipientUsernames.Contains(requester.Username))
        {
            return Error(StatusCodes.Status403Forbidden, "FILE_ACCESS_DENIED", "You cannot download this file.");
        }

        var absolutePath = _files.GetAbsolutePath(metadata);
        if (!File.Exists(absolutePath))
        {
            _files.Remove(fileId);
            return Results.NotFound();
        }

        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(absolutePath, metadata.ContentType, metadata.FileName, enableRangeProcessing: true);
    }

    /// <summary>
    /// Resolves a bearer file token to the active WebSocket session.
    /// </summary>
    private bool TryGetAuthenticatedUser(HttpRequest request, out ConnectedUser user)
    {
        user = null!;
        const string bearerPrefix = "Bearer ";
        var authorization = request.Headers["Authorization"].ToString();
        if (!authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase)) return false;

        var token = authorization[bearerPrefix.Length..].Trim();
        return token.Length == 64 && _connections.TryGetUserByFileAccessToken(token, out user);
    }

    /// <summary>
    /// Creates a consistent JSON error body for file API responses.
    /// </summary>
    private static IResult Error(int statusCode, string code, string message) =>
        Results.Json(new ErrorResponse(code, message), statusCode: statusCode);

    private sealed record ParsedUpload(
        string DeliveryMode,
        Guid? RecipientId,
        Guid? GroupId,
        IFormFile? File,
        string Caption,
        IResult? Error)
    {
        /// <summary>
        /// Creates a parse result containing an HTTP error and no upload data.
        /// </summary>
        public static ParsedUpload Invalid(IResult error) => new(string.Empty, null, null, null, string.Empty, error);
    }

    private sealed record DeliveryRecipient(string Username, WebSocket Socket);
}
