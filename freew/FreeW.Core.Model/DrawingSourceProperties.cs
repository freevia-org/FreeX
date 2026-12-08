namespace FreeW.Core.Model;

/// <summary>Exact authored names at the outer wp:docPr and inner object cNvPr roles.
/// Null means uncaptured/absent; an empty authored name remains an empty name. IDs are not retained.</summary>
public sealed record DrawingNonVisualNames(string? ContainerName = null, string? ObjectName = null);

public enum ShapeTextAnchor { Top, Center, Bottom, Justified, Distributed }

/// <summary>Authored WPS text-body values, without inventing defaults for absent attributes.
/// Insets use the schema's signed coordinate32 EMUs, separately from drawing extent coordinates.</summary>
public sealed record ShapeTextBodyProperties(
    int? LeftInsetEmu = null, int? TopInsetEmu = null,
    int? RightInsetEmu = null, int? BottomInsetEmu = null,
    ShapeTextAnchor? Anchor = null, bool? AnchorCenter = null);
