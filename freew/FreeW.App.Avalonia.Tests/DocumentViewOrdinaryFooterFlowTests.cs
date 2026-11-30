using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewOrdinaryFooterFlowTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private static readonly RunFormatting Font = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
    private const double Scale = 4d / 3;

    [Theory]
    [InlineData(false, 1)] [InlineData(false, 2)] [InlineData(true, 1)] [InlineData(true, 2)]
    public Task AuthoredFooterFlowEndsAtItsDistanceAndKeepsParagraphSpacing(bool canonical, int count) => Session.Dispatch(() =>
    {
        var formatting = ParagraphFormatting.Default with { SpaceBeforePt = 6, SpaceBeforeIsSet = true,
            SpaceAfterPt = 10, SpaceAfterIsSet = true, LineSpacing = 1.15, LineSpacingIsSet = true };
        var paragraphs = Enumerable.Range(0, count).Select(index => new Paragraph
            { Formatting = formatting, Runs = { new Run($"Footer control {index}", Font) } }).ToArray();
        HeaderFooter story;
        if (canonical) story = HeaderFooter.FromOrderedBlocks(paragraphs);
        else { story = new HeaderFooter(); story.Paragraphs.AddRange(paragraphs); }
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Font;
        document.Page.WidthPt = 360; document.Page.HeightPt = 480;
        document.Page.MarginTopPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        document.Page.MarginBottomPt = 108; document.Page.FooterDistancePt = 24;
        document.Footer = story;
        var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(1000, 2000)); view.Arrange(new Rect(0, 0, 1000, 2000));
        var items = FooterItems(view);
        if (count == 2)
        {
            var first = items.First(item => (string)Field(item, "Text")! == "Footer control 0");
            var last = items.First(item => (string)Field(item, "Text")! == "Footer control 1");
            (Number(last, "Y") - Number(first, "Y") - Number(first, "LineHeight"))
                .Should().BeApproximately((formatting.SpaceAfterPt + formatting.SpaceBeforePt) * Scale, .001,
                    "the footer must retain the source after/before gap between its real root paragraphs");
        }
        AssertBottom();
        var body = BodySnapshot();
        view.PlaceCaretInHeaderFooter(true, count - 1, paragraphs[^1].PlainText.Length);
        var before = view.HfCaretRectForTest!.Value;
        document.Page.FooterDistancePt += 12;
        typeof(DocumentView).GetMethod("Relayout", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, [1000d]);
        var after = view.HfCaretRectForTest!.Value;
        after.Y.Should().BeApproximately(before.Y - 12 * Scale, .001);
        view.HitTestHeaderFooterForTest(new Point(after.X - .1, after.Y + after.Height / 2)).Should().BeTrue();
        view.HeaderFooterCaretInfo!.Value.Offset.Should().Be(paragraphs[^1].PlainText.Length);
        BodySnapshot().Should().Be(body, "footer distance does not alter this document's body capacity or glyph positions");
        AssertBottom();
        story.Paragraphs.Should().Equal(paragraphs);
        paragraphs.Should().OnlyContain(paragraph => ReferenceEquals(paragraph.Formatting, formatting));

        void AssertBottom()
        {
            var surface = (DocumentViewSurfacePlan)Field(view, "_surfacePlan")!;
            var nativeEnd = FooterItems(view).Max(item => Number(item, "Y") + Number(item, "LineHeight"));
            var edge = surface.PageTopDip(0) + document.Page.HeightPt * Scale - document.Page.FooterDistancePt * Scale;
            (nativeEnd + formatting.SpaceAfterPt * Scale).Should().BeApproximately(edge, .001,
                "the measured footer flow includes its source trailing spacing and no unexplained leading");
        }
        string BodySnapshot() => JsonSerializer.Serialize(((System.Collections.IEnumerable)Field(view, "_placed")!).Cast<object>()
            .Select(item => new { X = Number(item, "X"), Y = Number(item, "Y"), W = Number(item, "W"), H = Number(item, "LineHeight") }).ToArray());
    }, CancellationToken.None);

    private static object? Field(object value, string name) => value.GetType().GetField(name,
        BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(value)
        ?? value.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(value);
    private static double Number(object value, string name) => (double)Field(value, name)!;
    private static object[] FooterItems(DocumentView view) => ((System.Collections.IEnumerable)Field(view, "_headerFooterItems")!).Cast<object>()
        .Where(item => Field(item, "Slot")!.ToString() == "Footer").ToArray();
}
