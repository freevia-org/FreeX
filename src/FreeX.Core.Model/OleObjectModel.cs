namespace FreeX.Core.Model;

/// <summary>
/// An embedded or linked OLE object (for example an embedded Word document, PDF, or packaged file)
/// loaded from a worksheet's <c>oleObjects</c> block. FreeX cannot activate or edit the object, but,
/// like Excel when the server application is missing, it shows the object's cached preview picture
/// (its "presentation" image, usually an EMF) at the object's anchor. The OLE package parts
/// themselves are round-tripped verbatim by the XLSX preservation layer, so this model is display
/// state only and is never written back.
/// </summary>
public sealed class OleObjectModel
{
    /// <summary>The OLE server program id (for example <c>Word.Document.12</c> or <c>Package</c>).</summary>
    public string? ProgId { get; set; }

    /// <summary>The drawing shape id that ties the object to its legacy VML shape.</summary>
    public uint? ShapeId { get; set; }

    /// <summary>True when the object is shown as an icon (<c>dvAspect="DVASPECT_ICON"</c>).</summary>
    public bool DisplayAsIcon { get; set; }

    /// <summary>True when the object links to an external file instead of embedding it.</summary>
    public bool IsLinked { get; set; }

    /// <summary>The object's position on the sheet (0-based cells, EMU sub-cell offsets).</summary>
    public DrawingAnchorRange? Anchor { get; set; }

    /// <summary>The cached preview picture bytes (EMF, WMF, PNG, JPEG...), or null when none was found.</summary>
    public byte[]? PreviewImageBytes { get; set; }

    /// <summary>The preview picture content type, such as <c>image/x-emf</c> or <c>image/png</c>.</summary>
    public string? PreviewContentType { get; set; }
}
