using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewFloatingFooterFlowTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double Scale = 4d / 3;
    private static readonly RunFormatting Font = RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 11 };
    private static readonly ParagraphFormatting Format = ParagraphFormatting.Default with
    { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
        LineRule = LineSpacingRule.Exact, LineHeightPt = 14, LineSpacingIsSet = true };

    [Theory]
    [InlineData(0)] [InlineData(12)] [InlineData(-6)]
    public Task TextAnchorUsesAuthoredYWithoutAdvancingInlineFooter(double offset) => Run(() =>
    {
        var (document, story, table, anchor, _) = Document(offset);
        var payload = table.FloatingPosition; var roots = story.OrderedBlocks!.ToArray();
        var view = View(document);
        var text = view.HeaderFooterItemsFull.Single(item => item.Text == "Floating");
        var regular = view.HeaderFooterItemsFull.Single(item => item.Text == "Anchor");
        (text.Y - regular.Y).Should().BeApproximately(offset * Scale, .001);
        table.FloatingPosition = payload! with { VerticalOffsetPt = offset + 9 };
        Relayout(view);
        (view.HeaderFooterItemsFull.Single(item => item.Text == "Floating").Y - text.Y).Should().BeApproximately(9 * Scale, .001);
        view.HeaderFooterItemsFull.Single(item => item.Text == "Anchor").Y.Should().BeApproximately(regular.Y, .001);
        story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Contain(anchor);
        document.Footer.Should().BeSameAs(story);
    });

    [Fact]
    public Task FloatingTableHeightDoesNotReserveInlineFooterCapacity() => Run(() =>
    {
        var floating = Document(18, leading: true); var inline = Document(null, leading: true);
        var f = View(floating.Document); var i = View(inline.Document);
        var beforeF = f.HeaderFooterItemsFull.Single(item => item.Text == "Leading");
        var beforeI = i.HeaderFooterItemsFull.Single(item => item.Text == "Leading");
        (beforeF.Y - beforeI.Y).Should().BeApproximately(24 * Scale, .001);
        f.HeaderFooterItemsFull.Single(item => item.Text == "Anchor").Y.Should()
            .BeApproximately(i.HeaderFooterItemsFull.Single(item => item.Text == "Anchor").Y, .001);
        f.PageCount.Should().Be(i.PageCount);
    });

    [Fact]
    public Task AuthoredRunlessRootIsTheAnchorAndCaretHitsKeepOriginalOwners() => Run(() =>
    {
        var (document, _, table, anchor, _) = Document(48);
        var blank = Paragraph(null); var story = HeaderFooter.FromOrderedBlocks([table, blank, anchor]);
        document.Footer = story; var view = View(document);
        view.PlaceCaretInHeaderFooter(true, story.Paragraphs.IndexOf(blank), 0);
        var blankCaret = view.HfCaretRectForTest!.Value;
        var text = view.HeaderFooterItemsFull.Single(item => item.Text == "Floating");
        text.Y.Should().BeApproximately(blankCaret.Y + 48 * Scale, .001);
        foreach (var paragraph in new[] { table.Rows[0].Cells[0].Paragraphs[0], anchor })
        {
            var index = story.Paragraphs.IndexOf(paragraph);
            view.PlaceCaretInHeaderFooter(true, index, 1);
            var caret = view.HfCaretRectForTest!.Value;
            view.HitTestHeaderFooterForTest(new Point(caret.X + .001, caret.Y + caret.Height / 2)).Should().BeTrue();
            view.HeaderFooterCaretInfo!.Value.ParaIdx.Should().Be(index);
            view.HeaderFooterCaretInfo!.Value.Offset.Should().Be(1);
        }
        story.OrderedBlocks.Should().Equal(table, blank, anchor);
    });

    [Theory]
    [InlineData("page", "PositionGeometryUnsupported")]
    [InlineData("horizontal", "PositionGeometryUnsupported")]
    [InlineData("implicit-y", "PositionGeometryUnsupported")]
    [InlineData("nonfinite-y", "PositionGeometryUnsupported")]
    [InlineData("vertical-alignment", "PositionGeometryUnsupported")]
    [InlineData("wrap", "PositionGeometryUnsupported")]
    [InlineData("frame", "FrameRootUnsupported")]
    [InlineData("missing", "MissingRegularAnchor")]
    [InlineData("multiple", "MultipleFloatingRootsUnsupported")]
    [InlineData("nested", "NestedFloatingTableUnsupported")]
    public Task UnsupportedGeometryRetainsWholeInlineStoryWithExplicitStatus(string kind, string status) => Run(() =>
    {
        var fallback = Unsupported(true); var original = Unsupported(false);
        var f = View(fallback); var i = View(original);
        f.HeaderFooterItemsFull.Should().Equal(i.HeaderFooterItemsFull);
        var states = (System.Collections.IDictionary)typeof(DocumentView).GetField("_footerFloatingFlowStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f)!;
        states.Values.Cast<object>().Select(value => value.ToString()).Should().ContainSingle().Which.Should().Be(status);

        TextDocument Unsupported(bool position)
        {
            var (document, _, table, anchor, lead) = Document(18, leading: true);
            var payload = table.FloatingPosition!;
            table.FloatingPosition = kind switch
            {
                "page" => payload with { VerticalAnchor = TableVerticalAnchor.Page },
                "horizontal" => payload with { HorizontalAnchor = TableHorizontalAnchor.Text },
                "implicit-y" => payload with { VerticalOffsetPt = null },
                "nonfinite-y" => payload with { VerticalOffsetPt = double.NaN },
                "vertical-alignment" => payload with { VerticalAlignment = TableVerticalPositionAlignment.Center },
                "wrap" => payload with { TopFromTextPt = 4 },
                _ => payload,
            };
            var roots = new List<Block> { lead!, table, anchor };
            if (kind == "frame") anchor.Frame = new ParagraphFrame { Signature = "vAnchor=text" };
            if (kind == "missing") roots.Remove(anchor);
            if (kind is "multiple" or "nested")
            {
                var second = Table.Create(1, 1); second.FloatingPosition = payload;
                if (kind == "multiple") roots.Insert(2, second);
                else
                {
                    table.Rows[0].Cells[0].NestedTables.Add(second);
                    table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
                }
                if (!position) second.FloatingPosition = null;
            }
            if (!position) table.FloatingPosition = null;
            document.Footer = HeaderFooter.FromOrderedBlocks(roots);
            return document;
        }
    });

    private static (TextDocument Document, HeaderFooter Story, Table Table, Paragraph Anchor, Paragraph? Leading) Document(double? offset, bool leading = false)
    {
        var table = Table.Create(1, 1); table.DefaultCellMargins = new(0, 0, 0, 0);
        table.Rows[0].HeightPt = 24; table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(Paragraph("Floating"));
        if (offset is { } y) table.FloatingPosition = new(VerticalAnchor: TableVerticalAnchor.Text, VerticalOffsetPt: y);
        var anchor = Paragraph("Anchor"); anchor.Formatting = Format with { SpaceBeforePt = 6, SpaceAfterPt = 10 };
        var lead = leading ? Paragraph("Leading") : null;
        var story = HeaderFooter.FromOrderedBlocks(lead is null ? [table, anchor] : [lead, table, anchor]);
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Font;
        document.Page.WidthPt = 360; document.Page.HeightPt = 480;
        document.Page.MarginTopPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        document.Page.MarginBottomPt = 120; document.Page.FooterDistancePt = 72; document.Footer = story;
        return (document, story, table, anchor, lead);
    }
    private static Paragraph Paragraph(string? text)
    {
        var p = new Paragraph { Formatting = Format, MarkFormatting = Font };
        if (text is not null) p.Runs.Add(new Run(text, Font)); return p;
    }
    private static DocumentView View(TextDocument document)
    { var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(1000, 1400)); view.Arrange(new Rect(0, 0, 1000, 1400)); return view; }
    private static void Relayout(DocumentView view) => typeof(DocumentView).GetMethod("Relayout", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [1000d]);
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
