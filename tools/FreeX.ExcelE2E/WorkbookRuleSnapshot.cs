using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeX.ExcelE2E;

// Read the actual saved rules. ClosedXML's high-level rule properties omit important
// details (in particular differential styles and validation prompts).
internal static class WorkbookRuleSnapshot
{
    internal sealed record Fact(string Kind, string Sheet, string Where, string Value);

    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Extended = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly XNamespace ExcelMain = "http://schemas.microsoft.com/office/excel/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    internal static IReadOnlyList<Fact> Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return Read(zip);
    }

    internal static IReadOnlyList<Fact> Read(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        return Read(zip);
    }

    private static IReadOnlyList<Fact> Read(ZipArchive zip)
    {
        XElement? Load(string part)
        {
            if (zip.GetEntry(part) is not { } entry) return null;
            using var stream = entry.Open();
            return XElement.Load(stream);
        }

        var workbook = Load("xl/workbook.xml");
        var relationships = Load("xl/_rels/workbook.xml.rels");
        if (workbook is null || relationships is null) return [];
        var rels = relationships.Elements(PackageRel + "Relationship")
            .Where(r => (string?)r.Attribute("TargetMode") != "External")
            .ToDictionary(r => (string)r.Attribute("Id")!, r => Resolve("xl/workbook.xml", (string)r.Attribute("Target")!));
        var styles = Load("xl/styles.xml");
        var dxfs = styles?.Element(Main + "dxfs")?.Elements(Main + "dxf").ToArray() ?? [];
        var facts = new List<Fact>();
        foreach (var sheet in workbook.Descendants(Main + "sheet"))
        {
            var name = (string)sheet.Attribute("name")!;
            var id = (string?)sheet.Attribute(Rel + "id");
            if (id is null || !rels.TryGetValue(id, out var part) || Load(part) is not { } xml) continue;

            var rules = xml.Elements(Main + "conditionalFormatting")
                .SelectMany(group => group.Elements(Main + "cfRule")
                    .Select(rule => (Range: (string?)group.Attribute("sqref") ?? "", Rule: rule)))
                .OrderBy(item => int.TryParse((string?)item.Rule.Attribute("priority"), out var p) ? p : int.MaxValue)
                .ToArray();
            for (var i = 0; i < rules.Length; i++)
            {
                var (range, rule) = rules[i];
                var dxfId = (string?)rule.Attribute("dxfId");
                var style = dxfId is null ? "" :
                    int.TryParse(dxfId, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < dxfs.Length
                        ? Canonical(dxfs[index]) : "missing-dxf:" + dxfId;
                var copy = new XElement(rule);
                copy.Attribute("priority")?.Remove();
                copy.Attribute("dxfId")?.Remove();
                foreach (var link in copy.Descendants(Extended + "id").ToArray())
                    link.Parent?.Remove();
                foreach (var emptyExtensions in copy.Descendants(Main + "extLst").Where(e => !e.HasElements).ToArray())
                    emptyExtensions.Remove();
                RemoveFalseDefaults(copy, "stopIfTrue", "equalAverage", "bottom", "percent");
                if ((string?)copy.Attribute("aboveAverage") is "1" or "true")
                    copy.Attribute("aboveAverage")?.Remove();
                facts.Add(new("condFormat", name, $"#{i}", range + "|" + Canonical(copy) + "|dxf=" + style));
            }

            var validations = xml.Elements(Main + "dataValidations").Elements(Main + "dataValidation")
                .Select(rule =>
                {
                    var copy = new XElement(rule);
                    RemoveFalseDefaults(copy, "allowBlank", "showDropDown", "showInputMessage", "showErrorMessage");
                    if ((string?)copy.Attribute("type") == "none") copy.Attribute("type")?.Remove();
                    if ((string?)copy.Attribute("operator") == "between") copy.Attribute("operator")?.Remove();
                    if ((string?)copy.Attribute("errorStyle") == "stop") copy.Attribute("errorStyle")?.Remove();
                    if ((string?)copy.Attribute("imeMode") == "noControl") copy.Attribute("imeMode")?.Remove();
                    return Canonical(copy);
                })
                .Order(StringComparer.Ordinal).ToArray();
            for (var i = 0; i < validations.Length; i++)
                facts.Add(new("validation", name, $"#{i}", validations[i]));

            // Excel also stores newer rules in worksheet extensions. Their presence
            // matters even when a legacy fallback rule exists alongside them.
            var extendedRules = xml.Descendants(Extended + "conditionalFormatting")
                .SelectMany(group => group.Elements(Extended + "cfRule")
                    .Select(rule => (Range: (string?)group.Element(ExcelMain + "sqref") ?? "", Rule: rule)))
                .OrderBy(item => int.TryParse((string?)item.Rule.Attribute("priority"), out var p) ? p : int.MaxValue)
                .ToArray();
            for (var i = 0; i < extendedRules.Length; i++)
            {
                var (range, rule) = extendedRules[i];
                var copy = new XElement(rule);
                copy.Attribute("priority")?.Remove();
                copy.Attribute("id")?.Remove();
                facts.Add(new("condFormatExtended", name, $"#{i}", range + "|" + Canonical(copy)));
            }

            var extendedValidations = xml.Descendants(Extended + "dataValidation")
                .Select(rule =>
                {
                    var copy = new XElement(rule);
                    foreach (var attribute in copy.Attributes().Where(a => a.Name.LocalName == "uid").ToArray())
                        attribute.Remove();
                    RemoveFalseDefaults(copy, "allowBlank", "showDropDown", "showInputMessage", "showErrorMessage");
                    return Canonical(copy);
                })
                .Order(StringComparer.Ordinal).ToArray();
            for (var i = 0; i < extendedValidations.Length; i++)
                facts.Add(new("validationExtended", name, $"#{i}", extendedValidations[i]));
        }
        return facts;
    }

    private static string Resolve(string source, string target)
    {
        var baseUri = new Uri("https://package.invalid/" + source);
        return new Uri(baseUri, target).AbsolutePath.TrimStart('/');
    }

    private static void RemoveFalseDefaults(XElement element, params string[] names)
    {
        foreach (var name in names)
        {
            var attribute = element.Attribute(name);
            if (attribute?.Value is "0" or "false") attribute.Remove();
        }
    }

    // Namespace prefixes, attribute ordering and the optional leading '=' on formulas
    // do not change a rule. Preserve text case and whitespace inside formula literals.
    private static string Canonical(XElement element)
    {
        var attributes = element.Attributes().Where(a => !a.IsNamespaceDeclaration)
            .OrderBy(a => a.Name.ToString(), StringComparer.Ordinal)
            .Select(a => a.Name.LocalName + "=" + JsonSerializer.Serialize(NormalizeAttribute(a)));
        var text = element.HasElements ? "" : element.Value;
        if (element.Name.LocalName is "formula" or "formula1" or "formula2" or "f")
            text = text.TrimStart('=');
        return element.Name.LocalName + "(" + string.Join(",", attributes) + ")" +
            JsonSerializer.Serialize(text) + "[" + string.Join(",", element.Elements().Select(Canonical)) + "]";
    }

    private static string NormalizeAttribute(XAttribute attribute) =>
        attribute.Name.LocalName is "stopIfTrue" or "aboveAverage" or "equalAverage" or "bottom" or
            "percent" or "allowBlank" or "showDropDown" or "showInputMessage" or "showErrorMessage"
            ? attribute.Value switch { "true" => "1", "false" => "0", _ => attribute.Value }
            : attribute.Value;
}
