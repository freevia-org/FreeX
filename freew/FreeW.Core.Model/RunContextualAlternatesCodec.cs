using Free.Shared.Opc;
using System.Xml;
using System.Xml.Linq;

namespace FreeW.Core.Model;

/// <summary>Typed projection and explicit authoring of the raw <c>w14:cntxtAlts</c> slot.</summary>
public static class RunContextualAlternatesCodec
{
    private const int MaxXmlCharacters = 16 * 1024;
    private static readonly XNamespace W14 = RunTextEffects.Namespace;

    /// <summary>
    /// Writes an explicit value. False emits a namespaced zero rather than omitting the slot,
    /// so it can override an inherited true value. Existing raw XML is unchanged unless edited.
    /// </summary>
    public static string Write(bool enabled) =>
        new XElement(W14 + "cntxtAlts",
            new XAttribute(W14 + "val", enabled ? "1" : "0"),
            new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName))
            .ToString(SaveOptions.DisableFormatting);

    /// <summary>
    /// Reads the exact w14 Boolean vocabulary: a present element without val means true;
    /// true/1 and false/0 are the valid attribute values. Absence or uninterpretable input returns
    /// null. The raw source is never rewritten. Treating invalid input as off in a renderer is a
    /// conservative FreeW fallback, not a claim about Word's repair of malformed documents.
    /// </summary>
    public static bool? Read(string? xml)
    {
        if (xml is null || xml.Length > MaxXmlCharacters || string.IsNullOrWhiteSpace(xml))
            return null;

        try
        {
            using var input = new StringReader(xml);
            var settings = SecureXmlReaderSettings.Create(MaxXmlCharacters);
            settings.IgnoreComments = true;
            settings.IgnoreProcessingInstructions = true;
            settings.IgnoreWhitespace = true;
            using var reader = XmlReader.Create(input, settings);
            var element = XDocument.Load(reader).Root;
            if (element is null || element.Name != W14 + "cntxtAlts" || element.HasElements
                || !string.IsNullOrWhiteSpace(element.Value)
                || element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != W14 + "val"))
                return null;

            return element.Attribute(W14 + "val")?.Value switch
            {
                null or "true" or "1" => true,
                "false" or "0" => false,
                _ => null,
            };
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
