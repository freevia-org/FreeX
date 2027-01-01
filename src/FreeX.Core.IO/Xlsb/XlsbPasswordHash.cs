using System.Globalization;
using System.Xml.Linq;

namespace FreeX.Core.IO.Xlsb;

/// <summary>
/// A protection password stored as a modern hash (SHA-512 with a salt and a spin count), as Excel
/// writes it in an .xlsb: BrtBookProtectionIso, BrtSheetProtectionIso and BrtCsProtectionIso, each
/// just before the record with the old 16-bit password, which is then 0. The hash is kept in the
/// attributes SpreadsheetML gives it (algorithmName, hashValue, saltValue, spinCount, or with a
/// prefix: workbookAlgorithmName...). Without these records, a password Excel set was lost on
/// reading, and the sheet or workbook was protected without one.
/// </summary>
internal static class XlsbPasswordHash
{
    /// <summary>A hash from the attributes with <paramref name="prefix"/> ("", "workbook" or "revisions").</summary>
    public sealed record Hash(string Algorithm, byte[] Value, byte[] Salt, uint SpinCount);

    public static Hash? From(XElement element, string prefix)
    {
        var algorithm = element.Attribute(Name(prefix, "AlgorithmName"))?.Value;
        var value = element.Attribute(Name(prefix, "HashValue"))?.Value;
        if (string.IsNullOrEmpty(algorithm) || string.IsNullOrEmpty(value))
            return null;
        try
        {
            var hash = Convert.FromBase64String(value);
            var salt = Convert.FromBase64String(element.Attribute(Name(prefix, "SaltValue"))?.Value ?? "");
            var spinCount = uint.TryParse(element.Attribute(Name(prefix, "SpinCount"))?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var spins)
                ? spins
                : 0;
            return hash.Length == 0 ? null : new Hash(algorithm, hash, salt, spinCount);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Whether the element has a modern hash that <see cref="From"/> cannot read.</summary>
    public static bool HasUnreadable(XElement element, string prefix) =>
        element.Attribute(Name(prefix, "HashValue")) is not null && From(element, prefix) is null;

    /// <summary>IPD (MS-XLSB 2.5.101): the hash, the salt and the algorithm's name; empty for none.</summary>
    public static XlsbRecordBuilder Write(XlsbRecordBuilder builder, Hash? hash) =>
        hash is null
            ? builder.I32(0).I32(0).NullableWideString(null)
            : builder.I32(hash.Value.Length).Bytes(hash.Value).I32(hash.Salt.Length).Bytes(hash.Salt).NullableWideString(hash.Algorithm);

    /// <summary>Reads an IPD and sets its attributes on <paramref name="element"/>; false for an empty one.</summary>
    public static bool Read(XlsbPayloadReader reader, uint spinCount, XElement element, string prefix)
    {
        var hash = reader.Bytes(reader.I32()).ToArray();
        var salt = reader.Bytes(reader.I32()).ToArray();
        var algorithm = reader.NullableWideString();
        if (hash.Length == 0 || string.IsNullOrEmpty(algorithm))
            return false;
        element.SetAttributeValue(Name(prefix, "AlgorithmName"), algorithm);
        element.SetAttributeValue(Name(prefix, "HashValue"), Convert.ToBase64String(hash));
        element.SetAttributeValue(Name(prefix, "SaltValue"), Convert.ToBase64String(salt));
        element.SetAttributeValue(Name(prefix, "SpinCount"), spinCount.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>
    /// Reads a protection Iso record's hashes into a new element: null when the record is shorter
    /// than its layout or a length in it is out of range. The record after it still sets the
    /// protection, so a damaged hash leaves the sheet or workbook protected without a password
    /// (as before these records were read), rather than failing the whole file.
    /// </summary>
    public static XElement? TryRead(XName name, Action<XElement> read)
    {
        var element = new XElement(name);
        try
        {
            read(element);
            return element;
        }
        catch (Exception exception) when (exception is InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    // algorithmName for a sheet, workbookAlgorithmName for a workbook.
    private static string Name(string prefix, string suffix) =>
        prefix.Length == 0 ? char.ToLowerInvariant(suffix[0]) + suffix[1..] : prefix + suffix;
}
