using System.IO;
using System.Linq;
using System.Text;
using Free.Shared.Pdf.Import;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Operations.MarkedContent;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace FreeW.Core.IO;

/// <summary>
/// Best-effort, read-only PDF text extraction (design §5.8). PDF has no document model — it is a bag of
/// positioned glyphs — so this reader recovers only <em>text</em>, in best-effort reading order, page by
/// page.
///
/// Fidelity improvements over the naive line-per-paragraph approach:
/// <list type="bullet">
///   <item>Letters are grouped into <em>lines</em> by comparing each letter's baseline Y value within a
///   tolerance of half the dominant font size. Lines are sorted top-to-bottom.</item>
///   <item>Consecutive lines are merged into <em>paragraphs</em> when the vertical gap between them is
///   ≤ 1.3× the median line height; a larger gap starts a new paragraph, producing structural blocks
///   that roughly mirror the PDF's visual paragraph breaks.</item>
///   <item>Each paragraph gets <em>run formatting</em>: the dominant font name and point size are sampled
///   for every line, and when the font name contains a bold weight marker ("Bold", "-Bd", "-B", or common
///   weight variants) the run's <see cref="RunFormatting.Bold"/> flag is set. The modal font size among
///   the letters in the paragraph becomes <see cref="RunFormatting.FontSizePt"/>.</item>
/// </list>
/// Known-poor cases (unchanged from before, inherent to text-only PDF): multi-column layouts, RTL text,
/// table-heavy or scanned (image-only, no text layer) PDFs. No OCR. Fidelity is LOW by design.
/// Because of this, PDF import is read-only — see <see cref="PdfFileAdapter"/>, which refuses to save.
/// Standard marked-content ActualText is recovered exactly when ownership is demonstrated. Glyphless replacements use real ink bounds
/// only for an unambiguous gap in an existing line; otherwise their exact strings are appended together
/// after that page's positioned text, in marked-tree order. That fallback recovers text, not its placement.
/// If retained combining snapshots do not prove unique ownership, physical text is kept and replacement
/// strings use the same fallback; that conservative result can contain overlapping physical/logical text.
/// </summary>
public static class PdfTextReader
{
    /// <summary>
    /// Extracts text from the PDF in <paramref name="stream"/> into a sparse <see cref="TextDocument"/>.
    /// The stream is fully read into memory (PdfPig needs random access) but is <em>not</em> disposed by
    /// this reader, matching the adapter stream-ownership contract.
    ///
    /// The returned document groups glyphs into visual lines then lines into paragraphs. Each paragraph
    /// becomes one <see cref="Paragraph"/> with a single <see cref="Run"/> whose formatting reflects the
    /// dominant font/size. An empty or text-less PDF yields a document with a single empty paragraph
    /// (never zero blocks), so the editor always has a caret position.
    /// </summary>
    public static TextDocument Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // PdfPig needs a seekable, fully-materialised buffer; copy without taking ownership of the caller's stream.
        byte[] bytes;
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        var document = new TextDocument();
        document.Blocks.Clear();

        using (var pdf = PdfDocument.Open(bytes))
        {
            foreach (var page in pdf.GetPages())
            {
                List<Paragraph> pageBlocks;
                if (ContainsActualText(page))
                {
                    using var trace = CreateActualTextTrace(pdf, page);
                    pageBlocks = ExtractPageBlocks(trace.GetPage(1));
                }
                else
                    pageBlocks = ExtractPageBlocks(page);
                foreach (var block in pageBlocks)
                    document.Blocks.Add(block);
            }
        }

        if (document.Blocks.Count == 0)
            document.Blocks.Add(new Paragraph());

