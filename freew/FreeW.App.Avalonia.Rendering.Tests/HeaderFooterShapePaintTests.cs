using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelGroup = FreeW.Core.Model.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapePaintTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string ShapeText = "SHAPE_TEXT_TOKEN";
    private const string FillHex = "#A7D96D";
    private static readonly Color FillColor = Color.Parse(FillHex);
    private static readonly Color ControlColor = Color.Parse("#4B2E73");
    private static readonly Color ShapeColor = Color.Parse("#41699B");
    private const double Width = 816;

    [Theory]
    [InlineData("body-direct", 0)]
    [InlineData("legacy-header-direct", 2)]
    [InlineData("legacy-footer-inline", 2)]
    [InlineData("legacy-even-footer-direct", 1)]
    [InlineData("legacy-first-header-group", 0)]
    [InlineData("ordered-header-direct", 2)]
    [InlineData("ordered-footer-cell-direct", 2)]
    [InlineData("ordered-header-nested-group", 2)]
    public Task ActualPaintContainsTheShapeOnItsActivePhysicalSlotWithoutSourceMutation(string surface, int expectedPage) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(surface);
            using var owner = new OpenDocumentEditingSession(fixture.Document);
            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            view.AttachDocument(owner);
            var before = Snapshot(fixture.Document); var state = owner.GetCommittedState(); var changed = 0;
            var transitions = new List<DocumentCommittedTransition>();
            owner.Changed += () => changed++;
            using var observer = owner.ObserveCommittedTransitions(transitions.Add, fault => throw fault.Exception);
            var blocks = fixture.Document.Blocks.ToArray(); var anchorRuns = fixture.Anchor.Runs.ToArray();
            var sourceRun = fixture.Target.Runs.Single(); var protection = fixture.Document.Protection;
            view.Measure(new Size(Width, 3600)); view.Arrange(new Rect(0, 0, Width, 3600));
            view.PageCount.Should().Be(3, "the fixture must expose real first/even/default physical slots");
            var painted = Capture(view);
            painted.Papers.Should().HaveCount(3);
            var marker = Marker(fixture.Slot);
            var markerGlyphs = painted.Glyphs.Where(glyph => glyph.Color == ControlColor
                && painted.Papers[expectedPage].Contains(glyph.Baseline)).ToArray();
            string.Concat(markerGlyphs.Select(glyph => glyph.Text)).Should().Contain(marker,
                "the ordinary marker must prove the requested HF slot is active before the shape assertion");
            markerGlyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontHash == fixture.FontHash,
                "the recorder observes the actual embedded regular Carlito program, not a requested family");
            AssertUnchanged();

            var fill = painted.ShapeFills.Should().ContainSingle(
                "one actual native filled shape must paint; a model Shape or replacement-character glyph is not geometry").Which;
            fill.Width.Should().BeGreaterThan(0); fill.Height.Should().BeGreaterThan(0);
            painted.Papers[expectedPage].Contains(fill.Center).Should().BeTrue();
            if (surface != "body-direct")
            {
                var paper = painted.Papers[expectedPage];
                if (HeaderFooterDialogPlanner.IsFooterSlot(fixture.Slot))
                    fill.Center.Y.Should().BeGreaterThan(paper.Bottom - PageLayout.PointsToDip(fixture.Document.Page.MarginBottomPt));
                else
                    fill.Center.Y.Should().BeLessThan(paper.Top + PageLayout.PointsToDip(fixture.Document.Page.MarginTopPt));
            }
            var text = painted.Glyphs.Where(glyph => glyph.Color == ShapeColor).ToArray();
            string.Concat(text.Select(glyph => glyph.Text)).Should().Be(ShapeText,
                "the actual textbox glyphs must draw once, with no U+FFFC transport substitute");
            text.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontHash == fixture.FontHash);
            text.Should().OnlyContain(glyph => fill.Contains(glyph.Baseline), "the text must belong to the actually painted shape");
            AssertUnchanged();

            void AssertUnchanged()
            {
                var after = Snapshot(fixture.Document);
                string.Equals(before, after, StringComparison.Ordinal).Should().BeTrue("the full source payload must be unchanged (before {0}, after {1})",
                    Hash(before), Hash(after));
                owner.GetCommittedState().Should().Be(state); changed.Should().Be(0); transitions.Should().BeEmpty();
                view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
                fixture.Document.Blocks.Should().Equal(blocks); fixture.Anchor.Runs.Should().Equal(anchorRuns);
                fixture.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(fixture.Target);
                fixture.Target.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
                fixture.Document.Protection.Should().BeSameAs(protection);
                if (fixture.Story is not null)
                    HeaderFooterDialogPlanner.GetSlot(fixture.Document.FinalSectionHeadersFooters, fixture.Slot).Should().BeSameAs(fixture.Story);
            }
        }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Paragraph Anchor, Paragraph Target, Shape Shape,
        HeaderFooter? Story, HeaderFooterSlotKind Slot, string FontHash);
    private sealed record Glyph(string Text, Point Baseline, Color Color, string FontHash);
    private sealed record Paint(Rect[] Papers, Rect[] ShapeFills, Glyph[] Glyphs);

    private static Fixture Create(string surface)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
        var slot = surface switch
        {
            "legacy-footer-inline" or "ordered-footer-cell-direct" => HeaderFooterSlotKind.Footer,
            "legacy-even-footer-direct" => HeaderFooterSlotKind.EvenFooter,
            "legacy-first-header-group" or "body-direct" => HeaderFooterSlotKind.FirstHeader,
            _ => HeaderFooterSlotKind.Header,
        };
        var target = Text(ShapeText, shape: true);
        var shape = new Shape(ShapeKind.TextBox, 120, 36, FillHex)
        {
            Placement = surface is "legacy-footer-inline" or "ordered-footer-cell-direct" ? null
                : new FloatingPlacement { Wrapping = ImageWrapping.InFront },
        };
        shape.TextParagraphs.Add(target);
        var anchor = Text(surface == "body-direct" ? "BODY_ANCHOR" : Marker(slot));
        ModelRun drawing;
        if (surface.EndsWith("group", StringComparison.Ordinal))
        {
            var group = Group(shape);
            if (surface == "ordered-header-nested-group") group = Group(group);
            drawing = ModelRun.FromDrawingGroup(group);
        }
        else drawing = ModelRun.FromShape(shape);
        anchor.Runs.Add(drawing);
        var body = surface == "body-direct" ? anchor : Text("BODY_PAGE_ONE");
        document.Blocks.Add(body);
        document.Blocks.Add(Text("BODY_PAGE_TWO")); document.Blocks.Add(Text("BODY_PAGE_THREE"));
        ((Paragraph)document.Blocks[1]).Formatting = ParagraphFormatting.Default with { PageBreakBefore = true, PageBreakBeforeIsSet = true };
        ((Paragraph)document.Blocks[2]).Formatting = ParagraphFormatting.Default with { PageBreakBefore = true, PageBreakBeforeIsSet = true };
        HeaderFooter? selected = null;
        foreach (var candidate in Enum.GetValues<HeaderFooterSlotKind>())
        {
            HeaderFooter story;
            if (candidate == slot && surface != "body-direct")
            {
                if (surface == "ordered-footer-cell-direct")
                {
                    var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 280;
                    table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(280);
                    table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(anchor);
                    story = HeaderFooter.FromOrderedBlocks([table]);
                }
                else story = surface.StartsWith("ordered-", StringComparison.Ordinal)
                    ? HeaderFooter.FromOrderedBlocks([anchor]) : new HeaderFooter { Paragraphs = { anchor } };
                selected = story;
            }
            else story = new HeaderFooter { Paragraphs = { Text(Marker(candidate)) } };
            HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, candidate, story);
        }
        HeaderFooter.ValidateOrderedDocumentOwnership(document);
        return new(document, anchor, target, shape, selected, slot,
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)));
    }

    private static ModelGroup Group(object target)
    {
        var group = new ModelGroup { WidthPt = 190, HeightPt = 58,
            Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
        group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12, "#FFFFFF")); group.Children.Add(target);
        group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((10, 4)); return group;
    }
    private static Paragraph Text(string value, bool shape = false) => new()
    {
        Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting() with
            { ColorHex = shape ? "#41699B" : "#4B2E73" }) },
    };
    private static string Marker(HeaderFooterSlotKind slot) => "MARK_" + slot.ToString().ToUpperInvariant();

    private static Paint Capture(DocumentView view)
    {
        // Observe scalar glyph/font data while the renderer owns each run. Never replay a borrowed drawing.
        var owned = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((assignedNode, _) =>
        {
            if (assignedNode.GlyphRun is not { } assignedRun || assignedNode.Foreground is not ISolidColorBrush assignedBrush
                || assignedBrush.Color != ControlColor && assignedBrush.Color != ShapeColor) return;
            assignedRun.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream)
                owned[assignedNode] = new(assignedRun.Characters.Span.ToString(), assignedRun.BaselineOrigin, assignedBrush.Color,
                    Convert.ToHexStringLower(SHA256.HashData(stream!)));
        }))
        {
            using var context = drawing.Open(); view.Render(context);
        }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var glyphs = new List<Glyph>();
        foreach (var drawingNode in nodes)
            if (drawingNode.Drawing is GlyphRunDrawing drawingRun && owned.TryGetValue(drawingRun, out var paintedGlyph))
            {
                var baseline = paintedGlyph.Baseline.Transform(drawingNode.Transform);
                if (drawingNode.Clip is { } glyphClip && !glyphClip.Contains(baseline)) continue;
                glyphs.Add(paintedGlyph with { Baseline = baseline });
            }
        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(view.Document.Page, DocumentViewLayoutKind.PrintLayout, Width);
        var papers = Geometry(Colors.White).Where(rect => Math.Abs(rect.Width - surface.PageWidthDip) < 0.001
            && Math.Abs(rect.Height - surface.PageHeightDip) < 0.001).OrderBy(rect => rect.Top).ToArray();
        papers.Should().HaveCount(view.PageCount, "all physical papers must be observed; this is not a one-paper recorder");
        for (var index = 0; index < papers.Length; index++)
        {
            papers[index].Left.Should().BeApproximately(surface.PageLeftDip, 0.001);
            papers[index].Top.Should().BeApproximately(surface.PageTopDip(index), 0.001);
        }
        return new(papers, Geometry(FillColor), glyphs.ToArray());
        Rect[] Geometry(Color color) => nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == color)
            .Select(node =>
            {
                var bounds = ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform);
                return node.Clip is { } clip ? bounds.Intersect(clip) : bounds;
            }).Where(bounds => bounds.Width > 0 && bounds.Height > 0).ToArray();
    }
    private static IEnumerable<(Drawing Drawing, Matrix Transform, Rect? Clip)> Drawings(DrawingGroup group, Matrix parent, Rect? parentClip = null)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        var clip = parentClip;
        if (group.ClipGeometry is { } geometry)
        {
            var bounds = geometry.Bounds.TransformToAABB(transform);
            clip = clip is { } outer ? bounds.Intersect(outer) : bounds;
        }
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform, clip)) yield return item;
            else yield return (child, transform, clip);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Select(BlockState).ToArray(),
        stories = document.Sections.Select(section => new { section.Page,
            slots = Enum.GetValues<HeaderFooterSlotKind>().Select(slot => StoryState(HeaderFooterDialogPlanner.GetSlot(section.HeadersFooters, slot))).ToArray() }).ToArray(),
        document.Styles, document.DefaultRun, document.DefaultParagraph, document.Properties, document.TrackRevisions,
        fonts = document.EmbeddedFonts.Select(font => new { font.Family,
            regular = font.Regular is null ? null : DocumentEmbeddedFontTests.Hash(font.Regular),
            bold = font.Bold is null ? null : DocumentEmbeddedFontTests.Hash(font.Bold) }).ToArray(),
    }, new JsonSerializerOptions { IncludeFields = true });
    private static object BlockState(Block block) => block switch
    { Paragraph paragraph => paragraph, Table table => table, _ => throw new InvalidOperationException("Unexpected fixture block.") };
    private static object? StoryState(HeaderFooter? story) => story is null ? null : new
    {
        roots = story.HasOrderedBlocks ? story.OrderedBlocks!.Select(BlockState).ToArray()
            : story.Table is { } table ? new object[] { table } : story.Paragraphs.Cast<object>().ToArray(),
        aliases = story.Paragraphs.ToArray(), story.OriginalSource,
    };
    private static string Hash(string value) => DocumentEmbeddedFontTests.Hash(System.Text.Encoding.UTF8.GetBytes(value));
}
