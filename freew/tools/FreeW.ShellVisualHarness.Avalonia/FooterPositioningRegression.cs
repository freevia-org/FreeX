using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.IO;
using FreeW.Core.Model;

// Real source/font/line metrics and saved product PDFs. Reference positions come from a
// separately extracted Word PDF manifest; no fitted translation is an expected-value oracle.
internal static partial class FooterPositioningRegression
{
    private const double Scale = 4d / 3;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private sealed record WordCase(int Page, string Marker, string Role, double BaselinePt);
    private sealed record WordReference(string SourceSha256, string WordPdfSha256, string WordPdfPath,
        double BaselineTolerancePt, WordCase[] Cases);

    internal static async Task<int> RunAsync(string output, string sourceDocx, string wordReference, string legacyBaseline)
    {
        Directory.CreateDirectory(output);
        var reference = JsonSerializer.Deserialize<WordReference>(File.ReadAllText(wordReference), Json)!;
        if (Hash(sourceDocx) != reference.SourceSha256 || Hash(reference.WordPdfPath) != reference.WordPdfSha256)
            throw new InvalidOperationException("The actual source or independently extracted Word PDF changed.");
        using var legacy = JsonDocument.Parse(File.ReadAllText(legacyBaseline));
        if (legacy.RootElement.GetProperty("SourceSha256").GetString() != reference.SourceSha256)
            throw new InvalidOperationException("Legacy regression baseline uses another source.");
        var legacyCases = legacy.RootElement.GetProperty("Cases").EnumerateArray()
            .ToDictionary(item => item.GetProperty("Id").GetString()!, item => item.GetProperty("Details"));
        var cases = new List<object>(); var failures = new List<string>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            foreach (var canonical in new[] { false, true })
                Scenario(canonical ? "actual-source-canonical" : "actual-source-default", () =>
                {
                    var document = Read(sourceDocx, canonical); var roots = RootSnapshot(document);
                    var view = View(document); Save(view, canonical ? "actual-source-canonical" : "actual-source-default", output);
                    var observations = reference.Cases.Select(item => new
                    {
                        item.Page, item.Marker, item.Role, WordBaselinePt = item.BaselinePt,
                        ActualBaselinePt = Baseline(view, item.Page - 1, item.Marker),
                    }).ToArray();
                    foreach (var item in observations.Where(item => canonical && item.Role == "ordinary"))
                        Check(Math.Abs(item.ActualBaselinePt - item.WordBaselinePt) <= reference.BaselineTolerancePt,
                            $"ordinary Word footer {item.Page}/{item.Marker}: actual {item.ActualBaselinePt}, Word {item.WordBaselinePt}");
                    if (!canonical)
                        Check(JsonSerializer.Serialize(Capture(view), Json) == JsonSerializer.Serialize(legacyCases["actual-source-default"].GetProperty("Paint"), Json),
                            "shipping default footer layout must match its actual pre-change baseline");
                    Check(roots.SequenceEqual(RootSnapshot(document)), "render must retain original source roots/paragraph identities");
                    return new { CanonicalRead = canonical, PageCount = view.PageCount, Observations = observations,
                        Paint = Capture(view), SourceStories = Stories(document).Select(Describe).ToArray(),
                        Qualification = "Word-baseline correction is canonical-only. Default output must remain unchanged; its Word differences and missing mixed-root structure remain unsupported. Floating anchoring is separate." };
                });

            foreach (var canonical in new[] { false, true })
                foreach (var paragraphs in new[] { 1, 2 })
                {
                    var id = $"ordinary-{(canonical ? "canonical" : "legacy")}-{paragraphs}-paragraphs";
                    Scenario(id, () =>
                    {
                        var document = Read(sourceDocx, canonical);
                        Check(document.Sections.Count() == 1, "this source-derived control has one actual section");
                        var source = document.Footer!;
                        Check(source.Table is null && source.Paragraphs.Count == 1, "the source ordinary footer must be a known simple root paragraph");
                        var original = source.Paragraphs[0]; var roots = new List<Paragraph> { original };
                        if (paragraphs == 2)
                            roots.Add(new Paragraph { StyleId = original.StyleId, Formatting = original.Formatting,
                                MarkFormatting = original.MarkFormatting,
                                Runs = { new Run("Second footer control", original.Runs[0].Formatting) } });
                        HeaderFooter story;
                        if (canonical) story = HeaderFooter.FromOrderedBlocks(roots);
                        else { story = new HeaderFooter(); story.Paragraphs.AddRange(roots); }
                        var store = document.FinalSectionHeadersFooters;
                        store.Footer = store.EvenFooter = store.FirstFooter = story;
                        var text = roots.Select(paragraph => paragraph.PlainText).ToArray();
                        var view = View(document); var stable = BodyAndHeaderSnapshot(view);
                        var before = Baseline(view, 0, "Footer Left");
                        var baselinePaint = Capture(view);
                        if (canonical) CheckFlowBottom(view, story, 0);
                        else Check(JsonSerializer.Serialize(baselinePaint, Json) == JsonSerializer.Serialize(legacyCases[id].GetProperty("BaselinePaint"), Json),
                            "legacy control must retain the shipped spacing/placement without source-role guesses");
                        Save(view, id, output);
                        document.Page.FooterDistancePt += 12;
                        Relayout(view);
                        var shifted = Baseline(view, 0, "Footer Left");
                        Check(Math.Abs(shifted - before + 12) < .001, "authored footer-distance delta must move baseline exactly, without a fitted offset");
                        Check(stable == BodyAndHeaderSnapshot(view), "footer-only distance must leave body/header/page-count geometry unchanged");
                        if (canonical) CheckFlowBottom(view, story, 0);
                        else Check(JsonSerializer.Serialize(Capture(view), Json) == JsonSerializer.Serialize(legacyCases[id].GetProperty("ShiftedPaint"), Json),
                            "legacy distance control must retain its previous actual layout");
                        Save(view, id + "-distance", output);
                        var after = JsonSerializer.Serialize(Capture(view), Json);
                        Relayout(view);
                        Check(after == JsonSerializer.Serialize(Capture(view), Json), "repeated layout/export must retain the same product PDF operations");
                        Check(story.Paragraphs.SequenceEqual(roots) && roots.Select(paragraph => paragraph.PlainText).SequenceEqual(text),
                            "layout must not synthesize filler or rewrite authored paragraphs");
                        return new { CanonicalRead = canonical, Paragraphs = paragraphs, BeforeBaselinePt = before,
                            ShiftedBaselinePt = shifted, BaselinePaint = baselinePaint, ShiftedPaint = Capture(view),
                            SourceParagraphs = roots.Select(paragraph => new { paragraph.PlainText, paragraph.StyleId,
                                Raw = paragraph.Formatting, paragraph.MarkFormatting, Effective = Effective(view, paragraph) }).ToArray() };
                    });
                }

            void CheckFlowBottom(DocumentView view, HeaderFooter story, int page)
            {
                var surface = Surface(view);
                var items = FooterItems(view).Where(item => surface.PageIndexFromPageSpaceY(Number(item, "Y")) == page).ToArray();
                var paintEnd = items.Max(item => Number(item, "Y") + Math.Max(Number(item, "LineHeight"), Number(item, "Height")));
                var after = Effective(view, story.Paragraphs[^1]).SpaceAfterPt * Scale;
                var flowEnd = paintEnd + after;
                var authoredEdge = surface.PageTopDip(page) + view.Document.Page.HeightPt * Scale - view.Document.Page.FooterDistancePt * Scale;
                Check(Math.Abs(flowEnd - authoredEdge) < .001,
                    $"source-derived ordinary flow must end at authored footer edge: actual {flowEnd}, edge {authoredEdge}, source after {after}");
            }

            void Scenario(string id, Func<object> action)
            {
                var start = failures.Count; object? details = null;
                try { details = action(); }
                catch (Exception exception) { failures.Add(id + ": " + exception); }
                cases.Add(new { Id = id, Result = failures.Count == start ? "passed" : "failed", Details = details });
            }
            void Check(bool condition, string message) { if (!condition) failures.Add(message); }
        }, CancellationToken.None);
        var unchanged = Hash(sourceDocx) == reference.SourceSha256;
        if (!unchanged) failures.Add("Actual source file was changed.");
        var result = new { Result = failures.Count == 0 ? "passed" : "failed", Phase = "ordinary",
            Renderer = "actual Avalonia.Skia; UseHeadlessDrawing=false; production saved PDFs",
            SourceSha256 = reference.SourceSha256, WordPdfSha256 = reference.WordPdfSha256, SourceUnchanged = unchanged,
            ReferenceTolerancePt = reference.BaselineTolerancePt, Application = Identity(typeof(DocumentView).Assembly),
            Harness = Identity(typeof(FooterPositioningRegression).Assembly), Cases = cases, Failures = failures,
            Qualification = "Canonical-only measured footer anchoring; no font or offset calibration. Legacy/source-default render remains byte/pose compatible with the pre-change baseline; its unresolved Word differences are not relabeled green. No source-role inference or import activation. Floating-footer flow is separate." };
        File.WriteAllText(Path.Combine(output, "footer-positioning-regression.json"), JsonSerializer.Serialize(result, Json));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Real Skia ordinary footer cases: {cases.Count}; failures: {failures.Count}");
        return failures.Count == 0 ? 0 : 1;
    }

    private static TextDocument Read(string path, bool canonical)
    {
        if (!canonical) return DocxReader.Read(path);
        using var source = File.OpenRead(path);
        return DocxReader.Read(source, new DocxReadOptions(PreserveOrderedHeaderFooterStories: true));
    }
    private static DocumentView View(TextDocument document)
    {
        var ctor = typeof(DocumentView).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(CustomDictionaryStore)], null)!;
        var view = (DocumentView)ctor.Invoke([new CustomDictionaryStore(null)]);
        view.LoadDocument(document); view.Measure(new Size(1000, 1400)); view.Arrange(new Rect(0, 0, 1000, 1400)); return view;
    }
    private static HeaderFooter[] Stories(TextDocument document) => document.Sections.SelectMany(section => new[]
        { section.HeadersFooters.Header, section.HeadersFooters.Footer, section.HeadersFooters.FirstHeader,
            section.HeadersFooters.FirstFooter, section.HeadersFooters.EvenHeader, section.HeadersFooters.EvenFooter })
        .OfType<HeaderFooter>().Distinct<HeaderFooter>(ReferenceEqualityComparer.Instance).ToArray();
    private static object[] RootSnapshot(TextDocument document) => Stories(document).SelectMany(story => story.HasOrderedBlocks
        ? story.OrderedBlocks!.Cast<object>() : story.Paragraphs.Cast<object>()).ToArray();
    private static object Describe(HeaderFooter story) => new { story.HasOrderedBlocks, ParagraphCount = story.Paragraphs.Count,
        Roots = story.OrderedBlocks?.Select(block => block.GetType().Name).ToArray(), LegacyTable = story.Table is not null,
        FloatingRoots = story.OrderedBlocks?.OfType<Table>().Where(table => table.FloatingPosition is not null)
            .Select(table => table.FloatingPosition).ToArray() };
    private static double Baseline(DocumentView view, int page, string marker) => view.Document.Page.HeightPt
        - Flatten(view.BuildPdfContent().Pages[page].Ops).OfType<PdfText>().First(text => text.Text.StartsWith(marker, StringComparison.Ordinal)).Y;
    private static ParagraphFormatting Effective(DocumentView view, Paragraph paragraph) =>
        (ParagraphFormatting)typeof(DocumentView).GetMethod("ResolveParagraphFmt", BindingFlags.NonPublic | BindingFlags.Instance,
            null, [typeof(Paragraph)], null)!.Invoke(view, [paragraph])!;
    private static object? Value(object value, string name) => value.GetType().GetField(name,
        BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(value)
        ?? value.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(value);
    private static double Number(object value, string name) => (double)Value(value, name)!;
    private static object[] Collection(DocumentView view, string field) => ((System.Collections.IEnumerable)Value(view, field)!).Cast<object>().ToArray();
    private static object[] FooterItems(DocumentView view) => Collection(view, "_headerFooterItems")
        .Where(item => Value(item, "Slot")!.ToString()!.EndsWith("Footer", StringComparison.Ordinal)).ToArray();
    private static DocumentViewSurfacePlan Surface(DocumentView view) => (DocumentViewSurfacePlan)Value(view, "_surfacePlan")!;
    private static string BodyAndHeaderSnapshot(DocumentView view) => JsonSerializer.Serialize(new { view.PageCount,
        Body = Collection(view, "_placed").Select(item => new { Block = Value(item, "Block"), Offset = Value(item, "Offset"),
            X = Number(item, "X"), Y = Number(item, "Y"), W = Number(item, "W"), Height = Number(item, "LineHeight") }).ToArray(),
        Header = Collection(view, "_headerFooterItems").Where(item => Value(item, "Slot")!.ToString()!.EndsWith("Header", StringComparison.Ordinal))
            .Select(item => new { Text = Value(item, "Text"), X = Number(item, "X"), Y = Number(item, "Y"), Height = Number(item, "LineHeight") }).ToArray() }, Json);
    private static object Capture(DocumentView view) => new { view.PageCount, FooterDistancePt = view.Document.Page.FooterDistancePt,
        Items = FooterItems(view).Select(item => new { Text = Value(item, "Text"), Slot = Value(item, "Slot")!.ToString(),
            X = Number(item, "X"), Y = Number(item, "Y"), Height = Number(item, "Height"), LineHeight = Number(item, "LineHeight"),
            ParagraphIndex = Value(item, "Target") is { } target ? Value(target, "ParaIdx") : null }).ToArray(),
        TableSurfaces = Collection(view, "_headerFooterTableSurfaces").Select(item => new
            { Bounds = Value(item, "Bounds"), PageIndex = Value(item, "PageIndex"), Clip = Value(item, "Clip") }).ToArray(),
        PdfText = view.BuildPdfContent().Pages.Select((page, index) => new { Page = index + 1,
            Items = Flatten(page.Ops).OfType<PdfText>().Select(text => new { text.Text, text.X, BaselineFromTopPt = view.Document.Page.HeightPt - text.Y }).ToArray() }).ToArray() };
    private static void Relayout(DocumentView view) => typeof(DocumentView).GetMethod("Relayout", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [1000d]);
    private static void Save(DocumentView view, string id, string output)
    {
        using (var stream = File.Create(Path.Combine(output, id + ".pdf"))) FreeWAvaloniaPdfExport.Save(view, stream);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96)); bitmap.Render(view); bitmap.Save(Path.Combine(output, id + ".png"));
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
            if (operation is PdfClipGroup clip) { foreach (var child in Flatten(clip.Ops)) yield return child; }
            else if (operation is PdfOpacityGroup opacity) { foreach (var child in Flatten(opacity.Ops)) yield return child; }
            else yield return operation;
    }
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    private static object Identity(Assembly assembly) => new { Path = assembly.Location, Sha256 = Hash(assembly.Location),
        Mvid = assembly.ManifestModule.ModuleVersionId, Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
}