        return document;
    }

    private static bool ContainsActualText(Page page)
    {
        var pending = new Stack<MarkedContentElement>(page.GetMarkedContents());
        while (pending.TryPop(out var element))
        {
            if (element.ActualText is not null)
                return true;
            foreach (var child in element.Children)
                pending.Push(child);
        }
        return false;
    }

    private static PdfDocument CreateActualTextTrace(PdfDocument source, Page page)
    {
        // A neutral marked root retains otherwise-unmarked predecessor Letter objects that
        // pinned PdfPig absorbs during combining-glyph merges. Its own copier preserves resources,
        // repeated/shared content streams, split marked sequences, forms and page transforms.
        // Only this private in-memory page is framed; source bytes, tokens and metadata never change.
        using var builder = new PdfDocumentBuilder { IncludeDocumentInformation = false };
        var copy = builder.AddPage(source, page.Number);
        copy.SelectContentStream(0);
        copy.NewContentStreamBefore();
        copy.CurrentStream.Operations.Add(new BeginMarkedContent(NameToken.Create("FreeWImportSource")));
        copy.SelectContentStream(copy.ContentStreams.Count - 1);
        copy.NewContentStreamAfter();
        copy.CurrentStream.Operations.Add(EndMarkedContent.Value);
        return PdfDocument.Open(builder.Build());
    }

    // ── geometry helpers ────────────────────────────────────────────────────

    /// <summary>
    /// Returns true when the font name contains a bold weight marker in common PDF name conventions.
    /// Covers: "Bold", "-Bd", "-B" suffix (e.g. "Helvetica-Bd"), ",Bold", weight tokens ("-700",
    /// "-900", "Black", "Heavy", "ExtraBold", "UltraBold"). Case-insensitive.
    /// </summary>
    private static bool FontNameIndicatesBold(string fontName)
    {
        if (string.IsNullOrEmpty(fontName))
            return false;
        var n = fontName;
        // Common verbatim substrings (case-insensitive comparison is fine; most PDF names are ASCII).
        if (n.Contains("Bold", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Contains("Black", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Contains("Heavy", StringComparison.OrdinalIgnoreCase))
            return true;
        // Abbreviated suffix forms: "-Bd", "-B" (e.g. "Helvetica-Bd"), ",B", ":B"
        if (n.EndsWith("-Bd", StringComparison.OrdinalIgnoreCase) ||
            n.EndsWith(",Bd", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.EndsWith("-B", StringComparison.OrdinalIgnoreCase) ||
            n.EndsWith(",B", StringComparison.OrdinalIgnoreCase))
            return true;
        // Weight tokens embedded in name: -700, -800, -900 (OpenType/PostScript numerics)
        if (n.Contains("-700", StringComparison.Ordinal) ||
            n.Contains("-800", StringComparison.Ordinal) ||
            n.Contains("-900", StringComparison.Ordinal))
            return true;
        return false;
    }

    private static IReadOnlyList<IReadOnlyList<Letter>> SplitLettersForReading(Page page)
    {
        var letters = page.Letters;
        if (letters == null || letters.Count < 4)
            return [letters ?? []];

        var words = page.GetWords()
            .Where(word => !string.IsNullOrWhiteSpace(word.Text))
            .Select(word => new PositionedWord(
                word.BoundingBox.Left,
                word.BoundingBox.Right))
            .OrderBy(word => word.Left)
            .ToList();
        if (words.Count < 4)
            return [letters];

        var pageWidth = Math.Max(1, page.Width);
        var minimumGapWidth = pageWidth * 0.10;
        WordGap? widestGap = null;
        for (var index = 1; index < words.Count; index++)
        {
            var gap = new WordGap(words[index - 1].Right, words[index].Left);
            if (gap.Width > minimumGapWidth &&
                (!widestGap.HasValue || gap.Width > widestGap.Value.Width))
            {
                widestGap = gap;
            }
        }
        if (widestGap is not { } splitGap)
            return [letters];

        var splitX = (splitGap.LeftEdge + splitGap.RightEdge) / 2;
        var leftWordCount = 0;
        var rightWordCount = 0;
        var leftRight = double.NegativeInfinity;
        var rightLeft = double.PositiveInfinity;
        foreach (var word in words)
        {
            if (word.CenterX < splitX)
            {
                leftWordCount++;
                leftRight = Math.Max(leftRight, word.Right);
            }
            else
            {
                rightWordCount++;
                rightLeft = Math.Min(rightLeft, word.Left);
            }
        }
        if (leftWordCount < 2 || rightWordCount < 2)
            return [letters];

        if (rightLeft - leftRight < pageWidth * 0.08)
            return [letters];

        var leftLetters = new List<Letter>();
        var rightLetters = new List<Letter>();
        foreach (var letter in letters)
        {
            if (letter.GlyphRectangle.BottomLeft.X < splitX)
                leftLetters.Add(letter);
            else
                rightLetters.Add(letter);
        }
        return leftLetters.Count == 0 || rightLetters.Count == 0
            ? [letters]
            : [leftLetters, rightLetters];
    }

    /// <summary>
    /// Groups all letters on <paramref name="page"/> into visual text lines, then groups consecutive
    /// lines into paragraph blocks, and returns the resulting <see cref="Paragraph"/> objects.
    /// </summary>
    private static List<Paragraph> ExtractPageBlocks(Page page)
    {
        var result = new List<Paragraph>();
        var replacements = ReadActualTextReplacements(page, out var fragments);
        var groups = SplitLettersForReading(page)
            .Select(letters => ReadTextLines(letters, replacements)).ToList();
        var lines = groups.SelectMany(group => group.Lines).ToList();
        var unplaced = new List<string>();
        foreach (var fragment in fragments)
        {
            var candidates = new List<(TextLine Line, int Before)>();
            if (fragment.Bounds is { } bounds
                && !fragments.Any(other => !ReferenceEquals(other, fragment)
                    && other.Bounds is { } otherBounds && BoundsOverlap(bounds, otherBounds)))
            {
                foreach (var line in lines)
                {
                    if (line.TryGetInsertionIndex(bounds, out var before))
                        candidates.Add((line, before));
                }
            }
            if (candidates.Count == 1)
                candidates[0].Line.AddFragment(candidates[0].Before, fragment);
            else
                unplaced.Add(fragment.Text);
        }
        foreach (var group in groups)
        {
            foreach (var line in group.Lines)
                line.FinalizeText();
            result.AddRange(ExtractPageBlocks(group.Lines.Where(line => line.Text.Length > 0).ToList(),
                group.DominantSize));
        }
        // Load returns only TextDocument; there is no importer warning channel. Do not mix placement
        // diagnostics into author text or custom properties, and never discard unpositionable strings.
        var fallback = string.Concat(unplaced);
        if (fallback.Length > 0)
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(fallback));
            result.Add(paragraph);
        }
        return result;
    }

    private static bool BoundsOverlap(PdfRectangle first, PdfRectangle second) =>
        first.Left < second.Right && first.Right > second.Left
        && first.Bottom < second.Top && first.Top > second.Bottom;

    private static IReadOnlyDictionary<Letter, ActualTextReplacement> ReadActualTextReplacements(
        Page page, out List<LogicalFragment> fragments)
    {
        fragments = [];
        var result = new Dictionary<Letter, ActualTextReplacement>(ReferenceEqualityComparer.Instance);
        var snapshots = new List<SourceSnapshot>();
        var owners = new List<ActualTextOwner>();
        var seenLetters = new HashSet<Letter>(ReferenceEqualityComparer.Instance);
        var seenNodes = new HashSet<MarkedContentElement>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(MarkedContentElement Element, ActualTextOwner? Owner)>(
            page.GetMarkedContents().Reverse().Select(element => (element, (ActualTextOwner?)null)));
        var container = 0;
        while (pending.TryPop(out var entry))
        {
            var element = entry.Element;
            if (!seenNodes.Add(element))
                throw new InvalidDataException("Cyclic or repeated PDF marked-content ownership.");
            var owner = entry.Owner;
            if (owner is null && element.ActualText is not null)
            {
                owner = new ActualTextOwner(element.ActualText);
                owners.Add(owner);
            }
            foreach (var letter in element.Letters)
            {
                if (!seenLetters.Add(letter))
                    throw new InvalidDataException("Repeated PDF source-letter ownership.");
                snapshots.Add(new SourceSnapshot(letter, owner, container));
            }
            if (owner is not null)
            {
                foreach (var path in element.Paths)
                {
                    if ((path.IsFilled || path.IsStroked) && owner.Drawings.Add(path)
                        && path.GetBoundingRectangle() is { } bounds)
                        owner.Bounds.Add(bounds);
                }
                foreach (var image in element.Images)
                {
                    if (owner.Drawings.Add(image))
                        owner.Bounds.Add(image.Bounds);
                }
            }
            foreach (var child in element.Children.Reverse())
                pending.Push((child, owner));
            container++;
        }
        if (owners.Count == 0)
            return result;

        var families = AssignSourceFamilies(page.Letters, snapshots);
        if (families is null)
        {
            // Ambiguous provenance must not consume unmarked components or reject a valid page.
            // Keep physical text intact and retain each unresolved logical owner once, explicitly
            // using the qualified unplaced fallback rather than pretending duplicate-free recovery.
            fragments.AddRange(owners.Where(owner => owner.Text.Length > 0)
                .Select(owner => new LogicalFragment(owner.Text, null)));
            return result;
        }
        foreach (var group in snapshots.Select((snapshot, index) => (Snapshot: snapshot, Family: families[index]))
                     .GroupBy(item => item.Family).OrderBy(group => group.Key))
        {
            // Pinned PdfPig merges by exact Concat(previous, combining), retaining the predecessor's
            // geometry/font/sequence. Each retained snapshot therefore proves one exact appended segment.
            var chain = group.Select(item => item.Snapshot).OrderBy(snapshot => snapshot.Letter.Value.Length).ToList();
            var pieces = new List<(string Text, ActualTextOwner? Owner)>();
            var previous = string.Empty;
            foreach (var snapshot in chain)
            {
                pieces.Add((snapshot.Letter.Value[previous.Length..], snapshot.Owner));
                previous = snapshot.Letter.Value;
            }
            if (!pieces.Any(piece => piece.Owner is not null))
                continue;
            var text = new StringBuilder();
            var protectedStart = -1;
            var protectedEnd = 0;
            foreach (var piece in pieces)
            {
                if (piece.Owner is null)
                    text.Append(piece.Text);
                else if (!piece.Owner.Emitted)
                {
                    piece.Owner.Emitted = true;
                    if (piece.Owner.Text.Length > 0 && protectedStart < 0)
                        protectedStart = text.Length;
                    text.Append(piece.Owner.Text);
                    if (piece.Owner.Text.Length > 0)
                        protectedEnd = text.Length;
                }
            }
            var letter = page.Letters[group.Key];
            result.Add(letter, new ActualTextReplacement(text.ToString(), letter, protectedStart, protectedEnd,
                pieces[0].Owner, pieces[^1].Owner));
        }
        foreach (var owner in owners.Where(owner => !owner.Emitted && owner.Text.Length > 0))
        {
            var bounds = owner.Bounds.Where(rectangle => rectangle.Width > 0 && rectangle.Height > 0
                && double.IsFinite(rectangle.Left) && double.IsFinite(rectangle.Right)
                && double.IsFinite(rectangle.Bottom) && double.IsFinite(rectangle.Top)).ToList();
            PdfRectangle? inkBounds = bounds.Count == 0 ? null : new PdfRectangle(
                bounds.Min(rectangle => rectangle.Left), bounds.Min(rectangle => rectangle.Bottom),
                bounds.Max(rectangle => rectangle.Right), bounds.Max(rectangle => rectangle.Top));
            fragments.Add(new LogicalFragment(owner.Text, inkBounds));
        }
        return result;
    }

    private static int[]? AssignSourceFamilies(IReadOnlyList<Letter> letters, List<SourceSnapshot> snapshots)
    {
        var pageIndices = new Dictionary<Letter, int>(ReferenceEqualityComparer.Instance);
        var fonts = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        GlyphKey Key(Letter letter)
        {
            if (!fonts.TryGetValue(letter.Font, out var font))
                fonts.Add(letter.Font, font = fonts.Count);
            return new GlyphKey(letter.GlyphRectangle, letter.StartBaseLine, letter.EndBaseLine,
                letter.Width, letter.FontSize, letter.PointSize, font, letter.RenderingMode, letter.TextSequence);
        }
        var byKey = new Dictionary<GlyphKey, List<int>>();
        for (var index = 0; index < letters.Count; index++)
        {
            pageIndices.Add(letters[index], index);
            var key = Key(letters[index]);
            if (!byKey.TryGetValue(key, out var indices))
                byKey[key] = indices = [];
            indices.Add(index);
        }
        // Bound repeated/coincident buckets before allocating a potentially quadratic domain matrix.
        long candidateChecks = 0;
        foreach (var snapshot in snapshots)
        {
            if (!pageIndices.ContainsKey(snapshot.Letter)
                && byKey.TryGetValue(Key(snapshot.Letter), out var indices))
            {
                candidateChecks += indices.Count;
                if (candidateChecks > 100_000)
                    return null;
            }
        }
        var domains = snapshots.Select(snapshot =>
        {
            if (pageIndices.TryGetValue(snapshot.Letter, out var index))
                return new[] { index };
            return byKey.TryGetValue(Key(snapshot.Letter), out var indices)
                ? indices.Where(candidate => letters[candidate].Value.Length > snapshot.Letter.Value.Length
                    && letters[candidate].Value.StartsWith(snapshot.Letter.Value, StringComparison.Ordinal)).ToArray()
                : [];
        }).ToArray();
        var assignment = domains.Select(domain => domain.Length == 1 ? domain[0] : -1).ToArray();
        var assignedSources = Enumerable.Range(0, letters.Count).Select(_ => new List<int>()).ToArray();
        for (var index = 0; index < assignment.Length; index++)
        {
            if (assignment[index] >= 0)
                assignedSources[assignment[index]].Add(index);
        }
        var byContainer = snapshots.Select((snapshot, index) => (snapshot.Container, Index: index))
            .GroupBy(item => item.Container).Select(group => group.Select(item => item.Index).ToArray()).ToArray();
        var containerIndices = byContainer.SelectMany(group => group.Select(index => (Index: index, Group: group)))
            .ToDictionary(item => item.Index, item => item.Group);
        var containerPositions = byContainer.SelectMany(group => group.Select((index, position) => (index, position)))
            .ToDictionary(item => item.index, item => item.position);
        var exhausted = false;
        var remainingWork = 1_000_000;
        bool SpendWork()
        {
            if (!exhausted && --remainingWork >= 0)
                return true;
            exhausted = true;
            return false;
        }
        bool Compatible(int source, int family)
        {
            if (!SpendWork())
                return false;
            var value = snapshots[source].Letter.Value;
            foreach (var other in assignedSources[family])
            {
                if (!SpendWork())
                    return false;
                if (other == source || assignment[other] < 0)
                    continue;
                if (assignment[other] == family)
                {
                    var otherValue = snapshots[other].Letter.Value;
                    if (value.Length == otherValue.Length
                        || !(value.StartsWith(otherValue, StringComparison.Ordinal)
                            || otherValue.StartsWith(value, StringComparison.Ordinal)))
                        return false;
                }
            }
            // Page families append in paint order; a merge only replaces the last family. Retained
            // letters within one source container consequently have monotonic family/concat order.
            var container = containerIndices[source];
            var position = containerPositions[source];
            for (var direction = -1; direction <= 1; direction += 2)
            {
                for (var next = position + direction; next >= 0 && next < container.Length; next += direction)
                {
                    if (!SpendWork())
                        return false;
                    var other = container[next];
                    if (assignment[other] < 0)
                        continue;
                    if (direction < 0 && (assignment[other] > family
                        || (assignment[other] == family && snapshots[other].Letter.Value.Length >= value.Length)))
                        return false;
                    if (direction > 0 && (assignment[other] < family
                        || (assignment[other] == family && snapshots[other].Letter.Value.Length <= value.Length)))
                        return false;
                    break;
                }
            }
            return true;
        }
        if (domains.Any(domain => domain.Length == 0)
            || Enumerable.Range(0, snapshots.Count).Any(index => assignment[index] >= 0
                && !Compatible(index, assignment[index])))
            return null;
        // A conservative fallback is preferable to deep recursion on valid large coincident text.
        if (assignment.Count(family => family < 0) > 128)
            return null;
        int[]? unique = null;
        var solutions = 0;
        var steps = 0;
        void Search()
        {
            if (solutions > 1 || exhausted)
                return;
            if (++steps > 100_000)
            {
                exhausted = true;
                return;
            }
            var source = -1;
            int[]? choices = null;
            for (var index = 0; index < snapshots.Count; index++)
            {
                if (!SpendWork())
                    return;
                if (assignment[index] >= 0)
                    continue;
                var candidates = domains[index].Where(family => Compatible(index, family)).ToArray();
                if (candidates.Length == 0)
                    return;
                if (choices is null || candidates.Length < choices.Length)
                {
                    source = index;
                    choices = candidates;
                }
            }
            if (source < 0)
            {
                solutions++;
                unique = assignment.ToArray();
                return;
            }
            foreach (var family in choices!)
            {
                assignment[source] = family;
                assignedSources[family].Add(source);
                Search();
                assignedSources[family].Remove(source);
                assignment[source] = -1;
            }
        }
        Search();
        return solutions == 1 && !exhausted ? unique : null;
    }

    private static (List<TextLine> Lines, double DominantSize) ReadTextLines(
        IReadOnlyList<Letter> letters,
        IReadOnlyDictionary<Letter, ActualTextReplacement> replacements)
    {
        // 1. Collect all letters with geometry.
        if (letters == null || letters.Count == 0)
            return ([], PdfTextLineClusterer.DefaultFontSize);

        // 2. Group letters into lines by baseline Y (PdfPig Y grows upward, so higher Y = higher on page).
        var clustering = PdfTextLineClusterer.Cluster(letters, letter =>
        {
            var metrics = GetGlyphMetrics(letter);
            // Keep covered glyph geometry, even for empty replacements, so removing its text
            // cannot manufacture a word gap between the surrounding visible glyphs.
            return replacements.ContainsKey(letter) ? metrics with { Text = "\uFFFC" } : metrics;
        });
        var dominantSize = clustering.ModalFontSize ?? PdfTextLineClusterer.DefaultFontSize;
        var lines = clustering.Lines.Select(line => ProjectTextLine(line, replacements)).ToList();
        return (lines, dominantSize);
    }

    private static List<Paragraph> ExtractPageBlocks(List<TextLine> lines, double dominantSize)
    {
        if (lines.Count == 0)
            return [];

        // 3. Compute median line height (= dominant font size as a proxy; use actual bbox heights
        //    if available, but PointSize is more reliable for this purpose).
        var lineHeights = lines.Select(l => l.DominantSize).Where(s => s > 0).ToList();
        var medianLineHeight = lineHeights.Count > 0 ? Median(lineHeights) : dominantSize;

        // 4. Group lines into paragraphs: a new paragraph starts when the gap between the bottom of
        //    the previous line and the top of the current line exceeds 1.3× the median line height.
        var paragraphGapThreshold = medianLineHeight * 1.3;

        var paragraphs = new List<List<TextLine>>();
        var currentParagraph = new List<TextLine> { lines[0] };

        for (var i = 1; i < lines.Count; i++)
        {
            var prev = lines[i - 1];
            var curr = lines[i];
            // Gap between the baselines of consecutive lines (both in PDF coords = up is positive).
            // We subtract curr.BaselineY from prev.BaselineY since lines are sorted top→bottom.
            var gap = prev.BaselineY - curr.BaselineY;
            if (gap > paragraphGapThreshold)
            {
                paragraphs.Add(currentParagraph);
                currentParagraph = [curr];
            }
            else
            {
                currentParagraph.Add(curr);
            }
        }
        paragraphs.Add(currentParagraph);

        // 5. Convert each paragraph group into a Paragraph model object.
        var result = new List<Paragraph>(paragraphs.Count);
        foreach (var paraLines in paragraphs)
        {
            var para = BuildParagraph(paraLines);
            result.Add(para);
        }
        return result;
    }

    /// <summary>
    /// Converts a group of text lines (already sorted top-to-bottom within a paragraph) into a
    /// <see cref="Paragraph"/> with a single <see cref="Run"/> that has best-effort bold and font-size
    /// formatting derived from the dominant letters in the paragraph.
    /// </summary>
    private static Paragraph BuildParagraph(List<TextLine> paraLines)
    {
        // Join lines with a space (visual reading order within a paragraph).
        var text = string.Join(" ", paraLines.Select(l => l.ParagraphText));
        if (paraLines.Count > 1 && Enumerable.Range(1, paraLines.Count - 1).Any(index =>
                paraLines[index - 1].HasAuthoredTrailingWhitespace || paraLines[index].HasAuthoredLeadingWhitespace))
        {
            // A logical replacement already supplies this boundary. Preserve every authored
            // character, but do not add another inferred separator. Ordinary lines keep the join above.
            var joined = new StringBuilder(paraLines[0].ParagraphText);
            for (var index = 1; index < paraLines.Count; index++)
            {
                if (!paraLines[index - 1].HasAuthoredTrailingWhitespace && !paraLines[index].HasAuthoredLeadingWhitespace)
                    joined.Append(' ');
                joined.Append(paraLines[index].ParagraphText);
            }
            text = joined.ToString();
        }

        // Determine dominant formatting across all letters in the paragraph.
        var allLetters = paraLines.SelectMany(l => l.Letters).ToList();

        var bold = IsDominantlyBold(allLetters);
        var fontSize = PdfTextLineClusterer.CalculateModalFontSize(allLetters, GetGlyphMetrics);

        RunFormatting formatting;
        if (bold || fontSize.HasValue)
        {
            formatting = new RunFormatting
            {
                Bold = bold,
                FontSizePt = fontSize,
            };
        }
        else
        {
            formatting = RunFormatting.Default;
        }

        var run = new Run(text, formatting);
        var para = new Paragraph();
        para.Runs.Add(run);
        return para;
    }

    /// <summary>
    /// Returns true when the majority (>50%) of letters in <paramref name="letters"/> come from a bold font.
    /// </summary>
    private static bool IsDominantlyBold(List<Letter> letters)
    {
        if (letters.Count == 0)
            return false;
        var boldCount = letters.Count(l =>
            l.FontName != null && FontNameIndicatesBold(l.FontName));
        return boldCount > letters.Count / 2.0;
    }

    private static TextLine ProjectTextLine(
        PdfTextLine<Letter> line,
        IReadOnlyDictionary<Letter, ActualTextReplacement> replacements)
    {
        var projected = new TextLine(line.BaselineY, line.ModalFontSize ?? 0, line.Glyphs, replacements);
        projected.FinalizeText();
        return projected;
    }

    private static PdfTextGlyphMetrics GetGlyphMetrics(Letter letter) =>
        new(
            letter.Value,
            letter.GlyphRectangle.BottomLeft.Y,
            letter.GlyphRectangle.BottomLeft.X,
            letter.PointSize);

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 0
            ? (sorted[mid - 1] + sorted[mid]) / 2.0
            : sorted[mid];
    }

    // ── internal model ───────────────────────────────────────────────────────

    /// <summary>
    /// Working representation of a single visual text line during extraction.
    /// </summary>
    private sealed class TextLine(
        double baselineY,
        double dominantSize,
        IReadOnlyList<Letter> letters,
        IReadOnlyDictionary<Letter, ActualTextReplacement> replacements)
    {
        public double BaselineY { get; } = baselineY;
        public double DominantSize { get; } = dominantSize;
        public List<Letter> Letters { get; } = [.. letters];
        public string Text { get; private set; } = string.Empty;
        public string ParagraphText { get; private set; } = string.Empty;
        public bool HasAuthoredLeadingWhitespace { get; private set; }
        public bool HasAuthoredTrailingWhitespace { get; private set; }
        private readonly Dictionary<int, List<LogicalFragment>> _fragments = [];

        public bool TryGetInsertionIndex(PdfRectangle bounds, out int index)
        {
            index = -1;
            if (Letters.Count < 2
                || bounds.Bottom < Letters.Min(letter => letter.GlyphRectangle.Bottom)
                || bounds.Top > Letters.Max(letter => letter.GlyphRectangle.Top))
                return false;
            for (var before = 1; before < Letters.Count; before++)
            {
                if (Letters.Take(before).Max(letter => letter.GlyphRectangle.Right) <= bounds.Left
                    && Letters[before].GlyphRectangle.Left >= bounds.Right
                    && !replacements.ContainsKey(Letters[before - 1])
                    && !replacements.ContainsKey(Letters[before]))
                {
                    index = before;
                    return true;
                }
            }
            return false;
        }

        public void AddFragment(int before, LogicalFragment fragment)
        {
            if (!_fragments.TryGetValue(before, out var fragments))
                _fragments[before] = fragments = [];
            fragments.Add(fragment);
        }

        /// <summary>
        /// Builds <see cref="Text"/> from the sorted <see cref="Letters"/> list, inserting a space
        /// between letters whose horizontal gap exceeds ~0.25× the font size (a simple word-gap heuristic).
        /// </summary>
        public void FinalizeText()
        {
            if (Letters.Count == 0)
            {
                Text = string.Empty;
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.Append(TextFor(Letters[0]));
            var protectedEnd = replacements.TryGetValue(Letters[0], out var firstReplacement)
                ? firstReplacement.ProtectedEnd : 0;
            var protectedStart = firstReplacement?.ProtectedStart ?? -1;
            var refSize = Letters[0].PointSize > 0 ? Letters[0].PointSize : 12.0;
            var wordGap = refSize * 0.25;

            for (var i = 1; i < Letters.Count; i++)
            {
                var prev = Letters[i - 1];
                var curr = Letters[i];
                // Gap between the right edge of prev and the left edge of curr.
                var gap = curr.GlyphRectangle.BottomLeft.X - prev.GlyphRectangle.TopRight.X;
                replacements.TryGetValue(prev, out var previousReplacement);
                replacements.TryGetValue(curr, out var currentReplacement);
                var previousText = TextFor(prev);
                var currentText = TextFor(curr);
                var logicalBoundary = (previousReplacement?.EndOwner is not null
                        && ReferenceEquals(previousReplacement.EndOwner, currentReplacement?.StartOwner))
                    || (previousReplacement is not null && previousText.Length == 0)
                    || (currentReplacement is not null && currentText.Length == 0);
                _fragments.TryGetValue(i, out var inserted);
                // Only an authored character at the adjacent output edge replaces an inferred gap.
                // Ordinary physical spaces and replacements elsewhere keep their existing behavior.
                var authoredWhitespaceBoundary = (previousText.Length > 0
                        && previousReplacement?.ProtectedEnd == previousText.Length
                        && char.IsWhiteSpace(previousText[^1]))
                    || (currentText.Length > 0 && currentReplacement?.ProtectedStart == 0
                        && char.IsWhiteSpace(currentText[0]));
                if (gap > wordGap && !logicalBoundary && !authoredWhitespaceBoundary && inserted is null)
                    sb.Append(' ');
                if (inserted is not null)
                {
                    foreach (var fragment in inserted.OrderBy(fragment => fragment.Bounds!.Value.Left))
                    {
                        if (protectedStart < 0 && fragment.Text.Length > 0)
                            protectedStart = sb.Length;
                        sb.Append(fragment.Text);
                    }
                    protectedEnd = sb.Length;
                }
                sb.Append(currentText);
                if (protectedStart < 0 && currentReplacement is not null && currentReplacement.ProtectedStart >= 0)
                    protectedStart = sb.Length - currentText.Length + currentReplacement.ProtectedStart;
                if (currentReplacement is not null && currentReplacement.ProtectedEnd > 0)
                    protectedEnd = sb.Length - currentText.Length + currentReplacement.ProtectedEnd;
            }

            Text = sb.ToString();
            // Retain the existing unmarked TrimEnd policy, but never trim authored
            // replacement characters, including Unicode whitespace.
            var end = Text.Length;
            while (end > protectedEnd && char.IsWhiteSpace(Text[end - 1]))
                end--;
            ParagraphText = Text[..end];
            HasAuthoredLeadingWhitespace = end > 0 && protectedStart == 0 && char.IsWhiteSpace(ParagraphText[0]);
            HasAuthoredTrailingWhitespace = end > 0 && protectedEnd == end && char.IsWhiteSpace(ParagraphText[^1]);
        }

        private string TextFor(Letter letter) =>
            replacements.TryGetValue(letter, out var replacement)
                ? ReferenceEquals(letter, replacement.Anchor) ? replacement.Text : string.Empty
                : letter.Value;
    }

    private sealed record ActualTextReplacement(string Text, Letter Anchor, int ProtectedStart, int ProtectedEnd,
        ActualTextOwner? StartOwner, ActualTextOwner? EndOwner);
    private sealed class ActualTextOwner(string text)
    {
        public string Text { get; } = text;
        public bool Emitted { get; set; }
        public HashSet<object> Drawings { get; } = new(ReferenceEqualityComparer.Instance);
        public List<PdfRectangle> Bounds { get; } = [];
    }
    private sealed record SourceSnapshot(Letter Letter, ActualTextOwner? Owner, int Container);
    private readonly record struct GlyphKey(PdfRectangle Rectangle, PdfPoint Start, PdfPoint End,
        double Width, double Size, double PointSize, int Font, TextRenderingMode Mode, int Sequence);
    private sealed record LogicalFragment(string Text, PdfRectangle? Bounds);

    private readonly record struct PositionedWord(double Left, double Right)
    {
        public double CenterX => (Left + Right) / 2;
    }

    private readonly record struct WordGap(double LeftEdge, double RightEdge)
    {
        public double Width => RightEdge - LeftEdge;
    }
}
