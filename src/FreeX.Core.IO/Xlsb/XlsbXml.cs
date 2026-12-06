using System.Globalization;
using System.Xml.Linq;

namespace FreeX.Core.IO.Xlsb;

/// <summary>Small helpers for reading SpreadsheetML attributes and writing BIFF12 color/bool values.</summary>
internal static class XlsbXml
{
    public static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    public static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static XName M(string localName) => Main + localName;

    public static string? Attr(this XElement element, string name) => element.Attribute(name)?.Value;

    public static int IntAttr(this XElement element, string name, int fallback = 0) =>
        int.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : double.TryParse(element.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) &&
              d >= int.MinValue && d <= int.MaxValue
                ? (int)d
                : fallback;

    public static uint UIntAttr(this XElement element, string name, uint fallback = 0) =>
        uint.TryParse(element.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    public static double DoubleAttr(this XElement element, string name, double fallback = 0) =>
        double.TryParse(element.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    public static bool BoolAttr(this XElement element, string name, bool fallback = false)
    {
        var value = element.Attribute(name)?.Value;
        return value switch
        {
            null => fallback,
            "1" or "true" or "on" => true,
            "0" or "false" or "off" => false,
            _ => fallback,
        };
    }

    /// <summary>
    /// Writes a BIFF12 color (BrtColor, 8 bytes): flags (fValidRGB + xColorType), index, tint, RGBA.
    /// A missing element writes "automatic".
    /// </summary>
    public static void WriteColor(XlsbRecordBuilder builder, XElement? color, int autoIndex = 0x40)
    {
        if (color is null || color.BoolAttr("auto"))
        {
            builder.U8(0x01).U8(autoIndex).U16(0).U32(0xFF000000);
            return;
        }

        var tint = TintToShort(color.DoubleAttr("tint"));
        var rgbText = color.Attr("rgb");
        if (color.Attribute("theme") is not null)
        {
            builder.U8(0x07).U8(color.IntAttr("theme")).U16(tint).U32(0xFF000000);
            return;
        }
        if (color.Attribute("indexed") is not null)
        {
            builder.U8(0x03).U8(Math.Clamp(color.IntAttr("indexed"), 0, 255)).U16(tint).U32(0xFF000000);
            return;
        }
        if (rgbText is not null && uint.TryParse(rgbText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
        {
            if (rgbText.Length <= 6)
                argb |= 0xFF000000;
            var a = (byte)(argb >> 24);
            var r = (byte)(argb >> 16);
            var g = (byte)(argb >> 8);
            var b = (byte)argb;
            builder.U8(0x05).U8(0xFF).U16(tint).U8(r).U8(g).U8(b).U8(a);
            return;
        }

        builder.U8(0x01).U8(autoIndex).U16(0).U32(0xFF000000);
    }

    private static int TintToShort(double tint)
    {
        tint = Math.Clamp(tint, -1, 1);
        return tint < 0 ? (int)Math.Round(tint * 32768) : (int)Math.Round(tint * 32767);
    }

    /// <summary>Reads a BIFF12 color back into a SpreadsheetML color element (null for automatic).</summary>
    public static XElement? ReadColor(XlsbPayloadReader reader, string elementName)
    {
        var flags = reader.U8();
        var index = reader.U8();
        var tintRaw = reader.I16();
        var r = reader.U8();
        var g = reader.U8();
        var b = reader.U8();
        var a = reader.U8();
        var element = new XElement(M(elementName));
        switch (flags >> 1)
        {
            case 0:
                element.SetAttributeValue("auto", "1");
                break;
            case 1:
                element.SetAttributeValue("indexed", index.ToString(CultureInfo.InvariantCulture));
                break;
            case 2:
                element.SetAttributeValue("rgb", $"{a:X2}{r:X2}{g:X2}{b:X2}");
                break;
            case 3:
                element.SetAttributeValue("theme", index.ToString(CultureInfo.InvariantCulture));
                break;
            default:
                return null;
        }
        if (tintRaw != 0)
        {
            var tint = tintRaw < 0 ? tintRaw / 32768.0 : tintRaw / 32767.0;
            element.SetAttributeValue("tint", tint.ToString("R", CultureInfo.InvariantCulture));
        }
        return element;
    }

    public static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);
}
