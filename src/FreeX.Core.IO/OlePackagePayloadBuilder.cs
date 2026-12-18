using NPOI.HPSF;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO;

/// <summary>Wraps a file as an OLE Compound File generic Package object for embedding in an XLSX workbook.</summary>
public static class OlePackagePayloadBuilder
{
    public const string ProgId = "Package";

    private const string OleMarkerStreamName = "\u0001Ole";
    private const string PackageClsid = "{0003000C-0000-0000-C000-000000000046}";
    private static readonly byte[] OleMarkerBytes = [1, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Reads the original file from a generic Package payload.</summary>
    public static bool TryExtract(byte[]? payload, out string fileName, out byte[] bytes)
    {
        fileName = string.Empty;
        bytes = [];
        if (payload is not { Length: > 0 })
            return false;

        try
        {
            using var stream = new MemoryStream(payload, writable: false);
            var compound = new POIFSFileSystem(stream);
            var native = Ole10Native.CreateFromEmbeddedOleObject(compound);
            fileName = native.Label;
            bytes = native.DataBuffer;
            return !string.IsNullOrWhiteSpace(fileName) && bytes is not null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or FormatException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Creates a valid CFB payload containing the original file bytes and a standard OLE marker stream.</summary>
    public static byte[] Create(string fileName, string sourcePath, ReadOnlySpan<byte> fileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var leafName = Path.GetFileName(fileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(leafName))
            throw new ArgumentException("The embedded file must have a file name.", nameof(fileName));

        var native = new Ole10Native(leafName, sourcePath, sourcePath, fileBytes.ToArray());
        using var nativeStream = new MemoryStream();
        native.WriteOut(nativeStream);
        nativeStream.Position = 0;

        var compound = new POIFSFileSystem();
        compound.Root.StorageClsid = new ClassID(PackageClsid);
        compound.CreateDocument(nativeStream, Ole10Native.OLE10_NATIVE);
        using (var marker = new MemoryStream(OleMarkerBytes, writable: false))
            compound.CreateDocument(marker, OleMarkerStreamName);

        using var output = new MemoryStream();
        compound.WriteFileSystem(output);
        return output.ToArray();
    }
}
