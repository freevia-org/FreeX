using System.IO;

namespace FreeX.App.Services;

/// <summary>How the Insert ▸ Object dialog should place the chosen file on the sheet.</summary>
public enum InsertObjectRendering
{
    /// <summary>The file is an image; embed its bytes directly as a picture (true visual content).</summary>
    EmbedImageAsPicture,

    /// <summary>A non-image file uses a labeled icon preview.</summary>
    IconPlaceholder
}

/// <summary>Why an Insert ▸ Object request could not be planned.</summary>
public enum InsertObjectValidationError
{
    None,
    MissingFilePath,
    FileNotFound
}

/// <summary>File information and preview selection for an Insert Object operation.</summary>
public sealed record InsertObjectPlan(
    InsertObjectRendering Rendering,
    string FilePath,
    string DisplayName,
    string? ImageContentType,
    bool LinkToFile,
    string? LinkPath);

/// <summary>
/// Validates Insert Object requests and selects a preview. Hosts can embed generic packages with
/// image or icon previews. Linked images use the picture workflow. Other linked files use a
/// labeled placeholder that records the source path.
/// </summary>
public static class InsertObjectPlanner
{
    /// <summary>The image MIME content type for an extension, or <c>null</c> when the file is not a supported image.</summary>
    public static string? ImageContentTypeForPath(string path) =>
        InsertPictureCommandFactory.ContentTypeForPath(path);

    /// <summary>True when the path has a supported image extension (and would embed as real picture content).</summary>
    public static bool IsEmbeddableImagePath(string path) =>
        InsertPictureCommandFactory.IsSupportedImagePath(path);

    /// <summary>
    /// Validates a create-from-file request and produces an <see cref="InsertObjectPlan"/>.
    /// <paramref name="fileExists"/> is supplied by the caller so the planner stays free of filesystem
    /// I/O (the UI shell already has the chosen file handle); pass <c>true</c> when the file is
    /// known to exist (e.g. it came from a storage picker).
    /// </summary>
    public static bool TryPlan(
        string? filePath,
        bool fileExists,
        bool linkToFile,
        out InsertObjectPlan plan,
        out InsertObjectValidationError error)
    {
        plan = null!;

        if (string.IsNullOrWhiteSpace(filePath))
        {
            error = InsertObjectValidationError.MissingFilePath;
            return false;
        }

        if (!fileExists)
        {
            error = InsertObjectValidationError.FileNotFound;
            return false;
        }

        var trimmed = filePath.Trim();
        var displayName = DisplayNameForPath(trimmed);
        var imageContentType = ImageContentTypeForPath(trimmed);
        var rendering = imageContentType is not null
            ? InsertObjectRendering.EmbedImageAsPicture
            : InsertObjectRendering.IconPlaceholder;

        plan = new InsertObjectPlan(
            rendering,
            trimmed,
            displayName,
            imageContentType,
            linkToFile,
            linkToFile ? trimmed : null);
        error = InsertObjectValidationError.None;
        return true;
    }

    /// <summary>The file name (without directory) shown on the placeholder; falls back to the raw path.</summary>
    public static string DisplayNameForPath(string path)
    {
        try
        {
            var name = Path.GetFileName(path);
            return string.IsNullOrWhiteSpace(name) ? path : name;
        }
        catch (ArgumentException)
        {
            return path;
        }
    }
}
