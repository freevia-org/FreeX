using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelGroup = FreeW.Core.Model.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// Explicit authored bodyPr geometry only: no theme inheritance, null-property provenance,
/// Office-unsupported just/dist anchors, text autofit or run-range navigation contract is inferred.
/// Expected frames come from actual paint; font advances come from an independently observed
/// control. No shared text-layout planner or published caret-stop array supplies expected geometry.
/// </summary>
public sealed class TextBoxBodyPropertiesRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const double DipPerPoint = 96d / 72;
    private const string FillHex = "#A7D96D";
    private const string ShapeHex = "#41699B";
    private const string BodyHex = "#4B2E73";
    private const string Sentinel = "FOLLOWING_BODY_SENTINEL";
    private static readonly Color FillColor = Color.Parse(FillHex);
    private static readonly Color ShapeColor = Color.Parse(ShapeHex);
    private static readonly Color BodyColor = Color.Parse(BodyHex);

    [Theory]
    [InlineData("body-direct")]
    [InlineData("body-group")]
    [InlineData("header-direct")]
    [InlineData("footer-group")]
    public Task ExplicitZeroAndAsymmetricInsetsMoveRealPaintAndCaretAndConstrainWrapping(string surface) => Run(() =>
    {
        const string text = "MMMM MMMM MMMM MMMM";
        using var zero = new Fixture(surface, text, Properties(0, 0, 0, 0));
        using var inset = new Fixture(surface, text, Properties(18 * 12700, 9 * 12700, 48 * 12700, 5 * 12700));
        try
        {
            // These are independent routing/font/paint preconditions, before any new bodyPr oracle.
            var zeroPaint = ObserveAndPoint(zero);
            var insetPaint = ObserveAndPoint(inset);
            var zeroCaret = zeroPaint.Caret;
            var insetCaret = insetPaint.Caret;
            var advance = zeroPaint.Glyphs.Sum(glyph => glyph.Advance);
            var available = insetPaint.Frame.Width - 18 * DipPerPoint - 48 * DipPerPoint;
            var word = zeroPaint.Glyphs.Take(4).Sum(glyph => glyph.Advance);
            var space = zeroPaint.Glyphs[4].Advance;
            advance.Should().BeLessThan(zeroPaint.Frame.Width, "the zero-inset control fits on one line using actual Carlito advances");
            (2 * word + space).Should().BeLessThan(available);
            (3 * word + 2 * space).Should().BeGreaterThan(available,
                "the literal asymmetric frame admits two complete words but not three");

            zeroCaret.Left.Should().BeApproximately(zeroPaint.Frame.Left, .02, "explicit lIns=0 is an authored zero");
            zeroCaret.Top.Should().BeApproximately(zeroPaint.Frame.Top, .02, "explicit tIns=0 is an authored zero");
            insetCaret.Left.Should().BeApproximately(insetPaint.Frame.Left + 18 * DipPerPoint, .02);
            insetCaret.Top.Should().BeApproximately(insetPaint.Frame.Top + 9 * DipPerPoint, .02);
            zeroPaint.Glyphs[0].Baseline.X.Should().BeApproximately(zeroCaret.Left, .02);
            insetPaint.Glyphs[0].Baseline.X.Should().BeApproximately(insetCaret.Left, .02);
            LineCount(zeroPaint).Should().Be(1);
            LineCount(insetPaint).Should().Be(2, "authored right inset reduces the real line-breaking area");
            insetPaint.Glyphs.Should().OnlyContain(glyph =>
                glyph.Baseline.X >= insetPaint.Frame.Left + 18 * DipPerPoint - .02
                && glyph.Baseline.X + glyph.Advance <= insetPaint.Frame.Right - 48 * DipPerPoint + .02);
        }
        finally { zero.AssertSource(); inset.AssertSource(); }
    });

    [Theory]
    [InlineData("body-direct", ShapeTextAnchor.Top, false)]
    [InlineData("body-direct", ShapeTextAnchor.Center, false)]
    [InlineData("body-direct", ShapeTextAnchor.Bottom, false)]
    [InlineData("body-direct", ShapeTextAnchor.Center, true)]
    [InlineData("header-direct", ShapeTextAnchor.Center, true)]
    [InlineData("footer-group", ShapeTextAnchor.Bottom, false)]
    public Task ExplicitAnchorPlacesTheWholeTextBoxIndependentlyOfParagraphAlignment(
        string surface, ShapeTextAnchor anchor, bool centered) => Run(() =>
    {
        // Four DIP are explicit source values here, not a null/default or Word-default claim.
        var text = centered ? "TEXT\nWIDE_MORE" : "TEXT";
        using var top = new Fixture(surface, text, Properties(38100, 38100, 38100, 38100));
        using var target = new Fixture(surface, text, Properties(38100, 38100, 38100, 38100, anchor, centered));
        try
        {
            var control = ObserveAndPoint(top);
            var actual = ObserveAndPoint(target);
            var lines = control.Glyphs.GroupBy(glyph => Math.Round(glyph.Baseline.Y, 3)).ToArray();
            var naturalHeight = lines.Length * control.Caret.Height;
            var naturalWidth = lines.Max(line => line.Sum(glyph => glyph.Advance));
            naturalHeight.Should().BeGreaterThan(0).And.BeLessThan(actual.Frame.Height - 8);
            naturalWidth.Should().BeGreaterThan(0).And.BeLessThan(actual.Frame.Width - 8);
            var fraction = anchor switch { ShapeTextAnchor.Center => .5, ShapeTextAnchor.Bottom => 1d, _ => 0d };
            var expectedX = actual.Frame.Left + 4 + (centered ? (actual.Frame.Width - 8 - naturalWidth) / 2 : 0);
            var expectedY = actual.Frame.Top + 4 + fraction * (actual.Frame.Height - 8 - naturalHeight);
            var fontBaseline = control.Glyphs[0].Baseline.Y - control.Caret.Top;
            var caret = actual.Caret;
            top.Target.Formatting.Alignment.Should().Be(FreeW.Core.Model.TextAlignment.Left);
            target.Target.Formatting.Alignment.Should().Be(FreeW.Core.Model.TextAlignment.Left,
                "anchorCtr centers the text bounds, without rewriting paragraph alignment");
            target.Shape.TextParagraphs.Should().OnlyContain(paragraph =>
                paragraph.Formatting.Alignment == FreeW.Core.Model.TextAlignment.Left);
            caret.Left.Should().BeApproximately(expectedX, .03);
            caret.Top.Should().BeApproximately(expectedY, .03);
            actual.Glyphs[0].Baseline.X.Should().BeApproximately(expectedX, .03);
            actual.Glyphs[0].Baseline.Y.Should().BeApproximately(expectedY + fontBaseline, .03);
            if (centered)
            {
                lines.Should().HaveCount(2);
                Math.Abs(lines[0].Sum(glyph => glyph.Advance) - lines[1].Sum(glyph => glyph.Advance))
                    .Should().BeGreaterThan(10, "the anchorCtr control has genuinely unequal line widths");
                var placedLines = actual.Glyphs.GroupBy(glyph => Math.Round(glyph.Baseline.Y, 3)).ToArray();
                placedLines.Should().HaveCount(2);
                placedLines.Should().OnlyContain(line => Math.Abs(line.First().Baseline.X - expectedX) < .03,
                    "anchorCtr moves the shared text bounds; it must not center each Left-aligned line independently");
            }
            target.View.CaretLeft.Should().BeApproximately(caret.Left, .001);
            target.View.CaretTop.Should().BeApproximately(caret.Top, .001);
        }
        finally { top.AssertSource(); target.AssertSource(); }
    });

    [Theory]
    [InlineData("body-direct")]
    [InlineData("body-group")]
    [InlineData("header-direct")]
    [InlineData("footer-group")]
    public Task PublicPdfContainsTheActuallyPaintedTextBoxAtItsPhysicalFrame(string surface) => Run(() =>
    {
        const string token = "BOX_WORD";
        using var fixture = new Fixture(surface, token, Properties(38100, 38100, 38100, 38100));
        try
        {
            var paint = ObserveAndPoint(fixture);
            using var fonts = fixture.View.AcquireEmbeddedFontExport();
            using var shaped = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var operations = fixture.View.BuildPdfContentForSave(shaped);
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(fixture.View, output).Backend.Should().Be(PdfExportBackend.Skia);
            output.Length.Should().BeGreaterThan(0);
            using var pdf = PdfDocument.Open(output.ToArray());
            pdf.NumberOfPages.Should().Be(1);
            var page = pdf.GetPage(1);
            var letters = page.Letters.ToArray();
            var text = string.Concat(letters.Select(letter => letter.Value));
            text.Should().Contain(Sentinel, "the public PDF must retain ordinary BODY content too");
            // H/F absence is intentionally its own early publication assertion. Later geometry
            // assertions are not claimed reached if this presence oracle fails on the old product.
            text.Should().Contain(token, "an actually painted HF textbox must not disappear during public Save");
            var textOp = operations.Pages.SelectMany(p => Flatten(p.Ops)).OfType<PdfText>()
                .Should().ContainSingle(op => op.Text == token).Which;
            var expectedX = (paint.Frame.Left - paint.Paper.Left + 4) / DipPerPoint;
            textOp.X.Should().BeApproximately(expectedX, .03);
            var tokenStart = Enumerable.Range(0, letters.Length)
                .Should().ContainSingle(index => string.Concat(letters.Skip(index).Take(token.Length)
                    .Select(letter => letter.Value)) == token).Which;
            var first = letters[tokenStart];
            first.StartBaseLine.X.Should().BeApproximately(textOp.X, .1);
            first.StartBaseLine.Y.Should().BeApproximately(textOp.Y, .1);
            var frameBottom = fixture.Document.Page.HeightPt - (paint.Frame.Bottom - paint.Paper.Top) / DipPerPoint;
            textOp.Y.Should().BeGreaterThan(frameBottom).And.BeLessThan(frameBottom + paint.Frame.Height / DipPerPoint);
        }
        finally { fixture.AssertSource(); }
    });

    private static ShapeTextBodyProperties Properties(int left, int top, int right, int bottom,
        ShapeTextAnchor anchor = ShapeTextAnchor.Top, bool centered = false) =>
        new(left, top, right, bottom, anchor, centered);

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal Shape Shape { get; }
        internal Paragraph Target { get; }
        internal Paragraph Anchor { get; }
        internal ModelRun SourceRun { get; }
        internal ModelRun DrawingRun { get; }
        internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView View { get; }
        internal Window Window { get; }
        internal bool IsBody { get; }
        internal bool Grouped { get; }
        internal string Text { get; }
        internal string FontHash { get; }
        private readonly string _before;
        private readonly DocumentCommittedStateSnapshot _state;
        private readonly Block[] _blocks;
        private readonly Paragraph[] _textParagraphs;
        private readonly ModelRun[] _textRuns;
        private readonly ShapeTextBodyProperties _properties;
        private readonly HeaderFooter? _story;
        private readonly IDisposable _observer;
        private readonly List<DocumentCommittedTransition> _receipts = [];
        private int _changed;

        internal Fixture(string surface, string text, ShapeTextBodyProperties properties)
        {
            IsBody = surface.StartsWith("body", StringComparison.Ordinal);
            Grouped = surface.EndsWith("group", StringComparison.Ordinal); Text = text; _properties = properties;
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            Document.Page.MarginTopPt = 150; Document.Page.MarginBottomPt = 150;
            _textParagraphs = text.Split('\n').Select(value => Paragraph(value, ShapeHex)).ToArray();
            _textRuns = _textParagraphs.Select(paragraph => paragraph.Runs.Single()).ToArray();
            Target = _textParagraphs[0]; SourceRun = _textRuns[0];
            Shape = new Shape(ShapeKind.TextBox, 180, 72, FillHex)
            {
                TextBodyProperties = properties,
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront,
                    HorizontalAnchor = HorizontalAnchor.Page, VerticalAnchor = VerticalAnchor.Page,
                    HorizontalOffsetPt = 200, VerticalOffsetPt = IsBody ? 250 : 30 },
            };
            foreach (var paragraph in _textParagraphs) Shape.TextParagraphs.Add(paragraph);
            Anchor = Paragraph("ANCHOR", BodyHex);
            if (Grouped)
            {
                var group = new ModelGroup { WidthPt = 220, HeightPt = 92,
                    Placement = IsBody ? Shape.Placement : new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
                group.Children.Add(new Shape(ShapeKind.Rectangle, 8, 8, "#FFFFFF")); group.ChildOffsets.Add((0, 0));
                group.Children.Add(Shape); group.ChildOffsets.Add((10, 4)); DrawingRun = ModelRun.FromDrawingGroup(group);
                // Existing public readonly BODY group navigation needs an actual revision source.
                // This is a real imported-style metadata row, not a private caret/target injection.
                if (IsBody) Target.ParagraphFormatRevision = new(ParagraphFormatting.Default, "Review", "2026-01-01T00:00:00Z");
            }
            else DrawingRun = ModelRun.FromShape(Shape);
            Anchor.Runs.Add(DrawingRun);
            Document.Blocks.Add(IsBody ? Anchor : Paragraph("BODY", BodyHex));
            Document.Blocks.Add(Paragraph(Sentinel, BodyHex));
            if (!IsBody)
            {
                if (Grouped)
                {
                    var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 360;
                    table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
                    table.Rows[0].HeightPt = 100; table.Rows[0].HeightRule = TableRowHeightRule.AtLeast;
                    table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Anchor);
                    _story = HeaderFooter.FromOrderedBlocks([table]); Document.FinalSectionHeadersFooters.Footer = _story;
                }
                else { _story = new HeaderFooter { Paragraphs = { Anchor } }; Document.FinalSectionHeadersFooters.Header = _story; }
            }
            HeaderFooter.ValidateOrderedDocumentOwnership(Document);
            FontHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(Document, false));
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            View.AttachDocument(Owner); Window = new Window { Width = 900, Height = 1100, Content = View };
            Window.Show(); Layout(View); View.Focus().Should().BeTrue();
            View.FindNext(Sentinel).Should().BeTrue("the independent ordinary BODY control must be reachable");
            Key(View, global::Avalonia.Input.Key.Left); Layout(View);
            _before = Snapshot(Document); _blocks = Document.Blocks.ToArray(); _state = Owner.GetCommittedState();
            Owner.Changed += Changed;
            _observer = Owner.ObserveCommittedTransitions(_receipts.Add, fault => throw fault.Exception);
        }

        internal void Place()
        {
            Window.Activate(); View.Focus().Should().BeTrue();
            if (!IsBody)
            {
                var instance = View.HeaderFooterShapeRenderInstances
                    .Should().ContainSingle(item => ReferenceEquals(item.SourceTarget.Shape, Shape),
                        "fixture admission must materialize the intended native HF shape").Which;
                View.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 0).Should().BeTrue(
                    "the existing public HF placement route is a fixture precondition, not the new bodyPr oracle");
            }
            else if (Grouped)
            {
                var row = RevisionList.Enumerate(Document).Should().ContainSingle().Which;
                row.Paragraph.Should().BeSameAs(Target);
                var packet = RevisionList.ResolveNavigationTarget(Document, row); packet.Should().NotBeNull();
                View.TryNavigateRevisionBodyShape(packet!).Should().BeTrue(
                    "the independently established readonly group navigation must admit this fixture before bodyPr geometry is assessed");
            }
            else
            {
                View.SelectFloating(0, Anchor.Runs.IndexOf(DrawingRun));
                View.EnterSelectedShapeTextEditing().Should().BeTrue();
                // Ordinary Home is visual-line start: once the authored insets cause wrapping,
                // entering at the run end legitimately moves to offset10. Use the existing story
                // start gesture to establish offset0 before testing any pointer/geometry behavior.
                Key(View, global::Avalonia.Input.Key.Home, KeyModifiers.Control);
            }
            Layout(View); AssertCaretOwner();
        }

        internal void AssertCaretOwner()
        {
            if (IsBody)
            {
                View.HeaderFooterShapeCaretInfo.Should().BeNull(); View.ShapeTextCaretInfo.Should().NotBeNull();
                var caret = View.ShapeTextCaretInfo!.Value; caret.BlockIndex.Should().Be(0);
                caret.RunIndex.Should().Be(Anchor.Runs.IndexOf(DrawingRun)); caret.TextParagraphIndex.Should().Be(0);
                caret.TextRunIndex.Should().Be(0); caret.Offset.Should().Be(0);
            }
            else
            {
                View.ShapeTextCaretInfo.Should().BeNull(); View.HeaderFooterShapeCaretInfo.Should().NotBeNull();
                var caret = View.HeaderFooterShapeCaretInfo!.Value;
                caret.SourceTarget.Shape.Should().BeSameAs(Shape); caret.ParagraphIndex.Should().Be(0);
                caret.RunIndex.Should().Be(0); caret.Offset.Should().Be(0);
            }
            View.SelectedText.Should().BeEmpty();
        }

        internal void AssertSource()
        {
            Snapshot(Document).Should().Be(_before); Owner.GetCommittedState().Should().Be(_state);
            _changed.Should().Be(0); _receipts.Should().BeEmpty(); View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
            Document.Blocks.Should().Equal(_blocks); Anchor.Runs.Should().Contain(DrawingRun);
            Shape.TextParagraphs.Should().Equal(_textParagraphs);
            for (var index = 0; index < _textParagraphs.Length; index++)
                _textParagraphs[index].Runs.Should().ContainSingle().Which.Should().BeSameAs(_textRuns[index]);
            Target.Runs.Should().ContainSingle().Which.Should().BeSameAs(SourceRun);
            Shape.TextBodyProperties.Should().BeSameAs(_properties);
            if (!IsBody) (Grouped ? Document.FinalSectionHeadersFooters.Footer : Document.FinalSectionHeadersFooters.Header).Should().BeSameAs(_story);
        }

        private void Changed() => _changed++;
        public void Dispose() { _observer.Dispose(); Owner.Changed -= Changed; Window.Close(); View.Dispose(); Owner.Dispose(); }
    }

    private sealed record Glyph(string Text, Point Baseline, double Advance, string FontHash, Rect? Clip);
    private sealed record Paint(Rect Frame, Rect Paper, Glyph[] Glyphs, Rect Caret);

    private static Paint ObserveAndPoint(Fixture fixture)
    {
        fixture.Place();
        var actual = PaintText(fixture);
        var caret = Caret(fixture.View);
        fixture.View.CaretLeft.Should().BeApproximately(caret.Left, .001);
        fixture.View.CaretTop.Should().BeApproximately(caret.Top, .001);
        ContainsInclusive(actual.Frame, caret.Center).Should().BeTrue("the starting fixture caret must really be visible");
        var point = fixture.View.TranslatePoint(caret.Center, fixture.Window); point.Should().NotBeNull();
        fixture.Window.MouseDown(point!.Value, MouseButton.Left); fixture.Window.MouseUp(point.Value, MouseButton.Left);
        Layout(fixture.View); fixture.AssertCaretOwner();
        var pointed = Caret(fixture.View); EqualRect(pointed, caret);
        fixture.AssertSource(); return actual with { Caret = pointed };
    }

    private static Paint PaintText(Fixture fixture)
    {
        var captured = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } run || node.Foreground is not ISolidColorBrush brush
                || brush.Color != ShapeColor && brush.Color != BodyColor) return;
            run.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            double advance = 0; foreach (var glyph in run.GlyphInfos) advance += glyph.GlyphAdvance;
            using (stream) captured[node] = new(run.Characters.Span.ToString(), run.BaselineOrigin, advance,
                Convert.ToHexStringLower(SHA256.HashData(stream!)), null);
        }))
        { using var context = drawing.Open(); fixture.View.Render(context); }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var glyphs = new List<(Glyph Glyph, Color Color)>();
        foreach (var node in nodes)
            if (node.Drawing is GlyphRunDrawing glyph && captured.TryGetValue(glyph, out var value))
                glyphs.Add((value with { Baseline = value.Baseline.Transform(node.Transform), Clip = node.Clip },
                    ((ISolidColorBrush)glyph.Foreground!).Color));
        var boxes = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == FillColor)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform)).ToArray();
        var frame = boxes.Should().ContainSingle("one actual filled textbox must paint").Which;
        frame.Width.Should().BeApproximately(fixture.Shape.WidthPt * DipPerPoint, .01);
        frame.Height.Should().BeApproximately(fixture.Shape.HeightPt * DipPerPoint, .01);
        var papers = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Where(rect => Math.Abs(rect.Width - fixture.Document.Page.WidthPt * DipPerPoint) < .01
                && Math.Abs(rect.Height - fixture.Document.Page.HeightPt * DipPerPoint) < .01).ToArray();
        var paper = papers.Should().ContainSingle().Which;
        var shape = glyphs.Where(item => item.Color == ShapeColor).Select(item => item.Glyph).ToArray();
        string.Concat(shape.Select(glyph => glyph.Text)).Should().Be(fixture.Text.Replace("\r", "").Replace("\n", ""),
            "native text paint, not a model-only string or replacement character, is a fixture precondition");
        shape.Should().OnlyContain(glyph => glyph.FontHash == fixture.FontHash);
        shape.Should().OnlyContain(glyph => ContainsInclusive(frame, glyph.Baseline) && ContainsInclusive(paper, glyph.Baseline)
            && glyph.Clip != null && ContainsInclusive(glyph.Clip.Value, glyph.Baseline), "all observed text must honor real shape/page/table clips");
        string.Concat(glyphs.Where(item => item.Color == BodyColor).Select(item => item.Glyph.Text)).Should().Contain(Sentinel,
            "textbox clipping must not suppress the following ordinary BODY text");
        return new(frame, paper, shape, default);
    }

    private static Rect Caret(DocumentView view)
    {
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        return Drawings(drawing, Matrix.Identity).Where(node => node.Drawing is GeometryDrawing
                { Pen: null, Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == Colors.Black)
            .Select(node =>
            {
                var rect = ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform);
                return node.Clip is { } clip ? rect.Intersect(clip) : rect;
            }).Where(rect => rect.Width > 0 && rect.Height > 0)
            .Should().ContainSingle("one focused actual native caret must paint").Which;
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform, Rect? Clip)> Drawings(
        DrawingGroup group, Matrix parent, Rect? outer = null)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        var clip = outer;
        if (group.ClipGeometry is { } geometry)
        { var bounds = geometry.Bounds.TransformToAABB(transform); clip = clip is { } prior ? bounds.Intersect(prior) : bounds; }
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform, clip)) yield return item;
            else yield return (child, transform, clip);
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var item in operations)
        {
            yield return item;
            if (item is PdfClipGroup clip) foreach (var child in Flatten(clip.Ops)) yield return child;
            else if (item is PdfOpacityGroup opacity) foreach (var child in Flatten(opacity.Ops)) yield return child;
            else if (item is PdfRotationGroup rotation) foreach (var child in Flatten(rotation.Ops)) yield return child;
        }
    }

    private static int LineCount(Paint paint) => paint.Glyphs.Select(glyph => Math.Round(glyph.Baseline.Y, 3)).Distinct().Count();
    private static Paragraph Paragraph(string text, string color) => new()
        { Runs = { new ModelRun(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = color }) } };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.Blocks, document.FinalSectionHeadersFooters, document.Styles, document.DefaultRun,
        document.DefaultParagraph, document.Page, document.Properties, document.Protection, document.TrackRevisions,
        font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)),
    }, new JsonSerializerOptions { IncludeFields = true });
    private static void EqualRect(Rect actual, Rect expected)
    { actual.X.Should().BeApproximately(expected.X, .001); actual.Y.Should().BeApproximately(expected.Y, .001);
        actual.Width.Should().BeApproximately(expected.Width, .001); actual.Height.Should().BeApproximately(expected.Height, .001); }
    // Independent inclusive boundary tolerance: group/table transforms can differ by one ULP
    // (observed158.5333333333333 versus158.53333333333333). This does not move source/paint geometry.
    private static bool ContainsInclusive(Rect bounds, Point point) =>
        point.X >= bounds.Left - 1e-6 && point.X <= bounds.Right + 1e-6
        && point.Y >= bounds.Top - 1e-6 && point.Y <= bounds.Bottom + 1e-6;
    private static void Key(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 1100)); view.Arrange(new Rect(0, 0, 900, 1100)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
