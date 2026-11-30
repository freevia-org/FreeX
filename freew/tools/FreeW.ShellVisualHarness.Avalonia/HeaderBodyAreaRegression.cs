using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;

// Real Skia placements and serialized product PDFs; no dummy-font or guessed glyph-height oracle.
internal static class HeaderBodyAreaRegression
{
    private const double Scale = 4d / 3;
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };

    internal static async Task<int> RunAsync(string output)
    {
        Directory.CreateDirectory(output);
        var failures = new List<string>(); var cases = new List<object>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            var baseline = FirstBodyBaseline(View(Document(-1)));
            foreach (var blankCount in new[] { -1, 0, 1, 2 })
            {
                var id = blankCount < 0 ? "no-header" : $"inline-table-{blankCount}-authored-blanks";
                try
                {
                    var document = Document(blankCount); var story = document.Header;
                    var originalRoots = story?.OrderedBlocks!.ToArray();
                    var view = View(document);
                    var headerItems = Items(view);
                    var pageTop = SurfacePageTop(view);
                    var measuredEnd = blankCount <= 0 ? 35.4 * Scale + 34 * Scale
                        : headerItems.Where(item => (string)Field(item, "Text")! == string.Empty)
                            .Max(item => (double)Field(item, "Y")! + (double)Field(item, "Height")! + 10 * Scale) - pageTop;
                    var expectedInset = blankCount < 0 ? 0 : Math.Max(0, measuredEnd - 72 * Scale);
                    var actualBaseline = FirstBodyBaseline(view);
                    var actualInset = (actualBaseline - baseline) * Scale;
                    var start = failures.Count;
                    Check(Math.Abs(actualInset - expectedInset) < .05,
                        $"{id}: actual first-body inset {actualInset:F6}DIP must follow measured complete header extent {expectedInset:F6}DIP");
                    Check(document.Page.MarginTopPt == 72 && document.Page.HeaderDistancePt == 35.4,
                        id + ": layout must not rewrite authored margins/distance");
                    if (story is not null)
                    {
                        Check(story.OrderedBlocks!.SequenceEqual(originalRoots!), id + ": original ordered roots must survive layout");
                        Check(story.OrderedBlocks!.OfType<Paragraph>().All(p => p.Runs.Count == 0), id + ": no synthetic blank text");
                    }
                    using (var stream = File.Create(Path.Combine(output, id + ".pdf")))
                        FreeWAvaloniaPdfExport.Save(view, stream);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96));
                    bitmap.Render(view); bitmap.Save(Path.Combine(output, id + ".png"));
                    Check(Math.Abs(FirstBodyBaseline(view) - actualBaseline) < .001, id + ": repeated export/paint must be stable");
                    cases.Add(new { Id = id, Result = failures.Count == start ? "passed" : "failed", BaselinePt = actualBaseline,
                        MeasuredHeaderEndDip = measuredEnd, ExpectedInsetDip = expectedInset, ActualInsetDip = actualInset,
                        BlankHeightsDip = headerItems.Where(i => (string)Field(i, "Text")! == string.Empty).Select(i => (double)Field(i, "Height")!).ToArray() });
                }
                catch (Exception ex) { failures.Add(id + ": " + ex); cases.Add(new { Id = id, Result = "error" }); }
            }
        }, CancellationToken.None);
        var result = new { Result = failures.Count == 0 ? "passed" : "failed", Renderer = "actual Avalonia.Skia; UseHeadlessDrawing=false",
            Application = Identity(typeof(DocumentView).Assembly), Harness = Identity(typeof(HeaderBodyAreaRegression).Assembly), Cases = cases, Failures = failures,
            Qualification = "Canonical model-only header extent controls. Actual serialized PDF positions must be audited separately. Default DOCX importer may discard trailing header paragraphs; this harness does not enable ordered import or claim full Word equivalence." };
        File.WriteAllText(Path.Combine(output, "header-body-area-regression.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Real Skia header/body area cases: {cases.Count}; failures: {failures.Count}");
        return failures.Count == 0 ? 0 : 1;
        void Check(bool condition, string message) { if (!condition) failures.Add(message); }
    }

    private static TextDocument Document(int blanks)
    {
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Format;
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Page.HeaderDistancePt = 35.4;
        document.Blocks.Clear(); document.Blocks.Add(Text("Body anchor"));
        if (blanks >= 0)
        {
            var table = Table.Create(1, 1); table.Rows[0].HeightPt = 34; table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            table.DefaultCellMargins = new(3.6, 5.75, 3.6, 5.75);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Text("Header anchor"));
            table.Rows[0].Cells[0].ShadingColorHex = "#943634";
            var roots = new List<Block> { table };
            for (var i = 0; i < blanks; i++) roots.Add(new Paragraph { MarkFormatting = Format,
                Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 10, LineSpacing = 1.15 } });
            document.Header = HeaderFooter.FromOrderedBlocks(roots);
        }
        return document;
    }

    private static Paragraph Text(string text) => new() { Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 }, Runs = { new Run(text, Format) } };
    private static DocumentView View(TextDocument document)
    {
        var constructor = typeof(DocumentView).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(CustomDictionaryStore)], null)!;
        var view = (DocumentView)constructor.Invoke([new CustomDictionaryStore(null)]);
        view.LoadDocument(document); view.Measure(new Size(1000, 1400)); view.Arrange(new Rect(0, 0, 1000, 1400)); return view;
    }
    private static double FirstBodyBaseline(DocumentView view) => 792 - Flatten(view.BuildPdfContent().Pages[0].Ops).OfType<PdfText>().First(t => t.Text.StartsWith("Body anchor", StringComparison.Ordinal)).Y;
    private static double SurfacePageTop(DocumentView view)
    {
        var surface = typeof(DocumentView).GetField("_surfacePlan", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
        return (double)surface.GetType().GetMethod("PageTopDip")!.Invoke(surface, [0])!;
    }
    private static object[] Items(DocumentView view) => ((System.Collections.IEnumerable)typeof(DocumentView).GetField("_headerFooterItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!).Cast<object>().ToArray();
    private static object? Field(object value, string name) => value.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!.GetValue(value);
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
            if (operation is PdfClipGroup clip) { foreach (var child in Flatten(clip.Ops)) yield return child; }
            else if (operation is PdfOpacityGroup opacity) { foreach (var child in Flatten(opacity.Ops)) yield return child; }
            else yield return operation;
    }
    private static object Identity(Assembly assembly) => new { Path = assembly.Location,
        Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))).ToLowerInvariant(),
        Mvid = assembly.ManifestModule.ModuleVersionId, Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
}
