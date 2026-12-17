namespace FreeX.Core.Model;

/// <summary>
/// An embedded or linked worksheet OLE object. Imported objects retain their original package parts;
/// newly inserted generic packages carry their payload and preview for XLSX authoring. FreeX displays
/// the cached preview and does not activate the OLE server.
/// </summary>
public sealed class OleObjectModel
{
    /// <summary>Stable identity for command history and package writing.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>The OLE server program id (for example <c>Word.Document.12</c> or <c>Package</c>).</summary>
    public string? ProgId { get; set; }

    /// <summary>The embedded package's leaf file name, when FreeX created the object.</summary>
    public string? FileName { get; set; }

    /// <summary>Worksheet drawing name, independent of the embedded file name.</summary>
    public string? ShapeName { get; set; }

    public bool IsNameDirty { get; set; }

    public bool CanRename { get; set; }
    public bool CanReorder { get; set; }
    public int DrawingOrderIndex { get; set; } = -1;

    /// <summary>Valid CFB/OLE persistence bytes for a newly embedded generic Package object.</summary>
    public byte[]? EmbeddedPackageBytes { get; set; }

    /// <summary>Whether this object came from an existing package and should be preserved verbatim.</summary>
    public bool IsSourceLoaded { get; set; }

    /// <summary>The drawing shape id that ties the object to its legacy VML shape.</summary>
    public uint? ShapeId { get; set; }

    /// <summary>True when the object is shown as an icon (<c>dvAspect="DVASPECT_ICON"</c>).</summary>
    public bool DisplayAsIcon { get; set; }

    /// <summary>True when the object links to an external file instead of embedding it.</summary>
    public bool IsLinked { get; set; }

    /// <summary>The object's position on the sheet (0-based cells, EMU sub-cell offsets).</summary>
    public DrawingAnchorRange? Anchor { get; set; }

    /// <summary>Whether the source worksheet anchor must be updated on save.</summary>
    public bool IsAnchorDirty { get; set; }

    /// <summary>Whether the cached preview is visible on the worksheet.</summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>Whether the cached object is included in worksheet printing.</summary>
    public bool PrintObject { get; set; } = true;

    internal bool? SourceXlsxPrintObject { get; set; }

    /// <summary>Whether the package has a supported representation for visibility edits.</summary>
    public bool CanSetVisibility { get; set; }

    /// <summary>Whether the source drawing visibility must be updated on save.</summary>
    public bool IsVisibilityDirty { get; set; }
    /// <summary>The cached preview picture bytes (EMF, WMF, PNG, JPEG...), or null when none was found.</summary>
    public byte[]? PreviewImageBytes { get; set; }

    /// <summary>The preview picture content type, such as <c>image/x-emf</c> or <c>image/png</c>.</summary>
    public string? PreviewContentType { get; set; }

    /// <summary>Original package data used to restore an imported object after a save and undo.</summary>
    public OleObjectSourceCapsule? SourceCapsule { get; set; }

    /// <summary>Original loaded object used to resolve package parts for a sheet clone.</summary>
    public OleObjectModel? SourceObjectForClone { get; set; }
}

public sealed record OleObjectSourceCapsule(
    byte[] ObjectXml,
    byte[]? PayloadBytes,
    string? PayloadContentType,
    byte[]? PreviewBytes,
    string? PreviewContentType)
{
    public IReadOnlyList<OleObjectSourceRelationship> WorksheetRelationships { get; init; } = [];
    public string? VmlShapeXml { get; init; }
    public string? VmlPartPath { get; init; }
    public byte[]? VmlPartBytes { get; init; }
    public byte[]? VmlPreviewBytes { get; init; }
    public string? VmlPreviewContentType { get; init; }
    public IReadOnlyList<OleObjectSourceRelationship> VmlRelationships { get; init; } = [];
    public OleDrawingAnchorCapsule? DrawingAnchor { get; init; }
}

public sealed record OleObjectSourceRelationship(string Id, string Type, string Target, string? TargetMode);

/// <summary>One OLE compatibility anchor and the resources it references.</summary>
public sealed record OleDrawingAnchorCapsule(
    string DrawingPartPath,
    string AnchorXml,
    IReadOnlyList<OleDrawingAnchorRelationship> Relationships);

public sealed record OleDrawingAnchorRelationship(
    string Id, string Type, string Target, string? TargetMode,
    string? PartPath, byte[]? PartBytes, string? ContentType);
