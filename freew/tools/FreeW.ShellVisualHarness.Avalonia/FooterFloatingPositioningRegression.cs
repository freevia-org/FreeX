using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

internal static partial class FooterPositioningRegression
{
    // This is a separate floating-flow proof. The ordinary-footer receipt remains immutable.
    internal static async Task<int> RunFloatingAsync(string output, string sourceDocx, string wordReference, string legacyBaseline)
    {
        Directory.CreateDirectory(output);
        var reference = JsonSerializer.Deserialize<WordReference>(File.ReadAllText(wordReference), Json)!;
        if (Hash(sourceDocx) != reference.SourceSha256 || Hash(reference.WordPdfPath) != reference.WordPdfSha256)
            throw new InvalidOperationException("Actual source or Word reference changed.");
        using var legacy = JsonDocument.Parse(File.ReadAllText(legacyBaseline));
        if (legacy.RootElement.GetProperty("SourceSha256").GetString() != reference.SourceSha256)
            throw new InvalidOperationException("Legacy guard belongs to another source.");
        var cases = new List<object>(); var failures = new List<string>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            Scenario("actual-source-default-unchanged-footer", () =>
            {
                var document = Read(sourceDocx, false); var roots = RootSnapshot(document);
                var view = View(document); Save(view, "actual-source-default", output);
                var paint = JsonSerializer.SerializeToElement(Capture(view), Json);
                var before = legacy.RootElement.GetProperty("Cases").EnumerateArray()
                    .Single(item => item.GetProperty("Id").GetString() == "actual-source-default")
                    .GetProperty("Details").GetProperty("Paint");
                Check(JsonSerializer.Serialize(paint.GetProperty("Items"), Json) == JsonSerializer.Serialize(before.GetProperty("Items"), Json),
                    "default-import native footer geometry must retain the original pre-change pose");
                Check(FloatingStatus(view).Length == 0, "legacy default must not be reported as positioned canonical float");
                Check(roots.SequenceEqual(RootSnapshot(document)), "legacy render retains authored root identities");
                return new { FooterPaint = paint.GetProperty("Items"), Status = FloatingStatus(view),
                    Qualification = "Exact footer pose guard. Full PDF bytes can differ after independent Root body/PDF changes; Unit1 exact42 retains its byte-identical proof." };
            });

            Scenario("actual-source-canonical", () =>
            {
                var document = Read(sourceDocx, true); var roots = RootSnapshot(document);
                var view = View(document); Save(view, "actual-source-canonical", output);
                var page = reference.Cases.Single(item => item.Role != "ordinary");
                var ordinary = reference.Cases.Single(item => item.Page == page.Page && item.Role == "ordinary");
                var actual = Baseline(view, page.Page - 1, page.Marker);
                var anchor = Baseline(view, ordinary.Page - 1, ordinary.Marker);
                Check(actual > anchor, "actual-source floating table must paint below its following regular paragraph, as in the saved Word PDF");
                Check(roots.SequenceEqual(RootSnapshot(document)), "actual source root identities must remain untouched");
                return new { ActualBaselinePt = actual, AnchorBaselinePt = anchor, WordBaselinePt = page.BaselinePt,
                    WordAnchorBaselinePt = ordinary.BaselinePt, Paint = Capture(view), Status = FloatingStatus(view),
                    Qualification = "Full source comparison; a correct order is necessary, not a claim of exact native font-metric parity." };
            });

            Scenario("source-native-caret-and-hit-owners", () =>
            {
                var (document, table, anchor, _) = Control(true, false);
                var story = document.Footer!; var view = View(document);
                var page = story.Paragraphs.Single(paragraph => paragraph.PlainText.StartsWith("Page ", StringComparison.Ordinal));
                var sourceRuns = page.Runs.ToArray(); var rootIds = RootSnapshot(document); var sourceText = page.PlainText;
                var observations = new List<object>();
                foreach (var paragraph in new[] { anchor, page })
                {
                    var index = story.Paragraphs.IndexOf(paragraph);
                    view.PlaceCaretInHeaderFooter(true, index, 1);
                    object?[] arguments = [default(Rect)];
                    var found = (bool)typeof(DocumentView).GetMethod("TryGetHfCaretRect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(view, arguments)!;
                    Check(found, "actual source footer owner must retain a native caret rectangle");
                    var caret = (Rect)arguments[0]!;
                    var hit = (bool)typeof(DocumentView).GetMethod("TryHitTestHeaderFooter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                        .Invoke(view, [new Point(caret.X + .001, caret.Y + caret.Height / 2), false])!;
                    Check(hit && view.HeaderFooterCaretInfo is { } info && info.ParaIdx == index && info.Offset == 1,
                        "actual source text/cell owners must hit at their shifted native caret");
                    observations.Add(new { ParagraphIndex = index, Caret = caret, Hit = hit,
                        ResolvedParagraphIndex = view.HeaderFooterCaretInfo?.ParaIdx, ResolvedOffset = view.HeaderFooterCaretInfo?.Offset });
                }
                view.ExitHeaderFooterCaret(); Save(view, "source-native-caret-owners", output);
                Check(rootIds.SequenceEqual(RootSnapshot(document)) && sourceRuns.SequenceEqual(page.Runs) && page.PlainText == sourceText, "PAGE field cache, runs and root owners must remain source-owned");
                return new { Observations = observations, table.FloatingPosition, Status = FloatingStatus(view), Paint = Capture(view) };
            });

            Scenario("authored-text-anchor-offset", () =>
            {
                var (document, table, anchor, _) = Control(true, false);
                var payload = table.FloatingPosition!; var rootIds = RootSnapshot(document);
                var view = View(document); var stable = BodyAndHeaderSnapshot(view);
                var before = Baseline(view, 0, "Page "); var regular = Baseline(view, 0, anchor.PlainText);
                var beforePaint = Capture(view); Save(view, "authored-text-anchor-offset", output);
                table.FloatingPosition = payload with { VerticalOffsetPt = payload.VerticalOffsetPt + 12 };
                Relayout(view);
                var after = Baseline(view, 0, "Page ");
                Check(Math.Abs(after - before - 12) < .001, "typed vertical offset +12pt must move floating table text +12pt");
                Check(Math.Abs(Baseline(view, 0, anchor.PlainText) - regular) < .001, "floating displacement must not move its following regular anchor");
                Check(stable == BodyAndHeaderSnapshot(view), "floating displacement must not change body/header/page capacity");
                Save(view, "authored-text-anchor-offset-shifted", output);
                Check(rootIds.SequenceEqual(RootSnapshot(document)), "render must not rewrite source roots");
                var afterPaint = Capture(view); Relayout(view);
                Check(JsonSerializer.Serialize(afterPaint, Json) == JsonSerializer.Serialize(Capture(view), Json), "repeated floating composition must be stable");
                return new { Payload = payload, ShiftedPayload = table.FloatingPosition, BeforeBaselinePt = before,
                    AfterBaselinePt = after, AnchorBaselinePt = regular, BeforePaint = beforePaint, AfterPaint = afterPaint };
            });

            Scenario("floating-is-outside-inline-extent", () =>
            {
                var floating = Control(true, true); var inline = Control(false, true);
                var floatView = View(floating.Document); var inlineView = View(inline.Document);
                Save(floatView, "floating-outside-inline", output); Save(inlineView, "inline-control", output);
                var floatLead = Baseline(floatView, 0, floating.Leading!.PlainText);
                var inlineLead = Baseline(inlineView, 0, inline.Leading!.PlainText);
                var tableHeight = TableBounds(inlineView, 0).Height / Scale;
                Check(Math.Abs(floatLead - inlineLead - tableHeight) < .001,
                    $"leading regular root must exclude measured floating table height {tableHeight}pt: float {floatLead}, inline {inlineLead}");
                Check(Math.Abs(Baseline(floatView, 0, floating.Anchor.PlainText) - Baseline(inlineView, 0, inline.Anchor.PlainText)) < .001,
                    "following bottom-anchored regular paragraph must retain its position");
                Check(BodyAndHeaderSnapshot(floatView) == BodyAndHeaderSnapshot(inlineView), "inline/floating footer control must not change body/header geometry");
                return new { FloatLeadingBaselinePt = floatLead, InlineLeadingBaselinePt = inlineLead,
                    NativeInlineTableHeightPt = tableHeight, Floating = Capture(floatView), Inline = Capture(inlineView) };
            });

            Scenario("authored-blank-is-the-next-regular-anchor", () =>
            {
                var (document, table, anchor, _) = Control(true, false);
                var blank = new Paragraph { StyleId = anchor.StyleId, Formatting = anchor.Formatting, MarkFormatting = anchor.Runs[0].Formatting };
                var story = HeaderFooter.FromOrderedBlocks([table, blank, anchor]); Install(document, story);
                var view = View(document); Save(view, "authored-blank-anchor", output);
                var blankIndex = story.Paragraphs.IndexOf(blank);
                var item = FooterItems(view).First(value => Value(value, "Target") is { } target && (int)Value(target, "ParaIdx")! == blankIndex);
                var expectedTop = Number(item, "Y") + table.FloatingPosition!.VerticalOffsetPt!.Value * Scale;
                var actualTop = TableBounds(view, 0).Top;
                Check(Math.Abs(actualTop - expectedTop) < .001, "floating table must anchor to the authored blank root, not skip it for later visible text");
                return new { ActualTopDip = actualTop, ExpectedTopDip = expectedTop, Paint = Capture(view) };
            });

            void Scenario(string id, Func<object> action)
            {
                var start = failures.Count; object? details = null;
                try { details = action(); } catch (Exception ex) { failures.Add(id + ": " + ex); }
                cases.Add(new { Id = id, Result = failures.Count == start ? "passed" : "failed", Details = details });
            }
            void Check(bool condition, string message) { if (!condition) failures.Add(message); }

            (TextDocument Document, Table Table, Paragraph Anchor, Paragraph? Leading) Control(bool floating, bool lead)
            {
                var document = Read(sourceDocx, true);
                var source = document.FinalSectionHeadersFooters.EvenFooter!;
                var table = source.OrderedBlocks!.OfType<Table>().Single();
                var anchor = source.OrderedBlocks!.OfType<Paragraph>().Single();
                Check(table.FloatingPosition is { VerticalAnchor: TableVerticalAnchor.Text, VerticalOffsetPt: not null }, "source has a typed authored text anchor");
                if (!floating) table.FloatingPosition = null;
                Paragraph? leading = lead ? new Paragraph { StyleId = anchor.StyleId, Formatting = anchor.Formatting,
                    MarkFormatting = anchor.MarkFormatting, Runs = { new Run("Before table control", anchor.Runs[0].Formatting) } } : null;
                Install(document, HeaderFooter.FromOrderedBlocks(leading is null ? [table, anchor] : [leading, table, anchor]));
                return (document, table, anchor, leading);
            }
        }, CancellationToken.None);
        if (Hash(sourceDocx) != reference.SourceSha256) failures.Add("Source bytes changed.");
        File.WriteAllText(Path.Combine(output, "footer-floating-positioning-regression.json"), JsonSerializer.Serialize(new
        {
            Result = failures.Count == 0 ? "passed" : "failed", Phase = "floating", Renderer = "real Avalonia.Skia, saved production PDF",
            reference.SourceSha256, reference.WordPdfSha256, Cases = cases, Failures = failures,
            Application = Identity(typeof(DocumentView).Assembly), Harness = Identity(typeof(FooterPositioningRegression).Assembly),
            Qualification = "Explicit canonical reader only; default legacy source loss and all non-text anchors remain outside this proof. Native font residual is reported without fitted offsets."
        }, Json));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Floating-footer Skia cases {cases.Count}; failures {failures.Count}");
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Install(TextDocument document, HeaderFooter story)
    {
        var store = document.FinalSectionHeadersFooters;
        store.Footer = store.EvenFooter = store.FirstFooter = story;
    }
    private static string[] FloatingStatus(DocumentView view) => ((System.Collections.IDictionary)Value(view, "_footerFloatingFlowStatus")!)
        .Values.Cast<object>().Select(value => value.ToString()!).ToArray();
    private static Rect TableBounds(DocumentView view, int page)
    {
        // Select cell clips through footer item ownership. Surface records also contain headers;
        // using all surfaces on a page would make the independent height oracle include them.
        var clips = (System.Collections.IDictionary)Value(view, "_headerFooterTableClips")!;
        var surface = Surface(view);
        var bounds = FooterItems(view).Where(item => clips.Contains(item)
                && surface.PageIndexFromPageSpaceY(Number(item, "Y")) == page)
            .Select(item => (Rect)clips[item]!).ToArray();
        return new Rect(bounds.Min(rect => rect.Left), bounds.Min(rect => rect.Top),
            bounds.Max(rect => rect.Right) - bounds.Min(rect => rect.Left), bounds.Max(rect => rect.Bottom) - bounds.Min(rect => rect.Top));
    }
}
