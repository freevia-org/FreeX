using System.Collections;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.IO;
using FreeW.Core.Model;

// This lane records actual production paint, carets and exported Skia PDF bytes. The external
// PDF audit independently decodes glyph origins; private height observations alone are not proof.
internal static class TableCellLineSpacingRegression
{
    private const double DipPerPoint = 4d / 3;
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly string[] Variants = ["omitted", "explicit278", "explicit240", "explicit276", "exact32", "atleast32", "atleast1", "empty-root", "native-unbacked", "rtl", "rotated", "fit-text", "floating", "nested", "decorated"];

    internal static async Task<int> RunAsync(string output, string source01, string source06, string? baselinePath)
    {
        Directory.CreateDirectory(output);
        var sources = new[] { source01, source06 }.Select(path => (Path: path, Bytes: File.ReadAllBytes(path))).ToArray();
        var failures = new List<string>();
        var results = new List<Observation>();
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly);
        await session.Dispatch(() =>
        {
            foreach (var source in sources)
            {
                var sourceId = Path.GetFileNameWithoutExtension(source.Path);
                foreach (var variant in Variants)
                {
                    var id = sourceId + "-" + variant;
                    var document = Read(source.Bytes, variant == "empty-root");
                    var table = document.Blocks.OfType<Table>().Single();
                    var tableBlock = document.Blocks.IndexOf(table);
                    if (variant == "native-unbacked")
                    {
                        var native = TextDocument.CreateEmpty();
                        native.DefaultRun = document.DefaultRun;
                        native.DefaultParagraph = document.DefaultParagraph;
                        native.Page.WidthPt = document.Page.WidthPt; native.Page.HeightPt = document.Page.HeightPt;
                        native.Page.MarginLeftPt = document.Page.MarginLeftPt; native.Page.MarginRightPt = document.Page.MarginRightPt;
                        native.Page.MarginTopPt = document.Page.MarginTopPt; native.Page.MarginBottomPt = document.Page.MarginBottomPt;
                        native.Blocks.Clear(); native.Blocks.AddRange(document.Blocks);
                        foreach (var style in document.Styles) native.Styles.Add(style.Key, style.Value);
                        document = native;
                    }
                    foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                    {
                        if (variant == "rotated") cell.TextDirection = CellTextDirection.Rotate90;
                        if (variant == "fit-text") cell.FitText = true;
                        if (variant == "nested") cell.NestedTables.Add(Table.Create(1, 1));
                        foreach (var paragraph in cell.Paragraphs)
                        {
                            if (variant.StartsWith("explicit", StringComparison.Ordinal))
                                paragraph.Formatting = paragraph.Formatting with
                                {
                                    LineSpacing = int.Parse(variant[8..], CultureInfo.InvariantCulture) / 240d,
                                    LineSpacingIsSet = true,
                                };
                            if (variant is "exact32" or "atleast32" or "atleast1")
                                paragraph.Formatting = paragraph.Formatting with
                                {
                                    LineRule = variant == "exact32" ? LineSpacingRule.Exact : LineSpacingRule.AtLeast,
                                    LineHeightPt = variant == "atleast1" ? 1 : 32,
                                    LineSpacingIsSet = true,
                                };
                            if (variant == "rtl") paragraph.Formatting = paragraph.Formatting with { Rtl = true };
                            if (variant == "decorated")
                                foreach (var run in paragraph.Runs) run.Formatting = run.Formatting with { Underline = true };
                        }
                    }
                    if (variant == "floating") table.TextWrapping = true;
                    var before = CellFormatting(table);
                    var view = View(document);
                    var glyphs = Glyphs(view).Where(glyph => glyph.Block == tableBlock && glyph.Row >= 0 && !glyph.Sentinel).ToArray();
                    var cells = ((IEnumerable)typeof(DocumentView).GetField("_cellHits", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!)
                        .Cast<(Rect Rect, int Block, int Row, int Col)>().Where(cell => cell.Block == tableBlock)
                        .Select(cell => new Cell(cell.Row, cell.Col, cell.Rect.X, cell.Rect.Y, cell.Rect.Width, cell.Rect.Height)).ToArray();
                    var carets = glyphs.GroupBy(glyph => (glyph.Row, glyph.Col, glyph.Paragraph)).Select(group =>
                    {
                        var first = group.First();
                        view.PlaceCaretInCell(tableBlock, first.Row, first.Col, first.Paragraph, first.SourceOffset);
                        return new Caret(first.Row, first.Col, first.Paragraph, first.SourceOffset, view.CaretLeft, view.CaretTop);
                    }).ToArray();
                    var pdf = view.BuildPdfContent();
                    var text = pdf.Pages.Select((page, index) => new PdfPage(index + 1,
                        Flatten(page.Ops).OfType<PdfText>().Select(item => new Text(item.Text, item.X, item.Y, item.FontSize)).ToArray())).ToArray();
                    using (var stream = File.Create(Path.Combine(output, id + ".pdf")))
                    {
                        var save = FreeWAvaloniaPdfExport.Save(view, stream);
                        Check(save.Backend == PdfExportBackend.Skia && save.ImageDiagnostics.Count == 0, id + ": expected real Skia PDF without image diagnostics");
                    }
                    using (var bitmap = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96)))
                    {
                        bitmap.Render(view); bitmap.Save(Path.Combine(output, id + ".png"));
                    }
                    Check(CellFormatting(table).SequenceEqual(before), id + ": rendering/export changed the cell source graph");
                    if (variant == "omitted")
                    {
                        Check(document.Preserved.DocumentDefaults is { HasSourceRoot: false }, id + ": source absence provenance changed");
                        using var savedSource = new MemoryStream(); DocxWriter.Write(document, savedSource); savedSource.Position = 0;
                        using var package = new ZipArchive(savedSource, ZipArchiveMode.Read, leaveOpen: true);
                        using var stylesStream = package.GetEntry("word/styles.xml")!.Open();
                        Check(XDocument.Load(stylesStream).Root!.Element(W + "docDefaults") is null, id + ": save invented a source defaults root");
                        using var documentStream = package.GetEntry("word/document.xml")!.Open();
                        Check(!XDocument.Load(documentStream).Descendants(W + "tc").Descendants(W + "spacing").Attributes(W + "line").Any(),
                            id + ": save invented a cell line token");
                    }
                    Check(before.SequenceEqual(CellFormatting(table)), id + ": layout/export mutated source cell formatting");
                    if (variant == "omitted")
                    {
                        Check(document.Preserved.DocumentDefaults is { HasSourceRoot: false }, id + ": expected imported absent defaults root");
                        Check(document.UseWordApplicationDefaultLineSpacing, id + ": lost application-default source policy");
                        Check(table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs).All(p => !p.Formatting.LineSpacingIsSet), id + ": source unexpectedly authors a cell line token");
                        using var saved = new MemoryStream(); DocxWriter.Write(document, saved); saved.Position = 0;
                        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
                        using (var styleStream = archive.GetEntry("word/styles.xml")!.Open())
                            Check(XDocument.Load(styleStream).Root!.Element(W + "docDefaults") is null, id + ": save invented docDefaults");
                        saved.Position = 0;
                        var reopened = DocxReader.Read(saved);
                        Check(reopened.Preserved.DocumentDefaults is { HasSourceRoot: false } && reopened.UseWordApplicationDefaultLineSpacing, id + ": save/read lost omitted origin");
                    }
                    var firstParagraph = table.Rows[0].Cells[0].Paragraphs[0];
                    var font = DocumentRunFormattingResolver.Resolve(document, firstParagraph, firstParagraph.Runs[0]);
                    results.Add(new Observation(id, sourceId, variant, Hash(source.Bytes), document.Preserved.DocumentDefaults is not null,
                        document.Preserved.DocumentDefaults?.HasSourceRoot, document.UseWordApplicationDefaultLineSpacing,
                        font.FontFamily, font.FontSizePt, ActualFont(font), cells, glyphs, carets, text, Hash(File.ReadAllBytes(Path.Combine(output, id + ".pdf")))));
                }
            }
        }, CancellationToken.None);

        foreach (var source in sources)
        {
            Check(source.Bytes.SequenceEqual(File.ReadAllBytes(source.Path)), Path.GetFileName(source.Path) + ": source bytes changed");
            var sourceId = Path.GetFileNameWithoutExtension(source.Path);
            var omitted = results.Single(item => item.Source == sourceId && item.Variant == "omitted");
            var authored = results.Single(item => item.Source == sourceId && item.Variant == "explicit278");
            Check(SameGeometry(omitted, authored), sourceId + ": omitted imported cell advance/row/caret geometry differs from explicit Word auto278");
        }
        if (baselinePath is not null)
        {
            using var baseline = JsonDocument.Parse(File.ReadAllBytes(baselinePath));
            var old = baseline.RootElement.GetProperty("Cases").EnumerateArray().ToDictionary(item => item.GetProperty("Id").GetString()!);
            foreach (var current in results.Where(item => item.Variant is not ("omitted" or "explicit278")))
            {
                var expected = old[current.Id].Deserialize<Observation>()!;
                Check(SameGeometry(current, expected), current.Id + ": authored rule or unsupported structure changed retained geometry");
            }
        }
        var receipt = new
        {
            Result = failures.Count == 0 ? "passed" : "failed", Renderer = "production Avalonia.Skia / UseHeadlessDrawing=false",
            Application = Identity(typeof(DocumentView).Assembly), Harness = Identity(typeof(TableCellLineSpacingRegression).Assembly),
            Cases = results, Failures = failures,
            Qualification = "Omitted imported body table spacing versus same-source explicit Word278 controls; actual paint, carets and saved Skia PDF bytes. External PDF-origin/raster inspection is required separately. Word COM13.9 is not a physical glyph pitch. Width allocation is unchanged; no universal table or Word parity claim."
        };
        File.WriteAllText(Path.Combine(output, "table-cell-line-spacing.json"), JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Table cell production Skia cases: {results.Count}; failures: {failures.Count}");
        return failures.Count == 0 ? 0 : 1;
        void Check(bool okay, string message) { if (!okay) failures.Add(message); }
    }

    private static bool SameGeometry(Observation a, Observation b)
    {
        if (a.Cells.Length != b.Cells.Length || a.Glyphs.Length != b.Glyphs.Length || a.Carets.Length != b.Carets.Length) return false;
        var ay = a.Cells.First().Y; var by = b.Cells.First().Y;
        static bool Near(double x, double y) => Math.Abs(x - y) < 0.000001;
        return a.Cells.Zip(b.Cells).All(pair => pair.First.Row == pair.Second.Row && pair.First.Col == pair.Second.Col
                && Near(pair.First.X, pair.Second.X) && Near(pair.First.Y - ay, pair.Second.Y - by)
                && Near(pair.First.Width, pair.Second.Width) && Near(pair.First.Height, pair.Second.Height))
            && a.Glyphs.Zip(b.Glyphs).All(pair => pair.First.Ch == pair.Second.Ch && Near(pair.First.X, pair.Second.X)
                && Near(pair.First.Y - ay, pair.Second.Y - by) && Near(pair.First.Width, pair.Second.Width)
                && Near(pair.First.Height, pair.Second.Height))
            && a.Carets.Zip(b.Carets).All(pair => Near(pair.First.X, pair.Second.X) && Near(pair.First.Y - ay, pair.Second.Y - by));
    }

    private static TextDocument Read(byte[] bytes, bool emptyRoot)
    {
        using var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0;
        if (emptyRoot)
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true);
            var entry = archive.GetEntry("word/styles.xml")!;
            XDocument styles; using (var input = entry.Open()) styles = XDocument.Load(input);
            styles.Root!.Elements(W + "docDefaults").Remove(); styles.Root.AddFirst(new XElement(W + "docDefaults"));
            entry.Delete(); using var output = archive.CreateEntry("word/styles.xml").Open(); styles.Save(output);
        }
        stream.Position = 0; return DocxReader.Read(stream);
    }
    private static string[] CellFormatting(Table table) => table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)
        .Select(paragraph => JsonSerializer.Serialize(new { paragraph.Formatting, paragraph.MarkFormatting, Runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting }) })).ToArray();
    private static DocumentView View(TextDocument document)
    {
        var constructor = typeof(DocumentView).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(CustomDictionaryStore)], null)!;
        var view = (DocumentView)constructor.Invoke([new CustomDictionaryStore(null)]);
        view.LoadDocument(document); view.Measure(new Size(1000, 4000)); view.Arrange(new Rect(0, 0, 1000, 4000)); return view;
    }
    private static Glyph[] Glyphs(DocumentView view) => ((IEnumerable)typeof(DocumentView).GetField("_placed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!)
        .Cast<object>().Select(item => new Glyph(Value<int>(item, "Block"), Value<int>(item, "CellRow"), Value<int>(item, "CellCol"), Value<int>(item, "CellParaIdx"), Value<int>(item, "CellParaOffset"), Value<char>(item, "Ch"), Value<double>(item, "X"), Value<double>(item, "Y"), Value<double>(item, "W"), Value<double>(item, "LineHeight"), Value<bool>(item, "Sentinel"))).ToArray();
    private static T Value<T>(object value, string name) => (T)value.GetType().GetProperty(name)!.GetValue(value)!;
    private static object ActualFont(RunFormatting format)
    {
        var typeface = new Typeface(DocumentFontFamilyResolver.Resolve(format.FontFamily), format.Italic ? FontStyle.Italic : FontStyle.Normal, format.Bold ? FontWeight.Bold : FontWeight.Normal);
        using var layout = new TextLayout("Age", typeface, (format.FontSizePt ?? 11) * DipPerPoint, Brushes.Black);
        return new { Families = layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().Select(run => run.GlyphRun.GlyphTypeface.FamilyName).Distinct().ToArray(),
            PlatformTypefaces = layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().Select(run => run.GlyphRun.GlyphTypeface.PlatformTypeface.GetType().FullName).Distinct().ToArray() };
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
            if (operation is PdfClipGroup clip) { foreach (var child in Flatten(clip.Ops)) yield return child; }
            else if (operation is PdfOpacityGroup opacity) { foreach (var child in Flatten(opacity.Ops)) yield return child; }
            else yield return operation;
    }
    private static object Identity(Assembly assembly) => new { Sha256 = Hash(File.ReadAllBytes(assembly.Location)), Mvid = assembly.ManifestModule.ModuleVersionId,
        InformationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private sealed record Glyph(int Block, int Row, int Col, int Paragraph, int SourceOffset, char Ch, double X, double Y, double Width, double Height, bool Sentinel);
    private sealed record Cell(int Row, int Col, double X, double Y, double Width, double Height);
    private sealed record Caret(int Row, int Col, int Paragraph, int Offset, double X, double Y);
    private sealed record Text(string Value, double X, double Y, double FontSizePt);
    private sealed record PdfPage(int Page, Text[] Text);
    private sealed record Observation(string Id, string Source, string Variant, string SourceSha256, bool ImportedSnapshot, bool? HasSourceRoot, bool ApplicationDefault,
        string? FontFamily, double? FontSizePt, object ActualFont, Cell[] Cells, Glyph[] Glyphs, Caret[] Carets, PdfPage[] Pdf, string PdfSha256);
}
