using System.Globalization;
using System.Text;

namespace Free.Shared.Pdf;

/// <summary>Wire encoding for external PDF URI actions. Authored targets and tooltip text stay
/// unchanged. This does not resolve relative references or normalize paths, escapes or fragments.</summary>
internal static class PdfLinkTargetEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private const string Hex = "0123456789ABCDEF";

    internal static string EncodeExternalUri(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Contains('\0'))
            throw new ArgumentException("PDF URI targets cannot contain NUL.", nameof(target));
        _ = StrictUtf8.GetByteCount(target); // Reject invalid UTF16 instead of substituting a target.
        target = EncodeHttpDnsHost(target);
        var result = new StringBuilder(target.Length);
        Span<byte> bytes = stackalloc byte[4];
        for (var index = 0; index < target.Length; index++)
        {
            var character = target[index];
            if (character == '%' && index + 2 < target.Length
                && Uri.IsHexDigit(target[index + 1]) && Uri.IsHexDigit(target[index + 2]))
            {
                result.Append(target, index, 3); index += 2;
            }
            else if (IsUriAscii(character)) result.Append(character);
            else
            {
                var rune = Rune.GetRuneAt(target, index);
                var count = rune.EncodeToUtf8(bytes);
                for (var offset = 0; offset < count; offset++)
                    result.Append('%').Append(Hex[bytes[offset] >> 4]).Append(Hex[bytes[offset] & 15]);
                index += rune.Utf16SequenceLength - 1;
            }
        }
        return result.ToString();
    }

    private static bool IsUriAscii(char value) => value is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
        or >= '0' and <= '9' or '-' or '.' or '_' or '~' or ':' or '/' or '?' or '#' or '[' or ']'
        or '@' or '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=';

    private static string EncodeHttpDnsHost(string target)
    {
        var start = target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8
            : target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7 : -1;
        if (start < 0 || start == target.Length) return target;
        var end = target.IndexOfAny(['/', '?', '#'], start);
        if (end < 0) end = target.Length;
        if (end == start) return target;
        var userInfo = target.LastIndexOf('@', end - 1, end - start);
        if (userInfo >= start) start = userInfo + 1;
        if (start == end || target[start] == '[') return target; // Preserve bracketed IP literals.
        var port = target.IndexOf(':', start, end - start);
        if (port >= 0) end = port;
        var host = target[start..end];
        if (!host.Any(character => character > 0x7f)) return target;
        // Convert only a Unicode HTTP(S) DNS authority. Do not reconstruct the complete URI with
        // Uri.AbsoluteUri: that would also change authored escaping, path and delimiter spelling.
        var ascii = new IdnMapping { UseStd3AsciiRules = true, AllowUnassigned = false }.GetAscii(host);
        return target[..start] + ascii + target[end..];
    }

    internal static void ValidateEmittedExternalUris(PdfContentDocument document)
    {
        foreach (var page in document.Pages) Validate(PdfAnnotationPlanner.BuildLinkAnnotations(page));
    }

    internal static void ValidateEmittedExternalUris(PdfRasterDocument document)
    {
        foreach (var page in document.Pages)
            Validate(PdfAnnotationPlanner.BuildLinkAnnotations(page.WidthPoints, page.HeightPoints, page.LinkOverlays));
    }

    private static void Validate(IEnumerable<PdfLinkAnnotationPlan> links)
    {
        foreach (var link in links)
            if (!string.IsNullOrEmpty(link.Uri)) _ = EncodeExternalUri(link.Uri);
    }
}
