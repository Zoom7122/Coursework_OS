using MessagingServer.Models;
using MessagingServer.Models.Protocols;
using MessagingServer.Services;
using System.Net.Http.Headers;

namespace MessagingServer.Endpoints;

/// <summary>
/// Handles temporary HTTP file uploads and authorized downloads.
/// </summary>
public sealed class FilesEndpoint
{
    private const string MultipartContentType = "multipart/form-data";
    private readonly TemporaryFileStore _files;
    private readonly ConnectionManager _connections;

    /// <summary>
    /// Receives the temporary file store and active-session registry used by HTTP file routes.
    /// </summary>
    public FilesEndpoint(TemporaryFileStore files, ConnectionManager connections)
    {
        _files = files;
        _connections = connections;
    }

    /// <summary>
    /// Saves one file for an active recipient and sends a FILE_AVAILABLE WebSocket event.
    /// </summary>
    public async Task<IResult> UploadAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!TryGetAuthenticatedUser(context.Request, out var sender))
        {
            return Results.Unauthorized();
        }

        var parsed = await ParseUploadAsync(context.Request, cancellationToken);
        if (parsed.Error is not null) return parsed.Error;

        if (!_connections.TryGetUser(parsed.RecipientId, out var recipient))
        {
            return Error(StatusCodes.Status404NotFound, "RECIPIENT_NOT_FOUND", "The recipient is not connected.");
        }

        var metadata = await _files.SaveAsync(parsed.File!, sender, recipient, cancellationToken);
        return await NotifyRecipientAsync(metadata, sender, recipient, parsed.Caption, cancellationToken);
    }

    /// <summary>
    /// Parses and validates the multipart form fields and uploaded file.
    /// </summary>
    private static async Task<ParsedUpload> ParseUploadAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsMultipartRequest(request))
        {
            return ParsedUpload.Invalid(Error(
                StatusCodes.Status415UnsupportedMediaType,
                "MULTIPART_REQUIRED",
                "Send a multipart/form-data request."));
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return ParsedUpload.Invalid(Error(
                StatusCodes.Status400BadRequest,
                "INVALID_MULTIPART",
                "The multipart request is invalid."));
        }

        return ValidateUploadForm(form);
    }

    /// <summary>
    /// Validates the recipient and uploaded file in the parsed multipart form.
    /// </summary>
    private static ParsedUpload ValidateUploadForm(IFormCollection form)
    {
        if (!Guid.TryParse(form["recipientId"].ToString(), out var recipientId) || recipientId == Guid.Empty)
        {
            return ParsedUpload.Invalid(Error(
                StatusCodes.Status400BadRequest,
                "INVALID_RECIPIENT_ID",
                "A valid recipientId is required."));
        }

        if (form.Files.Count != 1 || form.Files.GetFile("file") is not { } upload)
        {
            return ParsedUpload.Invalid(Error(
                StatusCodes.Status400BadRequest,
                "FILE_REQUIRED",
                "Send exactly one file in the file field."));
        }

        if (upload.Length == 0)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status400BadRequest, "EMPTY_FILE", "The uploaded file is empty."));
        }

        if (upload.Length > TemporaryFileStore.MaximumFileSizeBytes)
        {
            return ParsedUpload.Invalid(Error(StatusCodes.Status413PayloadTooLarge, "FILE_TOO_LARGE", "The maximum file size is 25 MiB."));
        }

        return new ParsedUpload(recipientId, upload, form["caption"].ToString().Trim(), null);
    }

    /// <summary>
    /// Sends the file notification and removes the upload if the recipient disconnects meanwhile.
    /// </summary>
    private async Task<IResult> NotifyRecipientAsync(
        StoredFileMetadata metadata,
        ConnectedUser sender,
        ConnectedUser recipient,
        string caption,
        CancellationToken cancellationToken)
    {
        var notification = new ProtocolEnvelope(
            "FILE_AVAILABLE",
            null,
            new FileAvailableResponse(
                metadata.FileId,
                metadata.FileId,
                new MessageSender(sender.UserId, sender.Username),
                metadata.FileName,
                metadata.SizeBytes,
                metadata.ContentType,
                $"/api/files/{metadata.FileId:D}",
                metadata.UploadedAt,
                caption));

        if (!await _connections.SendToUserAsync(recipient.UserId, notification, cancellationToken))
        {
            _files.Remove(metadata.FileId);
            return Error(StatusCodes.Status409Conflict, "RECIPIENT_DISCONNECTED", "The recipient disconnected before delivery.");
        }

        return Results.Created($"/api/files/{metadata.FileId:D}", new
        {
            metadata.FileId,
            metadata.FileName,
            metadata.SizeBytes,
            metadata.ContentType,
            caption,
            sentAt = metadata.UploadedAt,
            downloadUrl = $"/api/files/{metadata.FileId:D}"
        });
    }

    /// <summary>
    /// Checks that the request uses the multipart encoding required for file uploads.
    /// </summary>
    private static bool IsMultipartRequest(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out var parsed)
        && string.Equals(parsed.MediaType, MultipartContentType, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Streams a temporary file to its sender or recipient after checking the session token.
    /// </summary>
    public IResult DownloadAsync(HttpContext context, Guid fileId)
    {
        if (!TryGetAuthenticatedUser(context.Request, out var requester))
        {
            return Results.Unauthorized();
        }

        if (!_files.TryGetFile(fileId, out var metadata))
        {
            return Results.NotFound();
        }

        if (requester.Username != metadata.SenderUsername && requester.Username != metadata.RecipientUsername)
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
        return Results.File(
            absolutePath,
            metadata.ContentType,
            metadata.FileName,
            enableRangeProcessing: true);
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

    private sealed record ParsedUpload(Guid RecipientId, IFormFile? File, string Caption, IResult? Error)
    {
        /// <summary>
        /// Creates a parse result containing an HTTP error and no upload data.
        /// </summary>
        public static ParsedUpload Invalid(IResult error) => new(Guid.Empty, null, string.Empty, error);
    }
}
