using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Free.Shared.Pdf.Skia;

internal static partial class SkiaPdfCatalog
{
    private sealed record AnnotationUpdates(Dictionary<long, string> Objects, long NewObjectCount);

    // This reads only the classic dictionaries generated immediately above by our pinned Skia
    // writer. It is not an import parser. Every represented link must match an authored target,
    // rectangle and occurrence before any incremental bytes are appended.
    private static AnnotationUpdates BuildAnnotationUpdates(Stream stream, OriginalCrossReference xref,
        IReadOnlyList<long> pages, IReadOnlyList<PdfContentPage>? authoredPages,
        IReadOnlyList<IReadOnlyList<PdfLinkAnnotationPlan>> plans, Dictionary<long, string> pageUpdates)
    {
        var updates = new Dictionary<long, string>();
        var assignments = new Dictionary<(long Original, string Contents), long>();
        var seenObjects = new HashSet<long>();
        long next = xref.ObjectCount;
        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var originalPage = ReadPageDictionary(stream, xref, pages[pageIndex]);
            var array = AnnotationArrayPattern().Match(originalPage);
            if (!array.Success)
            {
                if (originalPage.Contains("/Annots", StringComparison.Ordinal))
                    throw new InvalidDataException("Skia PDF export produced an unexpected annotation array.");
                continue;
            }
            var canvasHeight = authoredPages?[pageIndex].HeightPoints ?? ReadGeneratedPageHeight(originalPage);
            var pending = plans[pageIndex].Select(plan => new PendingLink(plan)).ToArray();
            var references = PageReferencePattern().Matches(array.Groups["items"].Value);
            var revisedReferences = new List<long>(references.Count);
            var changedReference = false;
            foreach (Match reference in references)
            {
                if (!TryParseOffset(reference.Groups["number"].ValueSpan, out var number))
                    throw new InvalidDataException("Skia PDF export produced an invalid annotation reference.");
                var annotation = ReadPageDictionary(stream, xref, number, preserveByteText: true);
                if (!LinkSubtypePattern().IsMatch(annotation))
                { revisedReferences.Add(number); continue; }
                var (uri, destination) = ReadGeneratedTarget(stream, xref, annotation);
                var rect = AnnotationRectanglePattern().Match(annotation);
                if (!rect.Success) throw new InvalidDataException("Skia PDF export produced an unexpected link rectangle.");
                var coordinates = new[] { "left", "bottom", "right", "top" }.Select(name =>
                    double.Parse(rect.Groups[name].Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
                var candidates = pending.Where(item => !item.Used && (uri is not null
                    ? !string.IsNullOrEmpty(item.Plan.Uri) && NativeAnnotationText(item.Plan.Uri) == uri
                    : string.IsNullOrEmpty(item.Plan.Uri) && NativeAnnotationText(item.Plan.DestinationName!) == destination))
                    .Select(item => (Item: item, Distance: LinkDistance(item.Plan, canvasHeight, coordinates)))
                    .Where(item => item.Distance <= 1).OrderBy(item => item.Distance).ToArray();
                if (candidates.Length == 0)
                    throw new InvalidDataException("A generated Skia link no longer matches an authored annotation.");
                var selected = candidates[0].Item; selected.Used = true;
                var contents = selected.Plan.Tooltip ?? selected.Plan.Uri ?? selected.Plan.DestinationName ?? string.Empty;
                if (!assignments.TryGetValue((number, contents), out var assigned))
                {
                    assigned = seenObjects.Add(number) ? number : next++;
                    assignments.Add((number, contents), assigned);
                    updates.Add(assigned, WithAnnotationContents(annotation, contents));
                }
                changedReference |= assigned != number;
                revisedReferences.Add(assigned);
            }
            if (changedReference)
            {
                // Native object sharing must not conflate distinct authored tooltip occurrences.
                var page = pageUpdates.GetValueOrDefault(pages[pageIndex]) ?? originalPage;
                var currentArray = AnnotationArrayPattern().Match(page);
                var replacement = "/Annots [" + string.Join(" ", revisedReferences.Select(number =>
                    FormattableString.Invariant($"{number} 0 R"))) + "]";
                pageUpdates[pages[pageIndex]] = page.Remove(currentArray.Index, currentArray.Length).Insert(currentArray.Index, replacement);
            }
        }
        return new(updates, next - xref.ObjectCount);
    }

    private sealed class PendingLink(PdfLinkAnnotationPlan plan)
    { internal PdfLinkAnnotationPlan Plan { get; } = plan; internal bool Used { get; set; } }

    private static string NativeAnnotationText(string value)
    {
        // Pinned SkiaSharp 3.119.4 string annotation overloads use SKData.FromCString (ASCII).
        // Match that existing transport only; never normalize/rewrite the native URI or name.
        var bytes = Encoding.ASCII.GetBytes(value);
        var zero = Array.IndexOf(bytes, (byte)0);
        return Encoding.ASCII.GetString(bytes, 0, zero < 0 ? bytes.Length : zero);
    }

    private static double LinkDistance(PdfLinkAnnotationPlan plan, double height, IReadOnlyList<double> actual)
    {
        double[] expected = [(float)plan.Left, height - (float)plan.Bottom, (float)plan.Right, height - (float)plan.Top];
        return expected.Select((value, index) => Math.Abs(value - actual[index]) / (0.002 + Math.Abs(value) * 0.000001)).Max();
    }

    private static double ReadGeneratedPageHeight(string page)
    {
        var box = MediaBoxPattern().Match(page);
        var numbers = NumberPattern().Matches(box.Value).Select(match =>
            double.Parse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        if (numbers.Length != 4) throw new InvalidDataException("Skia PDF export produced an unexpected page box.");
        return numbers[3] - numbers[1];
    }

    private static (string? Uri, string? Destination) ReadGeneratedTarget(Stream stream, OriginalCrossReference xref, string dictionary)
    {
        var action = dictionary;
        var actionKey = AnnotationActionKeyPattern().Match(dictionary);
        if (actionKey.Success)
        {
            var valueOffset = actionKey.Index + actionKey.Length;
            if (dictionary.AsSpan(valueOffset).StartsWith("<<", StringComparison.Ordinal)) action = dictionary[valueOffset..];
            else
            {
                var reference = AnnotationActionReferencePattern().Match(dictionary, valueOffset);
                if (!reference.Success || !TryParseOffset(reference.Groups["number"].ValueSpan, out var number))
                    throw new InvalidDataException("Skia PDF export produced an invalid action reference.");
                action = ReadPageDictionary(stream, xref, number, preserveByteText: true);
            }
        }
        var uri = AnnotationUriPattern().Match(action);
        if (uri.Success) return (DecodeGeneratedString(uri.Groups["value"].Value), null);
        var destination = AnnotationDestinationPattern().Match(dictionary);
        if (destination.Success)
        {
            var name = destination.Groups["name"].Value; var bytes = new List<byte>();
            for (var index = 0; index < name.Length; index++)
                if (name[index] == '#') { bytes.Add(Convert.ToByte(name.Substring(index + 1, 2), 16)); index += 2; }
                else bytes.Add((byte)name[index]);
            return (null, Encoding.UTF8.GetString(bytes.ToArray()));
        }
        throw new InvalidDataException("Skia PDF export produced an unexpected link target.");
    }

    private static string DecodeGeneratedString(string token)
    {
        byte[] bytes;
        if (token[0] == '<') bytes = Convert.FromHexString(string.Concat(token[1..^1].Where(c => !char.IsWhiteSpace(c))));
        else
        {
            var decoded = new List<byte>();
            for (var index = 1; index < token.Length - 1; index++)
            {
                var value = token[index];
                if (value != '\\') { decoded.Add((byte)value); continue; }
                value = token[++index];
                if (value is >= '0' and <= '7')
                {
                    var number = value - '0'; var digits = 1;
                    while (digits < 3 && index + 1 < token.Length - 1 && token[index + 1] is >= '0' and <= '7')
                    { number = number * 8 + token[++index] - '0'; digits++; }
                    decoded.Add((byte)number);
                }
                else if (value == '\r') { if (index + 1 < token.Length - 1 && token[index + 1] == '\n') index++; }
                else if (value != '\n') decoded.Add(value switch
                { 'n' => (byte)10, 'r' => (byte)13, 't' => (byte)9, 'b' => (byte)8, 'f' => (byte)12, _ => (byte)value });
            }
            bytes = decoded.ToArray();
        }
        return bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff ? Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)
            : bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe ? Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
            : Encoding.UTF8.GetString(bytes);
    }

    private static string WithAnnotationContents(string dictionary, string contents)
    {
        // DrawUrlAnnotation/DrawLinkDestinationAnnotation cannot set Contents. Fresh Skia link
        // dictionaries have no such field; append it without scanning/replacing authored URI text.
        return dictionary.Insert(dictionary.Length - 2, "\n/Contents " + EncodeText(contents) + "\n");
    }

    private static long WriteAnnotationObject(Stream stream, long number, string dictionary)
    {
        var offset = stream.Position; WriteAscii(stream, FormattableString.Invariant($"{number} 0 obj\n"));
        stream.Write(Encoding.Latin1.GetBytes(dictionary)); WriteAscii(stream, "\nendobj\n"); return offset;
    }

    private const string PdfNumber = @"[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][-+]?[0-9]+)?";
    private const string PdfString = @"\((?:\\[\s\S]|[^\\)])*\)|<[0-9A-Fa-f\s]*>";
    [GeneratedRegex(@"(?<!\S)/Annots\s*\[(?<items>(?:\s*[0-9]+\s+0\s+R)*)\s*\]")]
    private static partial Regex AnnotationArrayPattern();
    [GeneratedRegex(@"(?<!\S)/Subtype\s*/Link(?=\s|/|>>)")]
    private static partial Regex LinkSubtypePattern();
    [GeneratedRegex(@"(?<!\S)/Rect\s*\[\s*(?<left>" + PdfNumber + @")\s+(?<bottom>" + PdfNumber + @")\s+(?<right>" + PdfNumber + @")\s+(?<top>" + PdfNumber + @")\s*\]")]
    private static partial Regex AnnotationRectanglePattern();
    // Skia emits each dictionary entry on its own line. Anchor the key, not /Annot or a
    // /Dest /A name value (and never an authored substring inside a literal URI string).
    [GeneratedRegex(@"(?m)^[ \t]*/A(?=\s|<)\s*")]
    private static partial Regex AnnotationActionKeyPattern();
    [GeneratedRegex(@"\G(?<number>[0-9]+)\s+0\s+R\b")]
    private static partial Regex AnnotationActionReferencePattern();
    [GeneratedRegex(@"(?<!\S)/URI\s*(?<value>" + PdfString + @")")]
    private static partial Regex AnnotationUriPattern();
    [GeneratedRegex(@"(?<!\S)/Dest\s*/(?<name>(?:#[0-9A-Fa-f]{2}|[^()<>{}\[\]/%\s#])+)")]
    private static partial Regex AnnotationDestinationPattern();
    [GeneratedRegex(PdfNumber)]
    private static partial Regex NumberPattern();
}
