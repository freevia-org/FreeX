using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Proofing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

internal static class HeaderFooterOrderedRegression
{
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 12, ColorHex = "#7632A4" };
    internal static async Task<int> RunAsync(string output)
    {
        Directory.CreateDirectory(output); var cases = new List<object>(); var failures = new List<string>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            foreach (var slot in Enum.GetValues<HeaderFooterSlotKind>()) Case("mixed-" + slot, () =>
            {
                var outer = Table("before", "#943634"); var nested = Table("nested", "#3264AA"); var cell = outer.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after"));
                var blank = new Paragraph { MarkFormatting = Format with { FontSizePt = 24 } };
                var story = HeaderFooter.FromOrderedBlocks(new Block[] { Text("lead"), outer, blank, Table("second", "#26734D"), Text("tail") }); var roots = story.OrderedBlocks!.ToArray(); var aliases = story.Paragraphs.ToArray(); var view = View(Document(story, slot));
                Check(view.HeaderFooterCaretInfo is null, "initial proof must have no active HF caret");
                var items = Items(view).Where(item => !string.IsNullOrEmpty((string?)Field(item, "Text"))).ToArray();
                Check(items.Select(item => (string)Field(item, "Text")!).SequenceEqual(new[] { "lead", "before", "nested", "after", "second", "tail" }), "canonical paragraph order and text must be emitted once");
                Check(items.Zip(items.Skip(1)).All(pair => (double)Field(pair.First, "Y")! < (double)Field(pair.Second, "Y")!), "canonical flow advances through actual table heights");
                var pdf = Flatten(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToArray();
                foreach (var color in new[] { new PdfColor(148, 54, 52), new PdfColor(38, 115, 77), new PdfColor(50, 100, 170) }) Check(pdf.OfType<PdfFillRect>().Any(op => op.Color == color), "actual PDF must include every authored table fill");
                Save(view, output, "mixed-" + slot);
                var item = items.Single(item => (string)Field(item, "Text")! == "nested"); var target = Field(item, "Target")!;
                var address = (HeaderFooterParagraphAddress?)target.GetType().GetProperty("SourceAddress", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!.GetValue(target);
                Check(address is not null && ReferenceEquals(address.Paragraph, nested.Rows[0].Cells[0].Paragraphs[0]) && address.Container.Path.Count == 2, "nested source target must carry the exact two-table owner path");
                var glyphs = GlyphInk(view); Check(glyphs.Length > 0, "production Skia must paint authored purple glyph ink");
                Hit(view, new Point((double)Field(item, "X")! + 1, (double)Field(item, "Y")! + 3)); Check(view.HeaderFooterCaretInfo?.ParaIdx == 2, "actual nested hit must resolve canonical flat paragraph2");
                view.InsertText("X"); Check(aliases[2].PlainText.Contains('X'), "typing must change the original nested paragraph"); story.EnsureValidStructure(); view.Undo(); Check(aliases[2].PlainText == "nested", "Undo restores original nested source"); Check(story.OrderedBlocks!.SequenceEqual(roots) && story.Paragraphs.SequenceEqual(aliases), "render/edit/Undo preserve original graph aliases");
                Check(blank.Runs.Count == 0, "authored blank must not acquire synthetic runs");
                return new { Slot = slot.ToString(), GlyphBounds = glyphs, Roots = roots.Length, FlatAliases = aliases.Length, NestedOwnerDepth = address?.Container.Path.Count, ParagraphY = items.Select(item => (double)Field(item, "Y")!).ToArray() };
            });
            foreach (var footer in new[] { false, true })
            {
                Case("blank-" + footer, () =>
                {
                    var table = Table("cell", "#943634"); var blank = new Paragraph { MarkFormatting = Format with { FontSizePt = 27 } }; var story = HeaderFooter.FromOrderedBlocks(new Block[] { table, blank }); var view = View(Document(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header)); Save(view, output, "blank-" + footer);
                    view.PlaceCaretInHeaderFooter(footer, 1, 0); var blankCaret = Caret(view); view.PlaceCaretInHeaderFooter(footer, 0, 0); var cellCaret = Caret(view); Check(blankCaret.Y > cellCaret.Y && blankCaret.Height > cellCaret.Height, "authored blank has separate source-mark caret metrics"); Check(blank.Runs.Count == 0 && story.OrderedBlocks!.Count == 2 && !view.CanUndo, "opening an authored blank does not mutate source"); return new { Footer = footer, BlankCaret = blankCaret, CellCaret = cellCaret };
                });
                Case("runless-" + footer, () =>
                {
                    var table = Table(string.Empty, "#943634"); table.Rows[0].HeightRule = TableRowHeightRule.Exact; table.Rows[0].HeightPt = 40; var paragraph = table.Rows[0].Cells[0].Paragraphs[0]; paragraph.Runs.Clear(); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var view = View(Document(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header)); Save(view, output, "runless-" + footer);
                    Check(view.HeaderFooterCaretInfo is null && paragraph.Runs.Count == 0, "runless decoration paints without caret/source text"); Check(Flatten(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).OfType<PdfFillRect>().Any(fill => fill.Color == new PdfColor(148, 54, 52) && Math.Abs(fill.Height - 40) < .01), "runless authored exact row retains real fill height"); return new { Footer = footer, Runs = paragraph.Runs.Count };
                });
                Case("clip-" + footer, () =>
                {
                    var outer = Table("after", "#943634"); outer.Rows[0].HeightRule = TableRowHeightRule.Exact; outer.Rows[0].HeightPt = 20;
                    var nested = Table("nested", "#3264AA"); nested.Rows[0].HeightRule = TableRowHeightRule.Exact; nested.Rows[0].HeightPt = 60; outer.Rows[0].Cells[0].NestedTables.Add(nested); outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
                    var story = HeaderFooter.FromOrderedBlocks(new Block[] { outer }); var view = View(Document(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header)); Save(view, output, "clip-" + footer);
                    var operations = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray(); Check(Flatten(operations).OfType<PdfFillRect>().Any(fill => fill.Color == new PdfColor(50, 100, 170) && Math.Abs(fill.Height - 60) < .01), "clipped child retains original60pt geometry"); Check(operations.OfType<PdfClipGroup>().Any(group => group.Height <= 20.01 && group.Ops.OfType<PdfFillRect>().Any(fill => fill.Color == new PdfColor(50, 100, 170))), "ancestor exact row clips child fill instead of compressing it"); story.EnsureValidStructure(); return new { Footer = footer, ParentHeightPt = outer.Rows[0].HeightPt, ChildHeightPt = nested.Rows[0].HeightPt };
                });
                Case("zero-" + footer, () =>
                {
                    var story = HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()); var view = View(Document(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header)); view.PlaceCaretInHeaderFooter(footer); view.ExitHeaderFooterCaret(); Save(view, output, "zero-" + footer); story.EnsureValidStructure(); Check(story.OrderedBlocks!.Count == 0 && story.Paragraphs.Count == 0 && !view.CanUndo, "opening/cancelling zero roots is view-only"); return new { Footer = footer, Roots = story.OrderedBlocks.Count };
                });
            }
        }, CancellationToken.None);
        var receipt = new { Result = failures.Count == 0 ? "passed" : "failed", Renderer = "production Avalonia.Skia / UseHeadlessDrawing=false", Application = Identity(typeof(DocumentView).Assembly), Model = Identity(typeof(HeaderFooter).Assembly), Harness = Identity(typeof(HeaderFooterOrderedRegression).Assembly), Cases = cases, Failures = failures, Qualification = "Native-model ordered roots; actual inactive-caret PNG and saved Skia PDF. Blank body/generous authored margins isolate story geometry. No importer activation, Word parity, floating placement or body reservation claim." };
        File.WriteAllText(Path.Combine(output, "hf-ordered-regression.json"), JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true })); foreach (var failure in failures) Console.Error.WriteLine(failure); Console.WriteLine($"Production Skia ordered HF entries: {cases.Count}; failures: {failures.Count}"); return failures.Count == 0 ? 0 : 1;
        void Check(bool condition, string message) { if (!condition) failures.Add(message); }
        void Case(string id, Func<object> run) { var first = failures.Count; try { var value = run(); cases.Add(new { Id = id, Result = failures.Count == first ? "passed" : "failed", Value = value }); } catch (Exception error) { failures.Add(id + ": " + error); cases.Add(new { Id = id, Result = "error" }); } }
    }
    private static Paragraph Text(string text) => new() { Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 }, Runs = { new Run(text, Format) } };
    private static Table Table(string text, string fill) { var table = FreeW.Core.Model.Table.Create(1, 1); table.DefaultCellMargins = new(3, 6, 3, 6); table.Rows[0].Cells[0].ShadingColorHex = fill; table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Text(text)); return table; }
    private static TextDocument Document(HeaderFooter story, HeaderFooterSlotKind slot)
    {
        var doc = TextDocument.CreateEmpty(); doc.DefaultRun = Format; doc.Page.WidthPt = 360; doc.Page.HeightPt = 600; doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 180; doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36; doc.Page.HeaderDistancePt = doc.Page.FooterDistancePt = 18; doc.Page.DifferentFirstPage = slot is HeaderFooterSlotKind.FirstHeader or HeaderFooterSlotKind.FirstFooter; doc.Page.DifferentOddEvenPages = slot is HeaderFooterSlotKind.EvenHeader or HeaderFooterSlotKind.EvenFooter;
        if (doc.Page.DifferentOddEvenPages) { doc.Blocks.Clear(); var p = new Paragraph(); p.Runs.Add(Run.PageBreak()); doc.Blocks.Add(p); doc.Blocks.Add(new Paragraph()); } HeaderFooterDialogPlanner.SetSlot(doc.FinalSectionHeadersFooters, slot, story); return doc;
    }
    private static DocumentView View(TextDocument document) { var ctor = typeof(DocumentView).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(CustomDictionaryStore)], null)!; var view = (DocumentView)ctor.Invoke([new CustomDictionaryStore(null)]); view.LoadDocument(document); view.Measure(new Size(800, 2200)); view.Arrange(new Rect(0, 0, 800, 2200)); return view; }
    private static void Save(DocumentView view, string output, string name) { using (var image = new RenderTargetBitmap(new PixelSize(800, 2200), new Vector(96, 96))) { image.Render(view); image.Save(Path.Combine(output, name + ".png")); } using var stream = File.Create(Path.Combine(output, name + ".pdf")); if (FreeWAvaloniaPdfExport.Save(view, stream).Backend != PdfExportBackend.Skia) throw new InvalidOperationException("Expected actual Skia PDF backend."); }
    private static Rect[] GlyphInk(DocumentView view) { var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context); return Walk(group, Matrix.Identity).Where(item => item.Drawing is GlyphRunDrawing glyph && glyph.Foreground is ISolidColorBrush brush && brush.Color == Color.Parse("#7632A4")).Select(item => item.Drawing.GetBounds().TransformToAABB(item.Transform)).ToArray(); }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Walk(DrawingGroup group, Matrix parent) { var transform = (group.Transform?.Value ?? Matrix.Identity) * parent; foreach (var drawing in group.Children) if (drawing is DrawingGroup nested) { foreach (var item in Walk(nested, transform)) yield return item; } else yield return (drawing, transform); }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops) { foreach (var op in ops) if (op is PdfClipGroup clip) { foreach (var child in Flatten(clip.Ops)) yield return child; } else if (op is PdfOpacityGroup opacity) { foreach (var child in Flatten(opacity.Ops)) yield return child; } else yield return op; }
    private static object? Field(object item, string name) => item.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(item);
    private static IEnumerable<object> Items(DocumentView view) => ((System.Collections.IEnumerable)typeof(DocumentView).GetField("_headerFooterItems", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!).Cast<object>();
    private static Rect Caret(DocumentView view) { object?[] args = [null]; return (bool)typeof(DocumentView).GetMethod("TryGetHfCaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, args)! ? (Rect)args[0]! : throw new InvalidOperationException("No actual source caret."); }
    private static void Hit(DocumentView view, Point point) => typeof(DocumentView).GetMethod("TryHitTestHeaderFooter", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [point, false]);
    private static object Identity(Assembly assembly) => new { Path = assembly.Location, Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))).ToLowerInvariant(), Mvid = assembly.ManifestModule.ModuleVersionId, Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
}
