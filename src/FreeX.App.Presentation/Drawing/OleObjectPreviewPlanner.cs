using System.Runtime.CompilerServices;
using FreeX.App.Presentation.Drawing.Metafile;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Drawing;

/// <summary>How an OLE object's cached preview should be drawn.</summary>
public enum OleObjectPreviewKind
{
    /// <summary>No usable preview: hosts draw a framed placeholder with <see cref="OleObjectPreviewPlan.Label"/>.</summary>
    Placeholder,

    /// <summary>A PNG/JPEG/GIF/BMP picture the host can decode directly from <see cref="OleObjectPreviewPlan.RasterBytes"/>.</summary>
    Raster,

    /// <summary>An EMF preview decoded to <see cref="OleObjectPreviewPlan.Metafile"/>.</summary>
    Metafile,
}

public sealed record OleObjectPreviewPlan(
    OleObjectPreviewKind Kind,
    byte[]? RasterBytes,
    MetafileDrawing? Metafile,
    string Label);

/// <summary>
/// Host-neutral decisions for drawing OLE objects on a worksheet. Like Excel without the server
/// application, FreeX shows the object's cached preview picture stretched to its anchor rectangle.
/// Decoded metafiles are cached per object so repainting does not re-parse them.
/// </summary>
public static class OleObjectPreviewPlanner
{
    private static readonly ConditionalWeakTable<OleObjectModel, OleObjectPreviewPlan> Cache = new();

    public static bool TryCreateAnchorRange(OleObjectModel oleObject, out DrawingAnchorRange? anchor)
    {
        anchor = oleObject.Anchor;
        return anchor is not null &&
               (anchor.To.Column > anchor.From.Column ||
                (anchor.To.Column == anchor.From.Column && anchor.To.ColumnOffsetEmu > anchor.From.ColumnOffsetEmu)) &&
               (anchor.To.Row > anchor.From.Row ||
                (anchor.To.Row == anchor.From.Row && anchor.To.RowOffsetEmu > anchor.From.RowOffsetEmu));
    }

    public static OleObjectPreviewPlan GetPlan(OleObjectModel oleObject)
    {
        ArgumentNullException.ThrowIfNull(oleObject);
        return Cache.GetValue(oleObject, CreatePlan);
    }

    private static OleObjectPreviewPlan CreatePlan(OleObjectModel oleObject)
    {
        var label = GetLabel(oleObject.ProgId);
        var bytes = oleObject.PreviewImageBytes;
        if (bytes is not { Length: > 0 })
            return new OleObjectPreviewPlan(OleObjectPreviewKind.Placeholder, null, null, label);

        if (EmfParser.IsEmf(bytes))
        {
            var drawing = EmfParser.TryParse(bytes);
            return drawing is { Commands.Count: > 0 }
                ? new OleObjectPreviewPlan(OleObjectPreviewKind.Metafile, null, drawing, label)
                : new OleObjectPreviewPlan(OleObjectPreviewKind.Placeholder, null, null, label);
        }

        return IsRaster(bytes)
            ? new OleObjectPreviewPlan(OleObjectPreviewKind.Raster, bytes, null, label)
            : new OleObjectPreviewPlan(OleObjectPreviewKind.Placeholder, null, null, label);
    }

    /// <summary>True for the picture formats both hosts decode natively (PNG, JPEG, GIF, BMP).</summary>
    public static bool IsRaster(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 4 &&
        ((bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G') ||
         (bytes[0] == 0xFF && bytes[1] == 0xD8) ||
         (bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F') ||
         (bytes[0] == (byte)'B' && bytes[1] == (byte)'M'));

    /// <summary>A short, readable name for the object kind, shown when there is no preview.</summary>
    public static string GetLabel(string? progId)
    {
        if (string.IsNullOrWhiteSpace(progId))
            return "Object";
        var p = progId.Trim();
        if (p.StartsWith("Word.", StringComparison.OrdinalIgnoreCase))
            return "Microsoft Word Document";
        if (p.StartsWith("Excel.Chart", StringComparison.OrdinalIgnoreCase))
            return "Microsoft Excel Chart";
        if (p.StartsWith("Excel.", StringComparison.OrdinalIgnoreCase))
            return "Microsoft Excel Worksheet";
        if (p.StartsWith("PowerPoint.", StringComparison.OrdinalIgnoreCase))
            return "Microsoft PowerPoint Presentation";
        if (p.StartsWith("Visio.", StringComparison.OrdinalIgnoreCase))
            return "Microsoft Visio Drawing";
        if (p.StartsWith("AcroExch.", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Acrobat.", StringComparison.OrdinalIgnoreCase))
            return "Adobe Acrobat Document";
        if (p.StartsWith("Equation.", StringComparison.OrdinalIgnoreCase))
            return "Equation";
        if (p.Equals("Package", StringComparison.OrdinalIgnoreCase))
            return "Package";
        return p;
    }
}
