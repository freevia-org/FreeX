using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelGroup = FreeW.Core.Model.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapeGeometryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const double Width = 816;
    private const string Token = "HF_GEOM";
    private const string BodyToken = "BODY_OVERLAP_TOKEN";
    private const string FillHex = "#A7D96D";
    private static readonly Color FillColor = Color.Parse(FillHex);
    private static readonly Color ShapeColor = Color.Parse("#41699B");
    private static readonly Color BodyColor = Color.Parse("#714D2B");

    [Theory]
    [InlineData("footer")]
    [InlineData("transformed-group")]
    [InlineData("table-footer")]
    [InlineData("projected-header")]
    public Task PublishedGeometryMatchesActualNativePaintAndIsDeeplyReadOnly(string kind) => Session.Dispatch(() =>
    {
        var fixture = Create(kind);
        using var owner = new OpenDocumentEditingSession(fixture.Document);
        using var view = Attach(owner, kind == "projected-header");
        var before = Snapshot(fixture.Document); var state = owner.GetCommittedState(); var changed = 0;
        var transitions = new List<DocumentCommittedTransition>();
        owner.Changed += () => changed++;
        using var observer = owner.ObserveCommittedTransitions(transitions.Add, fault => throw fault.Exception);
        Layout(view);
        var painted = Capture(view);
        var instance = TargetInstance(view, fixture);
        instance.PhysicalPageIndex.Should().Be(2); instance.DisplaySectionIndex.Should().Be(0);
        instance.Slot.Should().Be(fixture.Slot == HeaderFooterSlotKind.Footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header);
        instance.SourceTarget.Document.Should().BeSameAs(fixture.Document);
        instance.SourceTarget.AnchorParagraph.Should().BeSameAs(fixture.Anchor);
        instance.SourceTarget.AnchorRun.Should().BeSameAs(fixture.Anchor.Runs.Last());
        instance.SourceTarget.Shape.Should().BeSameAs(fixture.Shape);
        instance.SourceTarget.ChildPath.Should().Equal(kind == "transformed-group" ? new[] { 1, 1 } : Array.Empty<int>());
        view.IsHeaderFooterShapeRenderInstanceCurrent(instance).Should().BeTrue();
        view.TryGetHeaderFooterShapeRenderInstance(instance.SourceTarget, 2, out var exact).Should().BeTrue();
        exact.Should().BeSameAs(instance);
        view.TryGetHeaderFooterShapeRenderInstance(instance.SourceTarget, 1, out _).Should().BeFalse("an inactive physical slot is not a nearest-page fallback");

        var fill = painted.Fills.Should().ContainSingle().Which;
        EqualRect(instance.Bounds, fill.RawBounds);
        fill.Clip.Should().NotBeNull(); EqualRect(instance.Clip, fill.Clip!.Value);
        painted.Papers[2].Contains(fill.VisibleBounds.Center).Should().BeTrue();
        if (kind is "footer" or "table-footer")
            fill.VisibleBounds.Center.Y.Should().BeGreaterThan(painted.Papers[2].Bottom - PageLayout.PointsToDip(fixture.Document.Page.MarginBottomPt));
        if (kind == "table-footer")
        {
            fill.VisibleBounds.Width.Should().BeLessThan(fill.RawBounds.Width, "the real authored cell clip must truncate the oversized inline shape");
            instance.Clip.Width.Should().BeLessThan(instance.Bounds.Width);
        }
        if (kind == "projected-header")
            painted.Papers[2].Left.Should().BeGreaterThan(painted.Papers[0].Right, "the requested side-to-side host projection must actually be active");
        var glyphs = painted.Glyphs.Where(glyph => glyph.Color == ShapeColor).ToArray();
        glyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontHash == fixture.FontHash);
        if (kind != "table-footer") string.Concat(glyphs.Select(glyph => glyph.Text)).Should().Be(Token);
        instance.Glyphs.Should().HaveCount(Token.Length); instance.CaretStops.Should().NotBeEmpty();
        foreach (var glyph in glyphs)
        {
            glyph.Text.Should().HaveLength(1, "the actual shared native shape drawer emits one authored character at a time");
            var cell = instance.Glyphs.Where(candidateGlyph => candidateGlyph.Character == glyph.Text[0]).Should().ContainSingle().Which;
            Contains(cell.Rect, glyph.Baseline).Should().BeTrue("the recorded native baseline must lie in its published transformed glyph cell");
            var stop = instance.CaretStops.Where(candidateStop => candidateStop.ParagraphIndex == cell.ParagraphIndex
                && candidateStop.RunIndex == cell.RunIndex && candidateStop.Offset == cell.Offset).Should().ContainSingle().Which;
            Contains(stop.Rect, glyph.Baseline).Should().BeTrue("the transformed insertion edge must align with the actual painted glyph origin");
        }
        instance.TextClipCorners.Should().HaveCount(4);
        EqualRect(Bounds(instance.TextClipCorners), fill.RawBounds);
        ((IList<DocumentView.HeaderFooterShapeCaretStop>)instance.CaretStops).IsReadOnly.Should().BeTrue();
        ((IList<DocumentView.HeaderFooterShapeGlyph>)instance.Glyphs).IsReadOnly.Should().BeTrue();
        ((IList<Point>)instance.TextClipCorners).IsReadOnly.Should().BeTrue();
        Action addStop = () => ((IList<DocumentView.HeaderFooterShapeCaretStop>)instance.CaretStops).Add(default);
        Action addGlyph = () => ((IList<DocumentView.HeaderFooterShapeGlyph>)instance.Glyphs).Add(default);
        Action addCorner = () => ((IList<Point>)instance.TextClipCorners).Add(default);
        addStop.Should().Throw<NotSupportedException>(); addGlyph.Should().Throw<NotSupportedException>(); addCorner.Should().Throw<NotSupportedException>();
        SamePayload(before, fixture.Document); owner.GetCommittedState().Should().Be(state);
        changed.Should().Be(0); transitions.Should().BeEmpty(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Theory]
    [InlineData("page")]
    [InlineData("font")]
    [InlineData("source")]
    [InlineData("projection")]
    public Task InvalidatedLayoutRejectsTheOldOccurrenceImmediatelyAndPublishesFreshGeometry(string mutation) => Session.Dispatch(() =>
    {
        var fixture = Create("footer");
        using var owner = new OpenDocumentEditingSession(fixture.Document);
        using var view = Attach(owner);
        var peer = new DocumentEditingSession();
        using var peerLease = owner.AttachBodyView(peer);
        Layout(view); Capture(view);
        var previous = TargetInstance(view, fixture); var previousRect = previous.Bounds;
        var beforeMutation = owner.GetCommittedState(); var oldBodyCount = fixture.Document.Blocks.Count;
        var oldFooterDistance = fixture.Document.Page.FooterDistancePt;
        var previousStops = previous.CaretStops.ToArray();
        view.IsHeaderFooterShapeRenderInstanceCurrent(previous).Should().BeTrue();
        switch (mutation)
        {
            case "page":
                var page = fixture.Document.Page.Clone(); page.FooterDistancePt += 8;
                view.SetPageSettings(page); break;
            case "font":
                peer.Commands.Execute(new FormatParagraphRunsCommand(0, formatting => formatting with { FontSizePt = 16 })); break;
            case "source":
                peer.Commands.Execute(new InsertParagraphCommand(1, Text("ADDED_BODY"))); break;
            case "projection":
                view.ApplyViewDepthLayout(DocumentViewDepthLayoutPlanner.Build(FreeWViewDepthMode.SideToSidePreview)); break;
            default: throw new InvalidOperationException("Unknown fixture mutation.");
        }
        if (mutation == "page") fixture.Document.Page.FooterDistancePt.Should().Be(oldFooterDistance + 8);
        if (mutation == "font") ((Paragraph)fixture.Document.Blocks[0]).Runs[0].Formatting.FontSizePt.Should().Be(16);
        if (mutation == "source") fixture.Document.Blocks.Should().HaveCount(oldBodyCount + 1);
        if (mutation == "projection") owner.GetCommittedState().Should().Be(beforeMutation);
        else owner.GetCommittedState().ChangeSequence.Should().BeGreaterThan(beforeMutation.ChangeSequence);
        view.HeaderFooterShapeRenderInstances.Should().BeEmpty("dirty layout cannot advertise stale published geometry");
        view.IsHeaderFooterShapeRenderInstanceCurrent(previous).Should().BeFalse();
        view.TryGetHeaderFooterShapeRenderInstance(previous.SourceTarget, 2, out _).Should().BeFalse();
        previous.SourceTarget.IsCurrent.Should().BeTrue("these changes retain the exact canonical HF shape owner");
        var afterMutation = Snapshot(fixture.Document); var afterState = owner.GetCommittedState();
        // Force normal toolkit measurement for a host presentation change as well as model commands.
        view.InvalidateMeasure(); Layout(view); var painted = Capture(view);
        var current = TargetInstance(view, fixture);
        current.Should().NotBeSameAs(previous); view.IsHeaderFooterShapeRenderInstanceCurrent(current).Should().BeTrue();
        view.IsHeaderFooterShapeRenderInstanceCurrent(previous).Should().BeFalse();
        view.TryGetHeaderFooterShapeRenderInstance(previous.SourceTarget, 2, out var found).Should().BeTrue(); found.Should().BeSameAs(current);
        EqualRect(current.Bounds, painted.Fills.Should().ContainSingle().Which.RawBounds);
        previous.Bounds.Should().Be(previousRect); previous.CaretStops.Should().Equal(previousStops);
        SamePayload(afterMutation, fixture.Document); owner.GetCommittedState().Should().Be(afterState);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GlobalReadOnlyKeepsSourceBoundPaintAndGeometryCurrent(bool grouped) => Session.Dispatch(() =>
    {
        var fixture = Create(grouped ? "group" : "header", readOnly: true);
        using var owner = new OpenDocumentEditingSession(fixture.Document);
        using var view = Attach(owner);
        var before = Snapshot(fixture.Document); var state = owner.GetCommittedState(); var changes = 0;
        owner.Changed += () => changes++;
        Layout(view); var paint = Capture(view); var instance = TargetInstance(view, fixture);
        view.IsEditingLocked.Should().BeTrue(); instance.SourceTarget.IsCurrent.Should().BeTrue();
        view.IsHeaderFooterShapeRenderInstanceCurrent(instance).Should().BeTrue();
        view.TryGetHeaderFooterShapeRenderInstance(instance.SourceTarget, 2, out var found).Should().BeTrue(); found.Should().BeSameAs(instance);
        paint.Fills.Should().ContainSingle();
        string.Concat(paint.Glyphs.Where(glyph => glyph.Color == ShapeColor).Select(glyph => glyph.Text)).Should().Be(Token);
        SamePayload(before, fixture.Document); owner.GetCommittedState().Should().Be(state); changes.Should().Be(0);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public Task BehindDocumentFlagControlsRealPaintOrderAgainstOverlappingBodyGlyphs(bool grouped, bool behind) => Session.Dispatch(() =>
    {
        var fixture = Create(grouped ? "layer-group" : "layer-direct", behind: behind);
        using var owner = new OpenDocumentEditingSession(fixture.Document);
        using var view = Attach(owner);
        var before = Snapshot(fixture.Document); var state = owner.GetCommittedState();
        Layout(view); var paint = Capture(view); var instance = TargetInstance(view, fixture);
        var fill = paint.Fills.Should().ContainSingle().Which;
        var body = paint.Glyphs.Where(glyph => glyph.Color == BodyColor && paint.Papers[2].Contains(glyph.Baseline)).ToArray();
        string.Concat(body.Select(glyph => glyph.Text)).Should().Contain(BodyToken);
        body.Should().OnlyContain(glyph => glyph.FontHash == fixture.FontHash);
        string.Concat(paint.Glyphs.Where(glyph => glyph.Color == ShapeColor).Select(glyph => glyph.Text)).Should().Be(Token);
        var overlapping = body.Where(glyph => fill.VisibleBounds.Contains(glyph.Baseline)).ToArray();
        overlapping.Should().NotBeEmpty("the actual filled HF drawing must overlap an actual BODY glyph before paint-order comparison");
        view.IsHeaderFooterShapeRenderInstanceCurrent(instance).Should().BeTrue();
        if (behind) overlapping.Should().OnlyContain(glyph => fill.NodeIndex < glyph.NodeIndex,
            "behindDoc means display behind document text, including BODY text outside the HF story");
        else overlapping.Should().OnlyContain(glyph => fill.NodeIndex > glyph.NodeIndex);
        SamePayload(before, fixture.Document); owner.GetCommittedState().Should().Be(state);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Paragraph Anchor, Shape Shape, HeaderFooterSlotKind Slot, string FontHash);
    private sealed record Glyph(string Text, Point Baseline, Color Color, string FontHash, int NodeIndex = -1);
    private sealed record Fill(Rect RawBounds, Rect VisibleBounds, Rect? Clip, int NodeIndex);
    private sealed record Paint(Rect[] Papers, Fill[] Fills, Glyph[] Glyphs);

    private static Fixture Create(string kind, bool readOnly = false, bool behind = false)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
        for (var index = 0; index < 3; index++)
        {
            var paragraph = Text(BodyToken, BodyColor);
            if (index > 0) paragraph.Formatting = ParagraphFormatting.Default with { PageBreakBefore = true, PageBreakBeforeIsSet = true };
            document.Blocks.Add(paragraph);
        }
        var slot = kind is "footer" or "table-footer" ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header;
        var placement = kind is "footer" or "table-footer" ? null : new FloatingPlacement { Wrapping = ImageWrapping.InFront };
        var shape = new Shape(ShapeKind.TextBox, kind == "table-footer" ? 170 : 160, 42, FillHex) { Placement = placement };
        shape.TextParagraphs.Add(Text(Token, ShapeColor));
        var anchor = Text("SLOT_" + slot.ToString().ToUpperInvariant());
        object drawing = shape;
        if (kind.Contains("group", StringComparison.Ordinal))
        {
            var inner = Group(shape); drawing = inner;
            if (kind == "transformed-group")
            {
                shape.RotationAngle = 9; shape.FlipH = true; inner.RotationAngle = -7; inner.FlipV = true;
                var outer = Group(inner); outer.RotationAngle = 16; outer.FlipH = true; drawing = outer;
            }
        }
        if (kind.StartsWith("layer-", StringComparison.Ordinal))
        {
            var layer = new FloatingPlacement { Wrapping = behind ? ImageWrapping.Behind : ImageWrapping.InFront,
                VerticalAnchor = VerticalAnchor.Page, VerticalOffsetPt = document.Page.MarginTopPt,
                HorizontalAnchor = HorizontalAnchor.Margin };
            if (drawing is ModelGroup group) group.Placement = layer; else shape.Placement = layer;
        }
        anchor.Runs.Add(drawing is ModelGroup groupDrawing ? ModelRun.FromDrawingGroup(groupDrawing) : ModelRun.FromShape(shape));
        foreach (var candidate in Enum.GetValues<HeaderFooterSlotKind>())
        {
            HeaderFooter story;
            if (candidate == slot && kind == "table-footer")
            {
                var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 120;
                table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(120);
                table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(anchor);
                story = HeaderFooter.FromOrderedBlocks([table]);
            }
            else story = new HeaderFooter { Paragraphs = { candidate == slot ? anchor : Text("SLOT_" + candidate.ToString().ToUpperInvariant()) } };
            HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, candidate, story);
        }
        if (readOnly) document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
        HeaderFooter.ValidateOrderedDocumentOwnership(document);
        return new(document, anchor, shape, slot, DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)));
    }
    private static ModelGroup Group(object child)
    {
        var group = new ModelGroup { WidthPt = 230, HeightPt = 74, Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
        group.Children.Add(new Shape(ShapeKind.Rectangle, 10, 10, "#FFFFFF")); group.Children.Add(child);
        group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((8, 5)); return group;
    }
    private static Paragraph Text(string value, Color? color = null) => new()
    { Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting() with { ColorHex = color is { } ink ? $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}" : "#4B2E73" }) } };
    private static DocumentView Attach(OpenDocumentEditingSession owner, bool projected = false)
    {
        var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout }; view.AttachDocument(owner);
        if (projected) view.ApplyViewDepthLayout(DocumentViewDepthLayoutPlanner.Build(FreeWViewDepthMode.SideToSidePreview));
        return view;
    }
    private static void Layout(DocumentView view)
    { view.Measure(new Size(Width, 3600)); view.Arrange(new Rect(0, 0, Width, 3600)); view.PageCount.Should().Be(3); }
    private static DocumentView.HeaderFooterShapeRenderInstance TargetInstance(DocumentView view, Fixture fixture) =>
        view.HeaderFooterShapeRenderInstances.Where(instance => ReferenceEquals(instance.SourceTarget.Shape, fixture.Shape))
            .Should().ContainSingle().Which;
    private static bool Contains(Rect rectangle, Point point) => new Rect(rectangle.X - 0.01, rectangle.Y - 0.01,
        rectangle.Width + 0.02, rectangle.Height + 0.02).Contains(point);
    private static Rect Bounds(IEnumerable<Point> points)
    { var all = points.ToArray(); var x = all.Min(point => point.X); var y = all.Min(point => point.Y); return new(x, y, all.Max(point => point.X) - x, all.Max(point => point.Y) - y); }
    private static void EqualRect(Rect actual, Rect expected)
    { actual.X.Should().BeApproximately(expected.X, 0.001); actual.Y.Should().BeApproximately(expected.Y, 0.001);
        actual.Width.Should().BeApproximately(expected.Width, 0.001); actual.Height.Should().BeApproximately(expected.Height, 0.001); }
    private static void SamePayload(string before, TextDocument document)
    { var after = Snapshot(document); string.Equals(before, after, StringComparison.Ordinal).Should().BeTrue("source before {0}, after {1}", Hash(before), Hash(after)); }

    private static Paint Capture(DocumentView view)
    {
        var owned = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } run || node.Foreground is not ISolidColorBrush brush
                || brush.Color != ShapeColor && brush.Color != BodyColor) return;
            run.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) owned[node] = new(run.Characters.Span.ToString(), run.BaselineOrigin, brush.Color,
                Convert.ToHexStringLower(SHA256.HashData(stream!)));
        }))
        { using var context = drawing.Open(); view.Render(context); }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var glyphs = new List<Glyph>(); var fills = new List<Fill>(); var papers = new List<Rect>();
        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(view.Document.Page, DocumentViewLayoutKind.PrintLayout, Width)
            with { UsesHorizontalPageFlow = view.ViewDepthLayout.UsesHorizontalPageFlow };
        for (var index = 0; index < nodes.Length; index++)
        {
            var node = nodes[index];
            if (node.Drawing is GlyphRunDrawing glyphDrawing && owned.TryGetValue(glyphDrawing, out var glyph))
            {
                var baseline = glyph.Baseline.Transform(node.Transform);
                if (node.Clip is not { } glyphClip || glyphClip.Contains(baseline)) glyphs.Add(glyph with { Baseline = baseline, NodeIndex = index });
            }
            if (node.Drawing is not GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: not null } geometry) continue;
            var bounds = geometry.Geometry!.Bounds.TransformToAABB(node.Transform);
            if (brush.Color == FillColor)
            {
                var visible = node.Clip is { } clip ? bounds.Intersect(clip) : bounds;
                if (visible.Width > 0 && visible.Height > 0) fills.Add(new(bounds, visible, node.Clip, index));
            }
            if (brush.Color == Colors.White && Math.Abs(bounds.Width - surface.PageWidthDip) < 0.001
                && Math.Abs(bounds.Height - surface.PageHeightDip) < 0.001) papers.Add(bounds);
        }
        papers.Should().HaveCount(3).And.HaveCount(view.PageCount);
        for (var index = 0; index < papers.Count; index++)
        {
            papers[index].Left.Should().BeApproximately(surface.RenderedPageLeftDip(index), 0.001);
            papers[index].Top.Should().BeApproximately(surface.RenderedPageTopDip(index), 0.001);
        }
        return new(papers.ToArray(), fills.ToArray(), glyphs.ToArray());
    }
    private static IEnumerable<(Drawing Drawing, Matrix Transform, Rect? Clip)> Drawings(DrawingGroup group, Matrix parent, Rect? parentClip = null)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        var clip = parentClip;
        if (group.ClipGeometry is { } geometry)
        { var bounds = geometry.Bounds.TransformToAABB(transform); clip = clip is { } outer ? bounds.Intersect(outer) : bounds; }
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
        document.Styles, document.DefaultRun, document.DefaultParagraph, document.Properties, document.TrackRevisions, document.Protection,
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
