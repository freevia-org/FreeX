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
        Original = CopyWithNamespaceContext(original);
        RunProjection = CopyWithNamespaceContext(runProjection);
        ParagraphProjection = CopyWithNamespaceContext(paragraphProjection);
    }
    /// <summary>Whether the imported package authored a defaults root, including an empty one.</summary>
    public bool HasSourceRoot => Original is not null;
    public XElement? Original { get; }
    public XElement? RunProjection { get; }
    public XElement? ParagraphProjection { get; }
    public PreservedDocumentDefaults Duplicate() => new(Original, RunProjection, ParagraphProjection);

    private static XElement? CopyWithNamespaceContext(XElement? source)
    {
        if (source is null) return null;
        var copy = new XElement(source);
        var declared = copy.Attributes().Where(attribute => attribute.IsNamespaceDeclaration)
            .Select(attribute => attribute.Name).ToHashSet();
        // QName-valued attributes (including mc:Ignorable) depend on the original in-scope
        // declarations. Nearest ancestors win, and an existing local binding is never replaced.
        foreach (var ancestor in source.Ancestors())
            foreach (var attribute in ancestor.Attributes().Where(attribute => attribute.IsNamespaceDeclaration))
                if (declared.Add(attribute.Name)) copy.Add(new XAttribute(attribute));
        return copy;
    }
}
