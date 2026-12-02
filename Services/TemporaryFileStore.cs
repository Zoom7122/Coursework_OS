using System.Collections.Concurrent;
using System.Net.Http.Headers;
using MessagingServer.Models;
using MessagingServer.Models.Protocols;

namespace MessagingServer.Services;

/// <summary>
/// Stores file contents in a temporary directory and metadata in process memory.
/// </summary>
public sealed class TemporaryFileStore
{
    public const long MaximumFileSizeBytes = 25L * 1024 * 1024;
    public const long MaximumRequestSizeBytes = MaximumFileSizeBytes + 1024L * 1024;

    private readonly string _storageDirectory;
    private readonly ConcurrentDictionary<Guid, StoredFileMetadata> _files = new();

    /// <summary>
    /// Creates the private temporary directory and removes files left by an earlier run.
    /// </summary>
    public TemporaryFileStore(IWebHostEnvironment environment)
    {
        _storageDirectory = Path.Combine(environment.ContentRootPath, "data", "temporary-files");
        Directory.CreateDirectory(_storageDirectory);
        ClearTemporaryFiles();
    }

    /// <summary>
    /// Writes an uploaded file to disk and registers its in-memory metadata.
    /// </summary>
    public async Task<StoredFileMetadata> SaveAsync(
        IFormFile upload,
        ConnectedUser sender,
        IEnumerable<string> recipientUsernames,
        CancellationToken cancellationToken)
    {
        var fileId = Guid.NewGuid();
        var storageName = $"{fileId:N}.bin";
        var absolutePath = GetAbsolutePath(storageName);

        try
        {
            await using var destination = new FileStream(
                absolutePath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await upload.CopyToAsync(destination, cancellationToken);
        }
        catch
        {
            if (File.Exists(absolutePath)) File.Delete(absolutePath);
            throw;
        }

        var metadata = new StoredFileMetadata(
            fileId,
            storageName,
            GetSafeFileName(upload.FileName),
            NormalizeContentType(upload.ContentType),
            upload.Length,
            sender.Username,
            new HashSet<string>(recipientUsernames, StringComparer.Ordinal),
            DateTimeOffset.UtcNow);

        if (_files.TryAdd(fileId, metadata)) return metadata;

        File.Delete(absolutePath);
        throw new InvalidOperationException("A duplicate file identifier was generated.");
    }

    /// <summary>
    /// Finds metadata for a file that is available in this process.
    /// </summary>
    public bool TryGetFile(Guid fileId, out StoredFileMetadata metadata) =>
        _files.TryGetValue(fileId, out metadata!);

    /// <summary>
    /// Restricts download access to recipients whose WebSocket notifications were delivered.
    /// </summary>
    public void SetRecipients(Guid fileId, IEnumerable<string> recipientUsernames)
    {
        if (!_files.TryGetValue(fileId, out var current)) return;
        var updated = current with
        {
            RecipientUsernames = new HashSet<string>(recipientUsernames, StringComparer.Ordinal)
        };
        _files.TryUpdate(fileId, updated, current);
    }

    /// <summary>
    /// Builds the server-side absolute path from a server-generated storage name.
    /// </summary>
    public string GetAbsolutePath(StoredFileMetadata metadata) =>
        GetAbsolutePath(metadata.StorageName);

    /// <summary>
    /// Removes a file's metadata and temporary disk content.
    /// </summary>
    public bool Remove(Guid fileId)
    {
        if (!_files.TryRemove(fileId, out var metadata)) return false;

        var absolutePath = GetAbsolutePath(metadata.StorageName);
        if (File.Exists(absolutePath)) File.Delete(absolutePath);
        return true;
    }

    /// <summary>
    /// Deletes stale files from the dedicated temporary directory at application startup.
    /// </summary>
    private void ClearTemporaryFiles()
    {
        foreach (var filePath in Directory.EnumerateFiles(_storageDirectory))
        {
            File.Delete(filePath);
        }
    }

    /// <summary>
    /// Combines the private storage directory with a server-generated file name.
    /// </summary>
    private string GetAbsolutePath(string storageName) =>
        Path.Combine(_storageDirectory, storageName);

    /// <summary>
    /// Strips path components and control characters from an uploaded display name.
    /// </summary>
    private static string GetSafeFileName(string fileName)
    {
        var normalized = Path.GetFileName(fileName.Replace('\\', '/'));
        var safeName = new string(normalized.Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(safeName) || safeName is "." or "..") return "attachment";
        return safeName.Length <= 255 ? safeName : safeName[..255];
    }

    /// <summary>
    /// Keeps a valid media type without client-supplied parameters or falls back to binary data.
    /// </summary>
    private static string NormalizeContentType(string contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed) && !string.IsNullOrWhiteSpace(parsed.MediaType)
            ? parsed.MediaType!
            : "application/octet-stream";
}
