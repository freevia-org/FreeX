using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Keeps a link to another workbook pointing at the same file when the workbook is saved to another
/// folder, as Excel's Save As does. A link is stored relative to the workbook's own file
/// (<c>Src.xlsx</c>, <c>sub/Deep.xlsx</c>), so written unchanged into another folder it would name a
/// file next to the new copy. Excel rewrites it for the new place: relative when the linked file is
/// in the new folder or below it, from the root of the drive when it is on the same drive
/// (<c>/Users/me/a/Src.xlsx</c>), and as a full path otherwise. On a system without drives an
/// .xlsx gets a path up and down from the new folder (<c>../a/Src.xlsx</c>), which Excel follows
/// on Windows too; an .xls a full path, since Excel does not follow a parent folder there. A link
/// that already names its file in full, or a web address, is left as it is.
/// <para>The workbook's own record of its links (its formulas, and the opened file's parts) stays
/// relative to the file it was opened from, so every save, a Save As and each Save after it,
/// rewrites them from there for its own folder, and a failed save changes nothing.</para>
/// </summary>
internal static class ExternalLinkPathRebase
{
    /// <summary>
    /// The folders a save moves the workbook between, or null when the links can stay as they are:
    /// the paths are unknown, or the folder does not change.
    /// </summary>
    public static (string From, string To)? Folders(Workbook workbook)
    {
        if (workbook.ExternalLinkBasePath is not { Length: > 0 } basePath ||
            workbook.ExternalLinkSavePath is not { Length: > 0 } savePath)
        {
            return null;
        }

        try
        {
            var from = Path.GetDirectoryName(Path.GetFullPath(basePath));
            var to = Path.GetDirectoryName(Path.GetFullPath(savePath));
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) ||
                string.Equals(TrimSeparator(from), TrimSeparator(to), PathComparison))
            {
                return null;
            }

            return (from, to);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null; // Not a file path FreeX can work with: the links stay as they are.
        }
    }

    /// <summary>
    /// The full path of a linked workbook whose stored path is relative to <paramref name="from"/>
    /// (or to its drive's root), or null when the path is a web address or already names the file
    /// in full.
    /// </summary>
    public static string? ResolveRelative(string storedPath, string from)
    {
        var path = storedPath.Trim();
        if (path.Length == 0 || path.Contains("://", StringComparison.Ordinal) ||
            path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        path = Uri.UnescapeDataString(path);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
            (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0])))
        {
            return null;
        }

        // Either separator: an .xls keeps backslashes, an .xlsx forward slashes.
        path = path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        try
        {
            if (path[0] == Path.DirectorySeparatorChar)
                return Path.GetFullPath(Path.GetPathRoot(from) + path.TrimStart(Path.DirectorySeparatorChar));
            return Path.GetFullPath(Path.Combine(from, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null; // An unusable path: left as it was.
        }
    }

    /// <summary>
    /// The linked workbook's path relative to <paramref name="to"/>, with the system's separators,
    /// when it is in that folder or below it; otherwise null.
    /// </summary>
    public static string? RelativeBelow(string fullPath, string to)
    {
        var folder = TrimSeparator(to) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(folder, PathComparison) ? fullPath[folder.Length..] : null;
    }

    /// <summary>The target of an .xlsx <c>externalLinkPath</c> relationship, as Excel writes it.</summary>
    public static string XlsxTarget(string fullPath, string to)
    {
        if (RelativeBelow(fullPath, to) is { } relative)
            return Escape(relative.Replace('\\', '/'));

        // A path from the root of the drive the new folder is on.
        var root = Path.GetPathRoot(fullPath) ?? "";
        if (root.Length == 3 && root.EndsWith(@":\", StringComparison.Ordinal) &&
            string.Equals(root, Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
        {
            return "/" + Escape(fullPath[root.Length..].Replace('\\', '/'));
        }

        // A system without drives: relative, up and down from the new folder, which Excel on any
        // system follows ("../a/Src.xlsx"); a full /tmp/... path names nothing on Windows.
        if (fullPath.StartsWith('/'))
            return Escape(Path.GetRelativePath(to, fullPath).Replace('\\', '/'));

        return "file:///" + Escape(fullPath);
    }

    /// <summary>The path an .xls SUPBOOK record keeps, before encoding, with backslashes: relative
    /// below the new folder, or in full (from the root, on a system without drives).</summary>
    public static string XlsPath(string fullPath, string to) =>
        (RelativeBelow(fullPath, to) ?? fullPath).Replace('/', '\\');

    private static string Escape(string path) => path.Replace("%", "%25", StringComparison.Ordinal).Replace(" ", "%20", StringComparison.Ordinal);

    // File names differ only in case on Linux; Windows and macOS file systems ignore it.
    private static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static string TrimSeparator(string path) => path.TrimEnd('\\', '/');
}
