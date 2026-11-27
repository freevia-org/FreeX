using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterCaseTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11, LanguageTag = "en-GB", ColorHex = "#7632A4" };
    public static IEnumerable<object[]> Modes()
    { foreach (var mode in new[] { "literal", "control", "table" }) foreach (var footer in new[] { false, true }) foreach (var small in new[] { false, true }) yield return [mode, footer, small]; }
    [Theory, MemberData(nameof(Modes))]
    public Task VisualCasePreservesSourceSelectionFormattingAndUndo(string mode, bool footer, bool small) => Session.Dispatch(() =>
    {
        var format = Format with { SmallCaps = small, AllCaps = !small, Bold = !small };
        var run = new Run("aA 0()", format) { Control = mode == "control" ? new ContentControl(ContentControlKind.PlainText, Tag: "case") : null };
        var paragraph = new Paragraph { Runs = { run } }; var document = Document(); var story = new HeaderFooter(); story.Paragraphs.Add(paragraph);
        if (mode == "table") { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); story.Table = table; }
        if (footer) document.Footer = story; else document.Header = story;
        var view = View(document); var text = Text(view);
        string.Concat(text.Select(t => t.Text)).Should().Be("AA 0()");
        if (small) { text.Should().Contain(t => t.FontSize == 9); text.Should().Contain(t => t.FontSize == 11); text.Select(t => t.Y).Distinct().Should().ContainSingle(); }
        view.PlaceCaretInHeaderFooter(footer, 0, 0);
        view.RaiseKeyDownForContextMenuTests(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift });
        view.SelectedText.Should().Be("a"); paragraph.Runs.Single().Should().BeSameAs(run); run.Formatting.Should().Be(format);
        view.PlaceCaretInHeaderFooter(footer, 0, 6); view.InsertText("z"); paragraph.PlainText.Should().Be("aA 0()z");
        paragraph.Runs.Should().OnlyContain(r => r.Formatting.FontSizePt == 11);
        view.Undo(); paragraph.PlainText.Should().Be("aA 0()");
        string.Concat(Text(view).Select(t => t.Text)).Should().Be("AA 0()");
    }, CancellationToken.None);

    [Fact]
    public Task AllSixSlotsUseTheSameProjectionAndKeepTheirOriginalParagraphs() => Session.Dispatch(() =>
    {
        var document = Document(); document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
        document.Blocks.Clear(); document.Blocks.Add(new Paragraph("one"));
        document.Blocks.Add(new Paragraph("two") { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
        document.Blocks.Add(new Paragraph("three") { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
        var stories = Enumerable.Range(0, 6).Select(i => new HeaderFooter { Paragraphs = { new Paragraph { Runs = { new Run("slot" + i, Format with { AllCaps = true }) } } } }).ToArray();
        var hf = document.FinalSectionHeadersFooters;
        hf.Header = stories[0]; hf.Footer = stories[1]; hf.FirstHeader = stories[2]; hf.FirstFooter = stories[3]; hf.EvenHeader = stories[4]; hf.EvenFooter = stories[5];
        var view = View(document); var texts = Text(view).Select(t => t.Text).ToArray();
        foreach (var i in Enumerable.Range(0, 6)) { texts.Should().Contain("SLOT" + i); stories[i].Paragraphs[0].PlainText.Should().Be("slot" + i); }
    }, CancellationToken.None);

    [Fact]
    public Task DirectOffPreservesSourceUnderInheritedCaps() => Session.Dispatch(() =>
    {
        var d = Document(); d.DefaultRun = Format with { AllCaps = true };
        var p = new Paragraph { Runs = { new Run("mixed", Format with { ExplicitlyOff = RunToggleOverrides.AllCaps }) } };
        d.Header = new HeaderFooter(); d.Header.Paragraphs.Add(p);
        string.Concat(Text(View(d)).Select(t => t.Text)).Should().Be("mixed"); p.PlainText.Should().Be("mixed");
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public Task DistinctProjectedControlsRetainContainmentAndPickerMetadata(bool table, bool footer) => Session.Dispatch(() =>
    {
        var first = new ContentControl(ContentControlKind.PlainText, Tag: "first"); var second = new ContentControl(ContentControlKind.DatePicker, Tag: "second");
        var format = Format with { AllCaps = true };
        var paragraph = new Paragraph { Runs = { new Run("aa", format) { Control = first }, new Run(" ", format), new Run("bb", format) { Control = second } } };
        var d = Document(); var story = new HeaderFooter(); story.Paragraphs.Add(paragraph);
        if (table) { var t = Table.Create(1, 1); t.Rows[0].Cells[0].Paragraphs.Clear(); t.Rows[0].Cells[0].Paragraphs.Add(paragraph); story.Table = t; }
        if (footer) d.Footer = story; else d.Header = story; var v = View(d);
        var rects = new[] { 0, 2, 3, 5 }.Select(offset => { v.PlaceCaretInHeaderFooter(footer, 0, offset); return v.HfCaretRectForTest!.Value; }).ToArray();
        object? At(double x) => typeof(DocumentView).GetMethod("ContentControlAtPoint", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(v, [new Point(x, rects[0].Y + rects[0].Height / 2)]);
        At((rects[0].X + rects[1].X) / 2).Should().BeSameAs(first);
        At((rects[2].X + rects[3].X) / 2).Should().BeSameAs(second);
        At((rects[1].X + rects[2].X) / 2).Should().BeNull(); At(rects[3].X + 20).Should().BeNull();
    }, CancellationToken.None);

    [Fact]
    public Task EmptyFieldCacheDoesNotInventVisualSourceEndpoints() => Session.Dispatch(() =>
    {
        var format = Format with { AllCaps = true }; var field = Run.PageNumberField(format); field.Text = string.Empty;
        var paragraph = new Paragraph { Runs = { new Run("left", format), field, new Run("right", format) } };
        var d = Document(); d.Header = new HeaderFooter(); d.Header.Paragraphs.Add(paragraph);
        string.Concat(Text(View(d)).Select(t => t.Text)).Should().Be("left1right");
        paragraph.PlainText.Should().Be("leftright"); field.Text.Should().BeEmpty();
    }, CancellationToken.None);

    [Fact]
    public Task NonFirstSectionUsesItsOwnCaseProjectionWithoutChangingStoryIdentity() => Session.Dispatch(() =>
    {
        var d = Document(); d.Blocks.Clear();
        HeaderFooter Story(string text) => new() { Paragraphs = { new Paragraph { Runs = { new Run(text, Format with { AllCaps = true }) } } } };
        var first = Story("first section"); var second = Story("second first header"); var final = Story("final section");
        d.Blocks.Add(new Paragraph("section one") { SectionBreak = new Section(new PageSettings(), SectionBreakKind.NextPage) { HeadersFooters = new SectionHeadersFooters { Header = first } } });
        for (var i = 0; i < 40; i++) d.Blocks.Add(new Paragraph("body line " + i));
        d.Blocks.Add(new Paragraph("section two") { SectionBreak = new Section(new PageSettings { DifferentFirstPage = true }, SectionBreakKind.NextPage) { HeadersFooters = new SectionHeadersFooters { FirstHeader = second, Header = Story("second default") } } });
        for (var i = 0; i < 5; i++) d.Blocks.Add(new Paragraph("tail line " + i));
        d.FinalSectionHeadersFooters.Header = final;
        var source = second.Paragraphs[0]; var run = source.Runs[0];
        var texts = Text(View(d)).Select(t => t.Text).ToArray(); texts.Should().Contain("SECOND FIRST HEADER");
        second.Paragraphs[0].Should().BeSameAs(source); source.Runs[0].Should().BeSameAs(run); run.Text.Should().Be("second first header");
        first.PlainText.Should().Be("first section"); final.PlainText.Should().Be("final section");
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public Task AlignedCellCaseHitKeepsItsOriginalParagraph(bool footer, bool centered) => Session.Dispatch(() =>
    {
        var format = Format with { AllCaps = true }; var first = new Paragraph { Runs = { new Run("i", format) }, Formatting = ParagraphFormatting.Default with { Alignment = centered ? FreeW.Core.Model.TextAlignment.Center : FreeW.Core.Model.TextAlignment.Right } };
        var second = new Paragraph { Runs = { new Run("next", format) } }; var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(first); table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(second);
        var story = new HeaderFooter { Table = table }; story.Paragraphs.Add(first); story.Paragraphs.Add(second); var d = Document(); if (footer) d.Footer = story; else d.Header = story;
        var view = View(d); view.PlaceCaretInHeaderFooter(footer, 0, 0); var start = view.HfCaretRectForTest!.Value; view.PlaceCaretInHeaderFooter(footer, 0, 1); var end = view.HfCaretRectForTest!.Value;
        view.HitTestHeaderFooterForTest(new Point((start.X + end.X) / 2, start.Y + start.Height / 2)).Should().BeTrue();
        view.HeaderFooterCaretInfo!.Value.ParaIdx.Should().Be(0);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task CaseControlCellHonorsAuthoredWrappingAndFullLineAdvance(bool wrap) => Session.Dispatch(() =>
    {
        var format = Format with { SmallCaps = true }; var control = new ContentControl(ContentControlKind.DatePicker, Tag: "wrap");
        var paragraph = new Paragraph { Runs = { new Run("alpha beta gamma delta epsilon", format) { Control = control } }, Formatting = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact, LineHeightPt = 20, SpaceAfterPt = 0 } };
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 66; table.DefaultCellMargins = new(4, 6, 4, 6); table.Rows[0].Cells[0].WrapText = wrap;
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); table.Rows[0].Cells[0].ShadingColorHex = "#DDEEFF";
        var story = new HeaderFooter { Table = table }; story.Paragraphs.Add(paragraph); var d = Document(); d.Header = story; var v = View(d);
        var lines = Text(v).Select(t => t.Y).Distinct().ToArray(); if (wrap) lines.Length.Should().BeGreaterThan(1); else lines.Should().ContainSingle();
        var fill = Flatten(v.BuildPdfContent().Pages.SelectMany(p => p.Ops)).OfType<PdfFillRect>().Single(f => f.Color == new PdfColor(221, 238, 255));
        fill.Height.Should().BeApproximately(lines.Length * 20 + 8, .01);
        if (wrap) { v.PlaceCaretInHeaderFooter(false, 0, paragraph.PlainText.Length); var caret = v.HfCaretRectForTest!.Value; v.HitTestHeaderFooterForTest(new Point(caret.X - .01, caret.Y + caret.Height / 2)).Should().BeTrue(); v.HeaderFooterCaretInfo!.Value.Offset.Should().Be(paragraph.PlainText.Length); }
        paragraph.Runs[0].Control.Should().BeSameAs(control);
    }, CancellationToken.None);

    private static TextDocument Document() { var d = TextDocument.CreateEmpty(); d.DefaultRun = Format; d.Page.WidthPt = 360; d.Page.HeightPt = 480; d.Page.MarginTopPt = d.Page.MarginBottomPt = d.Page.MarginLeftPt = d.Page.MarginRightPt = 36; d.Page.HeaderDistancePt = d.Page.FooterDistancePt = 18; return d; }
    private static DocumentView View(TextDocument d) { var v = new DocumentView(); v.LoadDocument(d); v.Measure(new Size(1000, 2000)); v.Arrange(new Rect(0, 0, 1000, 2000)); return v; }
    private static PdfText[] Text(DocumentView v) => Flatten(v.BuildPdfContent().Pages.SelectMany(p => p.Ops)).OfType<PdfText>().Where(t => t.Color == new PdfColor(118, 50, 164)).ToArray();
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops) { foreach (var op in ops) if (op is PdfClipGroup c) { foreach (var t in Flatten(c.Ops)) yield return t; } else if (op is PdfOpacityGroup o) { foreach (var t in Flatten(o.Ops)) yield return t; } else yield return op; }
}
