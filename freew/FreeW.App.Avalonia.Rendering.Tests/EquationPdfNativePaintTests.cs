using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Tokens;
using DrawingGroup = global::Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class EquationPdfNativePaintTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body", "text")]
    [InlineData("cell", "text")]
    [InlineData("body", "fraction")]
    [InlineData("cell", "fraction")]
    public Task PublicSaveKeepsTheNativeGlyphBaselinesAndColors(string surface, string kind) => Session.Dispatch(() =>
    {
        var observed = EquationScriptFormattingFixture.Observe(surface, kind, "off", "pdf-position");
        EquationScriptFormattingFixture.AssertNativePolicy(observed);
        EquationScriptFormattingFixture.AssertPdfTransport(observed);
        observed.Painted.Paper.Should().NotBeNull();
        var paper = observed.Painted.Paper!.Value;
        using var pdf = PdfDocument.Open(observed.PdfBytes);
        var letters = pdf.GetPage(1).Letters;
        letters.Should().HaveCount(observed.Native.Length);
        for (var index = 0; index < letters.Count; index++)
        {
            letters[index].StartBaseLine.X.Should().BeApproximately(
                (observed.Native[index].XDip - paper.X) / Paint.DipPerPoint, 0.002);
            letters[index].StartBaseLine.Y.Should().BeApproximately(
                792 - (observed.Native[index].YDip - paper.Y) / Paint.DipPerPoint, 0.002);
            Hex(letters[index].Color).Should().Be("#602B80");
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    public Task FractionBarUsesTheNativeVectorStrokeAndLeavesTheSourceUntouched(string surface) => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document(surface, new Equation([MathRun.Fraction("12", "34")]));
        using var view = Paint.Layout(document);
        var drawing = Record(view);
        var paper = Paper(drawing);
        var expected = NativeStrokes(drawing, Colors.Black, paper, 792);
        expected.Should().ContainSingle();
        var bytes = SaveUnchanged(view, document, paragraph, run);
        using var pdf = PdfDocument.Open(bytes);
        string.Concat(pdf.GetPage(1).Letters.Select(letter => letter.Value)).Should().Be("1234");
        AssertStrokes(PdfStrokes(pdf.GetPage(1), "#000000"), expected);
    }, CancellationToken.None);

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    public Task TextEquationKeepsNativeUnderlineStrikeAndAuthoredHighlight(string surface) => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document(surface, Equation.FromText("12"));
        run.Formatting = run.Formatting with
        {
            Underline = true, Strikethrough = true, HighlightColorHex = "#55AA33",
        };
        using var view = Paint.Layout(document);
        var drawing = Record(view); var paper = Paper(drawing);
        var native = NativeStrokes(drawing, Paint.TextColor, paper, 792);
        native.Should().HaveCountGreaterThanOrEqualTo(2);
        Nodes(drawing, Matrix.Identity).Any(item => item.Drawing is GeometryDrawing
        { Brush: ISolidColorBrush { Color: var color } } && color == Color.Parse("#55AA33")).Should().BeTrue();
        var bytes = SaveUnchanged(view, document, paragraph, run);
        using var pdf = PdfDocument.Open(bytes); var page = pdf.GetPage(1);
        string.Concat(page.Letters.Select(letter => letter.Value)).Should().Be("12");
        AssertStrokes(PdfStrokes(page, "#602B80"), native);
        page.ExperimentalAccess.Paths.Should().Contain(path => path.IsFilled && Hex(path.FillColor) == "#55AA33");
    }, CancellationToken.None);

    [Fact]
    public Task EquationOnTheSecondPageKeepsPageLocalCoordinatesAndOrdinaryText() => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document("body", new Equation([MathRun.Fraction("12", "34")]));
        paragraph.Formatting = paragraph.Formatting with { PageBreakBefore = true };
        document.Blocks.Insert(0, new Paragraph("ordinary"));
        using var view = Paint.Layout(document); view.PageCount.Should().Be(2);
        var bytes = SaveUnchanged(view, document, paragraph, run);
        using var pdf = PdfDocument.Open(bytes); pdf.NumberOfPages.Should().Be(2);
        string.Concat(pdf.GetPage(1).Letters.Select(letter => letter.Value)).Should().Be("ordinary");
        string.Concat(pdf.GetPage(2).Letters.Select(letter => letter.Value)).Should().Be("1234");
        foreach (var letter in pdf.GetPage(2).Letters)
        {
            letter.StartBaseLine.X.Should().BeInRange(0, 612);
            letter.StartBaseLine.Y.Should().BeInRange(0, 792);
        }
        GeneratedPdfGlyphUse.Read(pdf, 2).Should().NotBeEmpty()
            .And.OnlyContain(item => item.Font.EmbeddedTrueTypeProgram != null);
        PdfStrokes(pdf.GetPage(2), "#000000").Should().ContainSingle();
    }, CancellationToken.None);

    [Fact]
    public Task EmptyFractionStillExportsItsVisibleNativeBarWithoutInventingText() => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document("body", new Equation([MathRun.Fraction("", "")]));
        using var view = Paint.Layout(document); var drawing = Record(view); var paper = Paper(drawing);
        var native = NativeStrokes(drawing, Colors.Black, paper, 792); native.Should().ContainSingle();
        var bytes = SaveUnchanged(view, document, paragraph, run);
        using var pdf = PdfDocument.Open(bytes); pdf.GetPage(1).Letters.Should().BeEmpty();
        AssertStrokes(PdfStrokes(pdf.GetPage(1), "#000000"), native);
    }, CancellationToken.None);

    [Theory]
    [InlineData("body", false)]
    [InlineData("cell", false)]
    [InlineData("body", true)]
    [InlineData("cell", true)]
    public Task HyperlinkedEquationRetainsThePublicPdfClickTargetAndTooltip(string surface, bool fraction) => Session.Dispatch(() =>
    {
        var equation = fraction ? new Equation([MathRun.Fraction("12", "34")]) : Equation.FromText("12");
        var (document, paragraph, run) = Document(surface, equation);
        run.HyperlinkUrl = "https://example.invalid/math"; run.HyperlinkTooltip = "Math destination";
        using var view = Paint.Layout(document);
        using (var legacy = view.AcquireEmbeddedFontExport())
        using (var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open))
        {
            var content = view.BuildPdfContentForSave(fonts);
            content.Pages[0].LinkOverlays.Should().NotBeNull().And.NotBeEmpty();
            content.Pages[0].LinkOverlays.Should().OnlyContain(link => link.Tooltip == "Math destination"
                && link.Uri == "https://example.invalid/math");
        }
        var bytes = SaveUnchanged(view, document, paragraph, run);
        using var pdf = PdfDocument.Open(bytes); var links = pdf.GetPage(1).GetHyperlinks();
        links.Should().NotBeEmpty().And.OnlyContain(link => link.Uri == "https://example.invalid/math");
        links.Should().OnlyContain(link => link.Annotation.Content == "Math destination");
        links.Should().OnlyContain(link => link.Bounds.Width > 0 && link.Bounds.Height > 0);
        run.HyperlinkUrl.Should().Be("https://example.invalid/math"); run.HyperlinkTooltip.Should().Be("Math destination");
    }, CancellationToken.None);

    [Fact]
    public Task OrdinaryPublicPdfLinkAlsoRetainsItsCarrierTooltipAsAnnotationContents() => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document("body", Equation.FromText("12"));
        run.Equation = null; run.Text = "ordinary link";
        run.HyperlinkUrl = "https://example.invalid/ordinary"; run.HyperlinkTooltip = "Ordinary destination";
        using var view = Paint.Layout(document);
        using (var legacy = view.AcquireEmbeddedFontExport())
        using (var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open))
        {
            var content = view.BuildPdfContentForSave(fonts);
            content.Pages[0].LinkOverlays.Should().NotBeNull().And.NotBeEmpty();
            content.Pages[0].LinkOverlays.Should().OnlyContain(link => link.Tooltip == "Ordinary destination"
                && link.Uri == "https://example.invalid/ordinary");
        }
        using var pdf = PdfDocument.Open(SaveUnchanged(view, document, paragraph, run));
        var links = pdf.GetPage(1).GetHyperlinks();
        links.Should().NotBeEmpty().And.OnlyContain(link => link.Uri == "https://example.invalid/ordinary");
        links.Should().OnlyContain(link => link.Annotation.Content == "Ordinary destination");
    }, CancellationToken.None);

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    public Task InternalEquationLinkRetainsTheNamedTargetAndPublicGoToAnnotation(string surface) => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document(surface, Equation.FromText("12"));
        document.Blocks.Add(new Paragraph("destination") { BookmarkName = "math-destination" });
        run.HyperlinkAnchor = "#math-destination"; run.HyperlinkTooltip = "Internal math destination";
        using var view = Paint.Layout(document);
        using (var legacy = view.AcquireEmbeddedFontExport())
        using (var fonts = new DocumentView.ShapedPdfExportSource(legacy.Open))
        {
            var content = view.BuildPdfContentForSave(fonts);
            content.Pages[0].LinkOverlays.Should().NotBeNull().And.NotBeEmpty();
            content.Pages[0].LinkOverlays.Should().OnlyContain(link => link.DestinationName == "math-destination"
                && link.Tooltip == "Internal math destination" && link.Uri == null);
            content.Pages.SelectMany(page => page.NamedDestinations ?? []).Should()
                .Contain(destination => destination.Name == "math-destination");
        }
        var bytes = SaveUnchanged(view, document, paragraph, run);
        using var pdf = PdfDocument.Open(bytes); var page = pdf.GetPage(1);
        page.Dictionary.TryGet(NameToken.Create("Annots"), out IToken annotations).Should().BeTrue();
        var entries = Resolve(pdf, annotations).Should().BeOfType<ArrayToken>().Which.Data;
        entries.Select(entry => Resolve(pdf, entry)).OfType<DictionaryToken>().Should().Contain(annotation =>
            IsGoTo(pdf, annotation));
        run.HyperlinkAnchor.Should().Be("#math-destination");
    }, CancellationToken.None);

    [Fact]
    public Task ReentrantSourceChangeDuringMathPaintCannotReportACompletedPdf() => Session.Dispatch(() =>
    {
        var (document, _, run) = Document("body", Equation.FromText("12"));
        using var view = Paint.Layout(document); var original = run.Formatting; var changed = false;
        using var output = new MemoryStream(); output.Write("existing destination"u8); var before = output.ToArray();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((_, _) =>
        {
            if (changed) return;
            changed = true; run.Formatting = original with { FontSizePt = 19 };
        }))
        {
            try
            {
                Action save = () => FreeWAvaloniaPdfExport.Save(view, output);
                save.Should().Throw<InvalidOperationException>().WithMessage("*changed*");
                changed.Should().BeTrue("the source mutation must occur during the real export painter");
                output.ToArray().Should().Equal(before, "source admission must fail before writing to the destination");
            }
            finally { run.Formatting = original; }
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData("equation-replacement")]
    [InlineData("equal-run-replacement")]
    [InlineData("nested-content")]
    [InlineData("matrix-text")]
    [InlineData("matrix-equation")]
    [InlineData("delimiter-argument")]
    [InlineData("paragraph-format")]
    [InlineData("preceding-run")]
    [InlineData("surface-layout")]
    [InlineData("cell-occurrence")]
    [InlineData("original-document")]
    public Task ChangedMathGraphOrPhysicalAdmissionCannotWriteTheDestination(string mutation) => Session.Dispatch(() =>
    {
        var nested = Equation.FromText("12");
        var matrix = MathMatrix.FromCellEquations(new[] { new Equation?[] { Equation.FromText("12") } });
        var arguments = new List<string> { "34" };
        var equation = mutation switch
        {
            "nested-content" => new Equation([MathRun.Fraction(nested, Equation.FromText("34"))]),
            "matrix-text" or "matrix-equation" => new Equation([new MathRun { Kind = MathRunKind.Matrix, Matrix = matrix }]),
            "delimiter-argument" => new Equation([new MathRun { Kind = MathRunKind.Delimiter, Base = "12", AdditionalDelimiterArguments = arguments }]),
            _ => Equation.FromText("12"),
        };
        var (document, paragraph, run) = Document(mutation == "cell-occurrence" ? "cell" : "body", equation);
        var preceding = new Run("prior");
        if (mutation == "preceding-run") paragraph.Runs.Insert(0, preceding);
        using var view = Paint.Layout(document);
        if (mutation == "original-document")
        {
            view.ViewMode = DocumentViewMode.Draft;
            view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        }
        AssertMutationRefusesSave(view, () =>
        {
            switch (mutation)
            {
                case "equation-replacement": run.Equation = Equation.FromText("12"); break;
                case "equal-run-replacement": equation.Runs[0] = equation.Runs[0] with { }; break;
                case "nested-content": nested.Runs.Add(MathRun.PlainText("changed")); break;
                case "matrix-text": matrix.Rows[0][0] = "changed"; break;
                case "matrix-equation": matrix.CellEquations[0][0] = Equation.FromText("12"); break;
                case "delimiter-argument": arguments[0] = "changed"; break;
                case "paragraph-format": paragraph.Formatting = paragraph.Formatting with { Alignment = global::FreeW.Core.Model.TextAlignment.Right }; break;
                case "preceding-run": preceding.Text = "changed"; break;
                case "surface-layout": view.Measure(new Size(960, 1200)); view.Arrange(new Rect(0, 0, 960, 1200)); break;
                case "cell-occurrence":
                    var table = (Table)document.Blocks[0]; var replacement = Table.Create(1, 1).Rows[0];
                    replacement.Cells[0].Paragraphs.Clear(); replacement.Cells[0].Paragraphs.Add(paragraph);
                    table.Rows[0] = replacement; break;
                case "original-document": view.LoadDocument(new TextDocument { Blocks = { new Paragraph("replacement") } }); break;
                default: throw new ArgumentOutOfRangeException(nameof(mutation));
            }
        });
    }, CancellationToken.None);

    [Fact]
    public Task EarlierOrdinaryGlyphRecordingCannotChangeALaterMathOwnerBeforeAdmission() => Session.Dispatch(() =>
    {
        var (document, _, run) = Document("body", Equation.FromText("12"));
        var earlier = new Paragraph("prior e\u0301"); earlier.Runs[0].Formatting = new RunFormatting { Underline = true };
        document.Blocks.Insert(0, earlier);
        using var view = Paint.Layout(document);
        view.BodyUsesShapedLiteralText(earlier).Should().BeTrue("the earlier owner must use the real native glyph recorder");
        AssertMutationRefusesSave(view, () => run.Formatting = run.Formatting with { FontSizePt = 19 },
            drawing => drawing.GlyphRun is { } glyph && glyph.Characters.Span.ToString().Contains("prior", StringComparison.Ordinal));
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReusedMathParagraphStillRequiresEveryPhysicalCellOccurrence(bool nested) => Session.Dispatch(() =>
    {
        var (document, paragraph, run) = Document("body", Equation.FromText("12"));
        document.Blocks.Clear();
        var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Fixed;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([180, 180]);
        foreach (var cell in table.Rows[0].Cells)
        {
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph);
        }
        if (nested)
        {
            var outer = Table.Create(1, 1); outer.AutoFit = AutoFitMode.Fixed;
            outer.ColumnWidthsPt.Clear(); outer.ColumnWidthsPt.Add(420);
            var parent = outer.Rows[0].Cells[0]; parent.Paragraphs.Clear();
            parent.Paragraphs.Add(new Paragraph("outer before")); parent.Paragraphs.Add(new Paragraph("outer after"));
            parent.NestedTables.Add(table); parent.NestedTableParagraphOffsets.Add(1);
            document.Blocks.Add(outer);
        }
        else document.Blocks.Add(table);
        using var view = Paint.Layout(document);
        using (var positive = PdfDocument.Open(SaveUnchanged(view, document, paragraph, run)))
        {
            positive.GetPage(1).Letters.Count(letter => letter.Value == "1").Should().Be(2);
            positive.GetPage(1).Letters.Count(letter => letter.Value == "2").Should().Be(2);
        }
        var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1];
        AssertMutationRefusesSave(view, () =>
        {
            var replacement = Table.Create(1, 1).Rows[0].Cells[0];
            replacement.Paragraphs.Clear(); replacement.Paragraphs.Add(paragraph);
            table.Rows[0].Cells[1] = replacement;
        });
        table.Rows[0].Cells[0].Should().BeSameAs(first);
        table.Rows[0].Cells[1].Should().NotBeSameAs(second);
    }, CancellationToken.None);

    private static void AssertMutationRefusesSave(DocumentView view, Action mutate, Func<GlyphRunDrawing, bool>? eligible = null)
    {
        var changed = false;
        using var output = new MemoryStream(); output.Write("existing destination"u8); var before = output.ToArray();
        Exception? failure = null;
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((drawing, _) =>
        {
            if (changed || eligible is not null && !eligible(drawing)) return;
            changed = true; mutate();
        }))
        {
            try { FreeWAvaloniaPdfExport.Save(view, output); }
            catch (Exception exception) { failure = exception; }
        }
        changed.Should().BeTrue("the intended mutation must occur in a real export glyph callback before classifying its result");
        failure.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain("changed");
        output.ToArray().Should().Equal(before, "a refused math admission must precede destination writes");
    }

    private static (TextDocument Document, Paragraph Paragraph, Run Run) Document(string surface, Equation equation)
    {
        var document = new TextDocument
        {
            DefaultRun = new RunFormatting { FontFamily = "Arial", FontSizePt = 11 },
            UseWordApplicationDefaultRunFormatting = false,
        };
        var paragraph = new Paragraph("raw equation owner"); var run = paragraph.Runs.Single();
        run.Formatting = new RunFormatting { FontSizePt = 11, ColorHex = "#602B80" }; run.Equation = equation;
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.ColumnWidthsPt.Add(360);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            document.Blocks.Add(table);
        }
        else document.Blocks.Add(paragraph);
        return (document, paragraph, run);
    }

    private static byte[] SaveUnchanged(DocumentView view, TextDocument document, Paragraph paragraph, Run run)
    {
        var blocks = document.Blocks.ToArray(); var runs = paragraph.Runs.ToArray(); var raw = run.Formatting;
        var equation = run.Equation; var serialized = JsonSerializer.Serialize(equation); var text = run.Text;
        var caret = view.AutomationSnapshot(); var cellCaret = view.CellCaretInfo;
        var undo = view.CanUndo; var redo = view.CanRedo; var changed = 0;
        void OnChanged() => changed++;
        view.DocumentChanged += OnChanged;
        try
        {
            using var output = new MemoryStream();
            var result = FreeWAvaloniaPdfExport.Save(view, output);
            result.Backend.Should().Be(PdfExportBackend.Skia); result.FontDiagnostics.Should().BeEmpty();
            document.Blocks.Should().Equal(blocks); paragraph.Runs.Should().Equal(runs);
            run.Formatting.Should().BeSameAs(raw); run.Equation.Should().BeSameAs(equation);
            JsonSerializer.Serialize(equation).Should().Be(serialized); run.Text.Should().Be(text);
            view.AutomationSnapshot().Should().BeEquivalentTo(caret); view.CellCaretInfo.Should().Be(cellCaret);
            view.CanUndo.Should().Be(undo); view.CanRedo.Should().Be(redo); changed.Should().Be(0);
            return output.ToArray();
        }
        finally { view.DocumentChanged -= OnChanged; }
    }

    private sealed record Stroke(double Left, double Right, double Y, double Width);
    private static DrawingGroup Record(DocumentView view)
    {
        var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context); return group;
    }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Nodes(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var item in Nodes(nested, transform)) yield return item;
            else yield return (child, transform);
    }
    private static Rect Paper(DrawingGroup group) => Nodes(group, Matrix.Identity)
        .Where(item => item.Drawing is GeometryDrawing { Brush: ISolidColorBrush { Color: var color } } && color == Colors.White)
        .Select(item => ((GeometryDrawing)item.Drawing).Geometry!.Bounds.TransformToAABB(item.Transform))
        .Single(rect => Math.Abs(rect.Width - 816) < 0.001 && Math.Abs(rect.Height - 1056) < 0.001);
    private static Stroke[] NativeStrokes(DrawingGroup group, Color ink, Rect paper, double height) => Nodes(group, Matrix.Identity)
        .Where(item => item.Drawing is GeometryDrawing { Geometry: LineGeometry, Pen.Brush: ISolidColorBrush { Color: var color } } && color == ink)
        .Select(item =>
        {
            var drawing = (GeometryDrawing)item.Drawing; var line = (LineGeometry)drawing.Geometry!;
            var transform = (line.Transform?.Value ?? Matrix.Identity) * item.Transform;
            var a = line.StartPoint.Transform(transform); var b = line.EndPoint.Transform(transform);
            a.Y.Should().BeApproximately(b.Y, 0.001);
            return new Stroke((Math.Min(a.X, b.X) - paper.X) / Paint.DipPerPoint,
                (Math.Max(a.X, b.X) - paper.X) / Paint.DipPerPoint,
                height - (a.Y - paper.Y) / Paint.DipPerPoint, drawing.Pen!.Thickness / Paint.DipPerPoint);
        }).ToArray();
    private static Stroke[] PdfStrokes(UglyToad.PdfPig.Content.Page page, string ink) => page.ExperimentalAccess.Paths
        .Where(path => path.IsStroked && Hex(path.StrokeColor) == ink)
        .SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>()).Select(line =>
        {
            ((double)line.From.Y).Should().BeApproximately(line.To.Y, 0.002);
            return new Stroke(Math.Min(line.From.X, line.To.X), Math.Max(line.From.X, line.To.X), line.From.Y, (double)path.LineWidth);
        })).ToArray();
    private static Stroke[] Merge(IEnumerable<Stroke> source)
    {
        var result = new List<Stroke>();
        foreach (var line in source.OrderBy(line => line.Y).ThenBy(line => line.Left))
            if (result.Count > 0 && Math.Abs(result[^1].Y - line.Y) < 0.002
                && Math.Abs(result[^1].Width - line.Width) < 0.002 && line.Left <= result[^1].Right + 0.002)
                result[^1] = result[^1] with { Right = Math.Max(result[^1].Right, line.Right) };
            else result.Add(line);
        return result.ToArray();
    }
    private static void AssertStrokes(Stroke[] actual, Stroke[] expected)
    {
        var a = Merge(actual); var e = Merge(expected); a.Should().HaveCount(e.Length);
        for (var index = 0; index < a.Length; index++)
        {
            a[index].Left.Should().BeApproximately(e[index].Left, 0.002);
            a[index].Right.Should().BeApproximately(e[index].Right, 0.002);
            a[index].Y.Should().BeApproximately(e[index].Y, 0.002);
            a[index].Width.Should().BeApproximately(e[index].Width, 0.002);
        }
    }
    private static string? Hex(IColor? color)
    {
        if (color is null) return null;
        var (r, g, b) = color.ToRGBValues();
        return $"#{(int)Math.Round(r * 255):X2}{(int)Math.Round(g * 255):X2}{(int)Math.Round(b * 255):X2}";
    }
    private static IToken Resolve(PdfDocument document, IToken token)
    {
        for (var depth = 0; depth < 16; depth++)
            if (token is IndirectReferenceToken reference) token = document.Structure.GetObject(reference.Data).Data;
            else return token;
        throw new InvalidDataException("Unbounded annotation reference.");
    }
    private static bool IsGoTo(PdfDocument document, DictionaryToken annotation)
    {
        if (annotation.TryGet(NameToken.Create("Dest"), out IToken _)) return true;
        return annotation.TryGet(NameToken.Create("A"), out IToken action)
            && Resolve(document, action) is DictionaryToken dictionary
            && dictionary.TryGet(NameToken.Create("S"), out IToken kind)
            && Resolve(document, kind) is NameToken { Data: "GoTo" };
    }
}
