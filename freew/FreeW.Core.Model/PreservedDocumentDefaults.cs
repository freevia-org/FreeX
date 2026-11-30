using System.Xml.Linq;

namespace FreeW.Core.Model;

/// <summary>
/// Imported document-default declarations, including an absent or empty root. Known-property XML
/// projections freeze the resolved values at read without exposing source provenance to layout.
/// Unchanged source XML survives save; edits overlay the changed known projection only.
/// </summary>
public sealed class PreservedDocumentDefaults
{
    public PreservedDocumentDefaults(XElement? original, XElement? runProjection, XElement? paragraphProjection)
    {
        Original = original is null ? null : new XElement(original);
        RunProjection = runProjection is null ? null : new XElement(runProjection);
        ParagraphProjection = paragraphProjection is null ? null : new XElement(paragraphProjection);
    }
    /// <summary>Whether the imported package authored a defaults root, including an empty one.</summary>
    public bool HasSourceRoot => Original is not null;
    public XElement? Original { get; }
    public XElement? RunProjection { get; }
    public XElement? ParagraphProjection { get; }
    public PreservedDocumentDefaults Duplicate() => new(Original, RunProjection, ParagraphProjection);
}
