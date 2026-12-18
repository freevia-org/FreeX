using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Reads a local linked picture only after the user requests a refresh.</summary>
public static class LinkedPicturePreviewLoader
{
    public const int MaxBytes = 32 * 1024 * 1024;

    public static bool TryResolveLocalPath(string? target, string? workbookPath, out string? path)
    {
        path = null;
        if (string.IsNullOrWhiteSpace(target) || target.StartsWith("//", StringComparison.Ordinal) || target.StartsWith(@"\\", StringComparison.Ordinal))
            return false;
        try
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out var uri))
            {
                if (!uri.IsFile || uri.IsUnc || !string.IsNullOrEmpty(uri.Host))
                    return false;
                path = Path.GetFullPath(uri.LocalPath);
                return true;
            }
            if (Path.IsPathFullyQualified(target))
            {
                path = Path.GetFullPath(target);
                return true;
            }
            if (string.IsNullOrWhiteSpace(workbookPath) || !Path.IsPathFullyQualified(workbookPath))
                return false;
            var directory = Path.GetDirectoryName(workbookPath);
            if (directory is null)
                return false;
            var decoded = Uri.UnescapeDataString(target);
            if (Path.IsPathRooted(decoded) || decoded.StartsWith(@"\\"))
                return false;
            path = Path.GetFullPath(decoded, directory);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UriFormatException or NotSupportedException)
        {
            return false;
        }
    }

    public static async Task<LinkedPicturePreview?> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var contentType = InsertObjectPlanner.ImageContentTypeForPath(path);
        if (contentType is null)
            return null;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length is <= 0 or > MaxBytes)
                return null;
            var bytes = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes, cancellationToken);
            return new LinkedPicturePreview(bytes, contentType);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
