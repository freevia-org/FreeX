using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>
/// Keeps markup-compatibility blocks a worksheet carries over from its source (Excel wraps form
/// controls and OLE objects in <c>mc:AlternateContent</c>) readable by Excel, which refuses the
/// whole package, even with Open and Repair, when:
/// <list type="bullet">
/// <item>an <c>mc:Choice Requires</c> prefix has no namespace in scope. The block is copied out of
/// a source worksheet that declared <c>xmlns:x14</c> on its root, and the rebuilt root does not;</item>
/// <item>the block is out of CT_Worksheet order, for example <c>controls</c> after
/// <c>tableParts</c>.</item>
/// </list>
/// </summary>
internal static class XlsxWorksheetMarkupCompatibilityNormalizer
{
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    // The prefixes Excel writes in mc:Choice Requires, with the namespaces Excel binds them to.
    private static readonly Dictionary<string, string> KnownPrefixes = new(StringComparer.Ordinal)
    {
        ["x14"] = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main",
        ["x14ac"] = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac",
        ["x15"] = "http://schemas.microsoft.com/office/spreadsheetml/2010/11/main",
        ["x15ac"] = "http://schemas.microsoft.com/office/spreadsheetml/2010/11/ac",
        ["x12ac"] = "http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac",
        ["xr"] = "http://schemas.microsoft.com/office/spreadsheetml/2014/revision",
        ["xr2"] = "http://schemas.microsoft.com/office/spreadsheetml/2015/revision2",
        ["xr3"] = "http://schemas.microsoft.com/office/spreadsheetml/2016/revision3",
        ["a14"] = "http://schemas.microsoft.com/office/drawing/2010/main",
        ["sle15"] = "http://schemas.microsoft.com/office/drawing/2012/slicer",
        ["cx1"] = "http://schemas.microsoft.com/office/drawing/2015/9/8/chartex",
    };

    public static bool NormalizeWorksheetRoot(XElement root)
    {
        var changed = DeclareRequiredPrefixes(root);
        changed |= OrderAlternateContentBlocks(root);
        return changed;
    }

    private static bool DeclareRequiredPrefixes(XElement root)
    {
        var changed = false;
        foreach (var choice in root.Descendants(Mc + "Choice"))
        {
            var requires = (string?)choice.Attribute("Requires");
            if (string.IsNullOrWhiteSpace(requires))
                continue;

            foreach (var prefix in requires.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (choice.GetNamespaceOfPrefix(prefix) is not null ||
                    !KnownPrefixes.TryGetValue(prefix, out var ns))
                {
                    continue;
                }

                choice.SetAttributeValue(XNamespace.Xmlns + prefix, ns);
                changed = true;
            }
        }

        return changed;
    }

    // An AlternateContent block takes the schema position of the worksheet element it wraps
    // (controls, oleObjects). Elements outside CT_Worksheet keep the position of what precedes them.
    private static bool OrderAlternateContentBlocks(XElement root)
    {
        var children = root.Elements().ToList();
        if (!children.Any(child => child.Name == Mc + "AlternateContent"))
            return false;

        var keys = new int[children.Count];
        var previous = -1;
        var sorted = true;
        for (var i = 0; i < children.Count; i++)
        {
            var key = XlsxWorksheetElementOrder.GetOrder(children[i].Name) ?? WrappedOrder(children[i]) ?? previous;
            if (key < previous)
                sorted = false;
            keys[i] = key;
            previous = Math.Max(previous, key);
        }

        if (sorted)
            return false;

        var ordered = children
            .Select((child, index) => (child, key: keys[index], index))
            .OrderBy(item => item.key)
            .ThenBy(item => item.index)
            .Select(item => item.child)
            .ToList();
        foreach (var child in children)
            child.Remove();
        root.Add(ordered);
        return true;
    }

    private static int? WrappedOrder(XElement element)
    {
        if (element.Name != Mc + "AlternateContent")
            return null;

        var branch = element.Element(Mc + "Choice") ?? element.Element(Mc + "Fallback");
        return branch?.Elements()
            .Select(child => XlsxWorksheetElementOrder.GetOrder(child.Name))
            .FirstOrDefault(order => order is not null);
    }
}
