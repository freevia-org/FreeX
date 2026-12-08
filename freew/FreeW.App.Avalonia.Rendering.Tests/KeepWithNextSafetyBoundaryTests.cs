using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Conservative unsupported-path contrasts, not claims that legacy fallback is Word parity.</summary>
public sealed class KeepWithNextSafetyBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const double DipPerPoint = 4d / 3;
    private const string LongText = "LONGA\nLONGB\nLONGC\nLONGD\nLONGE";

    [Theory]
    [InlineData("later-capacity")]
    [InlineData("merge-repeat")]
    [InlineData("unknown-terminal")]
    [InlineData("continuous-section")]
    public Task UncertifiedTerminalOrPageProfileDoesNotAuthorizeAPartialKeepCertificate(string scenario) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
            document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
            document.Page.WidthPt = 612; document.Page.HeightPt = 300;
            document.Page.MarginTopPt = document.Page.MarginBottomPt = 60;
            document.Page.MarginLeftPt = document.Page.MarginRightPt = 72; document.Page.HeaderDistancePt = 10;
            var tags = new Dictionary<string, (Color Color, string Text)>();
            Paragraph Text(string tag, string value, double line = 20, bool keep = false)
            {
                var index = tags.Count + 1; var color = Color.FromRgb(90, (byte)(40 + index * 6), (byte)(50 + index * 8));
                tags.Add(tag, (color, value.Replace("\n", "")));
                return new Paragraph
                {
                    Formatting = ParagraphFormatting.Default with
                    {
                        LineRule = LineSpacingRule.Exact, LineHeightPt = line, LineSpacingIsSet = true,
                        SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                        KeepWithNext = keep, KeepWithNextIsSet = true, KeepLinesTogether = false,
                        KeepLinesTogetherIsSet = true, WidowControl = false, WidowControlIsSet = true,
                    },
                    Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting() with
                        { ColorHex = $"#{color.R:X2}{color.G:X2}{color.B:X2}" }) },
                };
            }
            document.Blocks.Add(Text("FILL", "FILL", 100));
            var heading = Text("HEADING", "HEADING", keep: true); document.Blocks.Add(heading);
            Table? table = null; Paragraph? longParagraph = null;
            if (scenario is "unknown-terminal" or "continuous-section")
            {
                longParagraph = Text("LONG", LongText, keep: true); document.Blocks.Add(longParagraph);
                if (scenario == "continuous-section")
                {
                    longParagraph.SectionBreak = new Section(document.Page.Clone(), SectionBreakKind.Continuous);
                    document.Blocks.Add(Text("TAIL", "TAIL"));
                }
                else
                {
                    var unsupported = Text("OBJECT", "OBJECT");
                    unsupported.Runs.Add(ModelRun.FromShape(new Shape(ShapeKind.Rectangle, 40, 80, "#D4AC0D")));
                    document.Blocks.Add(unsupported);
                }
            }
            else
            {
                var heights = scenario == "merge-repeat" ? new[] { 50d, 50, 80 } : new[] { 30d, 100, 100, 100 };
                table = Table.Create(heights.Length, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 360;
                table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); table.DefaultCellMargins = new TableCellMargins(0, 0, 0, 0);
                table.Formatting = table.Formatting with { Borders = false, HeaderRow = false, BandedRows = false, RepeatHeaderRow = true };
                for (var index = 0; index < heights.Length; index++)
                {
                    var row = table.Rows[index]; row.HeightPt = heights[index]; row.HeightRule = TableRowHeightRule.Exact;
                    row.IsRepeatingHeader = index == 0; row.Cells[0].Paragraphs.Clear();
                    if (scenario == "merge-repeat" && index == 1) row.Cells[0].Paragraphs.Add(new Paragraph());
                    else row.Cells[0].Paragraphs.Add(Text($"ROW{index}", $"ROW{index}", keep: scenario == "later-capacity" && index == 0));
                }
                if (scenario == "merge-repeat")
                {
                    table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
                    table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
                }
                else
                {
                    document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
                    document.FinalSectionHeadersFooters.FirstHeader = HeaderFooter.FromOrderedBlocks([Text("FIRST", "FIRST", 20)]);
                    document.FinalSectionHeadersFooters.EvenHeader = HeaderFooter.FromOrderedBlocks([Text("EVEN", "EVEN", 20)]);
                    document.FinalSectionHeadersFooters.Header = HeaderFooter.FromOrderedBlocks([Text("ODD", "ODD", 110)]);
                }
                document.Blocks.Add(table);
            }
            HeaderFooter.ValidateOrderedDocumentOwnership(document);
            var source = Snapshot(document); var blocks = document.Blocks.ToArray(); var headingRun = heading.Runs.Single();
            using var owner = new OpenDocumentEditingSession(document); var state = owner.GetCommittedState(); var changed = 0;
            owner.Changed += () => changed++;
            var receipts = new List<DocumentCommittedTransition>();
            using var observer = owner.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout }; view.AttachDocument(owner);
            view.Measure(new Size(900, 12000)); view.Arrange(new Rect(0, 0, 900, 12000));
            try
            {
                var actual = Capture(view, document, tags);
                actual["FILL"].Should().ContainSingle().Which.Should().Be(0);
                actual["HEADING"].Should().ContainSingle().Which.Should().Be(0,
                    "these profiles explicitly require the conservative legacy path, not a partial measured certificate");
                switch (scenario)
                {
                    case "later-capacity":
                        // First and even-page headers fit the60pt margin; default odd header ends
                        // at120pt. Later body capacity is120pt, below the130pt repeated-header+row.
                        (300d - 60 - Math.Max(60, 10 + 20)).Should().Be(180);
                        (300d - 60 - Math.Max(60, 10 + 110)).Should().Be(120);
                        (30d + 100).Should().BeGreaterThan(120).And.BeLessThan(180);
                        actual["FIRST"].Should().Contain(0); actual["EVEN"].Should().Contain(1);
                        actual["ODD"].Should().Contain(2, "the smaller later header must actually be painted");
                        // This control does not claim that the legacy scheduler's oversized
                        // repeated fragment is Word-correct; it tests whole-probe fallback only.
                        break;
                    case "merge-repeat":
                        table!.Rows[0].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
                        table.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
                        actual["ROW0"].Should().ContainSingle(
                            "the existing vertical-merge path suppresses synthetic repeated header copies");
                        break;
                    case "unknown-terminal":
                        document.Blocks.OfType<Paragraph>().Last().Runs.Should().Contain(run => run.Shape != null);
                        actual["LONG"].Should().HaveCount(5).And.OnlyContain(page => page == 1,
                            "the unhandled inline-object terminal must leave the established current-paragraph keep fallback intact");
                        break;
                    case "continuous-section":
                        longParagraph!.SectionBreak!.BreakKind.Should().Be(SectionBreakKind.Continuous);
                        actual["LONG"].Should().HaveCount(5).And.OnlyContain(page => page == 1,
                            "a continuous context change must not be reinterpreted as cancelling the outgoing keep edge");
                        actual["TAIL"].Should().ContainSingle().Which.Should().Be(1);
                        break;
                }
            }
            finally
            {
                Snapshot(document).Should().Be(source); document.Blocks.Should().Equal(blocks);
                heading.Runs.Should().ContainSingle().Which.Should().BeSameAs(headingRun);
                owner.GetCommittedState().Should().Be(state); changed.Should().Be(0); receipts.Should().BeEmpty();
                view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            }
        }, CancellationToken.None);

    private sealed record Glyph(string Text, Point Baseline, Color Color, string FontHash);
    private static Dictionary<string, int[]> Capture(DocumentView view, TextDocument document,
        IReadOnlyDictionary<string, (Color Color, string Text)> tags)
    {
        var known = tags.Values.Select(value => value.Color).ToHashSet();
        var glyphs = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance); var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } run || node.Foreground is not ISolidColorBrush brush || !known.Contains(brush.Color)) return;
            run.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) glyphs[node] = new(run.Characters.Span.ToString(), run.BaselineOrigin, brush.Color,
                Convert.ToHexStringLower(SHA256.HashData(stream!)));
        }))
        { using var context = drawing.Open(); view.Render(context); }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var papers = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Where(rect => Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < .02
                && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < .02).OrderBy(rect => rect.Top).ToArray();
        papers.Should().HaveCount(view.PageCount).And.NotBeEmpty();
        var actual = nodes.Where(node => node.Drawing is GlyphRunDrawing glyph && glyphs.ContainsKey(glyph))
            .Select(node => glyphs[(GlyphRunDrawing)node.Drawing] with
                { Baseline = glyphs[(GlyphRunDrawing)node.Drawing].Baseline.Transform(node.Transform) }).ToArray();
        actual.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontHash ==
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)));
        var result = new Dictionary<string, int[]>();
        foreach (var tag in tags)
        {
            var parts = actual.Where(glyph => glyph.Color == tag.Value.Color).ToArray(); parts.Should().NotBeEmpty();
            var lines = parts.GroupBy(glyph => Math.Round(glyph.Baseline.Y, 3)).ToArray();
            var pages = lines.Select(line => Enumerable.Range(0, papers.Length)
                .Should().ContainSingle(page => papers[page].Contains(line.First().Baseline)).Which).ToArray();
            if (tag.Key is not ("FIRST" or "EVEN" or "ODD" or "ROW0"))
                string.Concat(parts.Select(glyph => glyph.Text)).Should().Be(tag.Value.Text);
            result.Add(tag.Key, pages);
        }
        return result;
    }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.Blocks, document.FinalSectionHeadersFooters, document.Styles, document.DefaultRun,
            document.DefaultParagraph, document.Page, document.Properties, document.TrackRevisions },
        new JsonSerializerOptions { IncludeFields = true });
}
