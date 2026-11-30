using System.Collections;
using System.Reflection;
using Avalonia;
using Free.Shared.Pdf;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class BodyParagraphCadenceTests
{
    [Theory]
    [InlineData(11, false, 1)]
    [InlineData(11, false, 2)]
    [InlineData(11, true, 1)]
    [InlineData(11, true, 2)]
    [InlineData(14, false, 1)]
    [InlineData(14, false, 2)]
    [InlineData(14, true, 1)]
    [InlineData(14, true, 2)]
    public async Task EmptyParagraph_UsesItsResolvedStyleOrMarkStrutWithoutAddingModelText(int size, bool authoredMark, int count)
    {
        (await HeadlessUiThread.Run(() =>
        {
            double Distance(bool empty)
            {
                var document = Document();
                document.Styles["Spacer"] = new DocumentStyle
                {
                    Id = "Spacer", Name = "Spacer", BasedOnStyleId = "Normal",
                    Run = new RunFormatting { FontFamily = "Calibri", FontSizePt = size },
                };
                document.Blocks.Add(new Paragraph("First"));
                var middle = new List<Paragraph>();
                for (var index = 0; index < count; index++)
                {
                    var paragraph = new Paragraph { StyleId = authoredMark ? "Normal" : "Spacer" };
                    if (empty && authoredMark) paragraph.MarkFormatting = new RunFormatting { FontSizePt = size };
                    if (!empty) paragraph.Runs.Add(new Run("Ag", new RunFormatting { FontSizePt = size }));
                    paragraph.BookmarkNames.Add("spacer" + index);
                    document.Blocks.Add(paragraph); middle.Add(paragraph);
                }
                document.Blocks.Add(new Paragraph("Last"));
                var pdf = Layout(document).BuildPdfContent();
                foreach (var paragraph in middle)
                {
                    paragraph.Runs.Count.Should().Be(empty ? 0 : 1, "measurement must not materialize a fake strut run");
                    paragraph.BookmarkNames.Should().HaveCount(1);
                    (paragraph.MarkFormatting?.FontSizePt).Should().Be(empty && authoredMark ? size : null);
                }
                return Text(pdf, "First").Y - Text(pdf, "Last").Y;
            }
            Distance(true).Should().BeApproximately(Distance(false), 0.001,
                "the empty paragraph mark and matching ordinary text use the same existing resolved font metrics");
        })).Should().BeTrue();
    }

    [Theory]
    [InlineData(LineSpacingRule.Exact)]
    [InlineData(LineSpacingRule.AtLeast)]
    public async Task EmptyParagraph_ExplicitFixedOrMinimumLineHeightRemainsAuthoritative(LineSpacingRule rule)
    {
        (await HeadlessUiThread.Run(() =>
        {
            double Distance(bool empty)
            {
                var document = Document();
                document.Blocks.Add(new Paragraph("First"));
                var middle = new Paragraph { Formatting = new ParagraphFormatting
                {
                    LineRule = rule, LineHeightPt = 20, LineSpacingIsSet = true,
                } };
                if (!empty) middle.Runs.Add(new Run("Ag"));
                document.Blocks.Add(middle); document.Blocks.Add(new Paragraph("Last"));
                var pdf = Layout(document).BuildPdfContent();
                middle.Formatting.LineHeightPt.Should().Be(20);
                middle.Formatting.LineRule.Should().Be(rule);
                return Text(pdf, "First").Y - Text(pdf, "Last").Y;
            }
            Distance(true).Should().BeApproximately(Distance(false), 0.001);
        })).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryParagraphSpacing_UsesOneMaximumGapInScalarAndShapedPaths(bool shaped)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var first = shaped ? "Fi\u0301rst" : "First";
            var second = shaped ? "Se\u0301cond" : "Second";
            double Distance(double before)
            {
                var document = Document();
                var previous = new Paragraph(first);
                document.Blocks.Add(previous);
                document.Blocks.Add(new Paragraph(second)
                {
                    Formatting = new ParagraphFormatting { SpaceBeforePt = before, SpaceBeforeIsSet = true },
                });
                var view = Layout(document);
                view.BodyUsesShapedLiteralText(previous).Should().Be(shaped);
                var pdf = view.BuildPdfContent();
                return Text(pdf, first).Y - Text(pdf, second).Y;
            }
            (Distance(24) - Distance(0)).Should().BeApproximately(14, 0.001,
                "the existing10pt after-space already satisfies10pt of the next24pt request");
        })).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminalPageBreak_WithoutSplitFlag_DoesNotMoveNextParagraphBelowBodyOrigin(bool textBeforeBreak)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            document.Blocks.Add(new Paragraph("First"));
            document.Blocks.Add(BreakParagraph(textBeforeBreak));
            document.Blocks.Add(new Paragraph("Second"));
            var view = Layout(document);
            var pdf = view.BuildPdfContent();
            pdf.Pages.Should().HaveCount(2);
            Text(pdf, "Second").Y.Should().BeApproximately(Text(pdf, "First").Y, 0.001,
                "a terminal page break finishes its paragraph on the old page unless splitPgBreakAndParaMark is enabled");
        })).Should().BeTrue("this test must exercise the real headless layout backend");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminalPageBreak_WithSplitFlag_RetainsNewPageParagraphLine(bool textBeforeBreak)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            document.CompatibilityFlags.Add("splitPgBreakAndParaMark");
            document.Blocks.Add(new Paragraph("First"));
            document.Blocks.Add(BreakParagraph(textBeforeBreak));
            document.Blocks.Add(new Paragraph("Second"));
            var view = Layout(document);
            var pdf = view.BuildPdfContent();
            pdf.Pages.Should().HaveCount(2);
            Text(pdf, "First").Y.Should().BeGreaterThan(Text(pdf, "Second").Y + 10,
                "the explicit compatibility flag puts the paragraph mark and its line on the new page");
        })).Should().BeTrue();
    }

    [Fact]
    public async Task PageBreak_WithFollowingTextInSameParagraph_LaysOutTheFollowingLine()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            document.Blocks.Add(new Paragraph { Runs = { new Run("First"), Run.PageBreak(), new Run("Second") } });
            var view = Layout(document);
            var pdf = view.BuildPdfContent();
            pdf.Pages.Should().HaveCount(2);
            Text(pdf, "Second").Y.Should().BeApproximately(Text(pdf, "First").Y, 0.001);
            view.MoveCaretToBlockForTest(0, "First".Length);
            view.CaretPageIndex.Should().Be(1);
            document.Blocks.OfType<Paragraph>().Single().Runs.Select(run => run.IsPageBreak).Should().Equal(false, true, false);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task TerminalPageBreak_ParagraphMarkStaysBeforeBreak_WhileSourceCaretStaysAfterIt()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            document.Blocks.Add(new Paragraph("First"));
            document.Blocks.Add(BreakParagraph(false));
            document.Blocks.Add(new Paragraph("Second"));
            var view = Layout(document);
            var firstY = view.GetPlacedForBlock(0).First().Y;
            var secondY = view.GetPlacedForBlock(2).First().Y;
            var sentinels = ((IEnumerable)typeof(DocumentView).GetField("_placed", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(view)!).Cast<object>().Where(item => Read<int>(item, "Block") == 1 && Read<bool>(item, "Sentinel")).ToArray();
            sentinels.Should().Contain(item => Read<double>(item, "Y") < secondY - 100,
                "the paragraph-end mark belongs to the old page, independently of its post-break source caret");
            sentinels.Count(item => Read<int>(item, "FlowBreakBodyPageIndex") < 0).Should().Be(1);
            view.MoveCaretToBlockForTest(1, 0);
            view.CaretPageIndex.Should().Be(1);
            view.CaretTop.Should().BeApproximately(secondY, 0.001);
            view.CaretTop.Should().BeGreaterThan(firstY + 100);
            var before = Text(view.BuildPdfContent(), "Second").Y;
            view.ShowParagraphMarks = true;
            view.Measure(new Size(900, 5000));
            Text(view.BuildPdfContent(), "Second").Y.Should().Be(before);
        })).Should().BeTrue();
    }

    private static T Read<T>(object value, string property) => (T)value.GetType().GetProperty(property)!.GetValue(value)!;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LastDocumentTerminalBreaks_PreserveIntentionalPagesAndFinalCaret(int breaks)
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            var paragraph = new Paragraph("First");
            for (var index = 0; index < breaks; index++) paragraph.Runs.Add(Run.PageBreak());
            document.Blocks.Add(paragraph);
            var view = Layout(document);
            view.PageCount.Should().Be(breaks + 1, "an explicit final break still creates its target page");
            view.MoveCaretToBlockForTest(0, "First".Length);
            view.CaretPageIndex.Should().Be(breaks);
            var sentinels = Sentinels(view, 0);
            var mark = sentinels.Should().ContainSingle(item => Read<int>(item, "FlowBreakBodyPageIndex") < 0).Which;
            Read<double>(mark, "Y").Should().BeLessThan(view.CaretTop - 100,
                "the terminal paragraph end belongs to the preceding page");
            sentinels.Should().Contain(item => Read<int>(item, "FlowBreakBodyPageIndex") == breaks);
            paragraph.PlainText.Should().Be("First");
            paragraph.Runs.Count(run => run.IsPageBreak).Should().Be(breaks);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task NearCapacity_TerminalMarkFitsBeforeBreak_WithoutCarryingAfterSpaceToAnotherPage()
    {
        (await HeadlessUiThread.Run(() =>
        {
            var document = Document();
            // Authored47pt body: first20pt line +10pt after leaves17pt, enough for
            // the break paragraph's line but not another10pt of after spacing.
            document.Page.HeightPt = 191;
            document.Blocks.Add(new Paragraph("First")
            {
                Formatting = new ParagraphFormatting { LineRule = LineSpacingRule.Exact, LineHeightPt = 20, LineSpacingIsSet = true },
            });
            document.Blocks.Add(BreakParagraph(false));
            document.Blocks.Add(new Paragraph("Second"));
            var view = Layout(document);
            view.PageCount.Should().Be(2);
            var secondY = view.GetPlacedForBlock(2).First().Y;
            Sentinels(view, 1).Should().Contain(item => Read<double>(item, "Y") < secondY - 100);
            view.MoveCaretToBlockForTest(1, 0);
            view.CaretPageIndex.Should().Be(1);
            view.CaretTop.Should().BeApproximately(secondY, 0.001);
        })).Should().BeTrue();
    }

    [Fact]
    public async Task IntentionalEmptyParagraphAfterBreak_KeepsItsOwnLine()
    {
        (await HeadlessUiThread.Run(() =>
        {
            double SecondY(bool blank)
            {
                var document = Document();
                document.Blocks.Add(new Paragraph("First"));
                document.Blocks.Add(BreakParagraph(false));
                if (blank) document.Blocks.Add(new Paragraph());
                document.Blocks.Add(new Paragraph("Second"));
                return Text(Layout(document).BuildPdfContent(), "Second").Y;
            }
            SecondY(false).Should().BeGreaterThan(SecondY(true) + 10);
        })).Should().BeTrue();
    }

    private static object[] Sentinels(DocumentView view, int block) =>
        ((IEnumerable)typeof(DocumentView).GetField("_placed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(view)!).Cast<object>().Where(item => Read<int>(item, "Block") == block && Read<bool>(item, "Sentinel")).ToArray();

    private static TextDocument Document()
    {
        var document = new TextDocument
        {
            DefaultRun = new RunFormatting { FontFamily = "Calibri", FontSizePt = 11 },
            DefaultParagraph = new ParagraphFormatting
            {
                LineSpacing = 1.15, LineSpacingIsSet = true,
                SpaceAfterPt = 10, SpaceAfterIsSet = true,
            },
        };
        document.Styles["Normal"] = new DocumentStyle
        {
            Id = "Normal", Name = "Normal", IsDefault = true,
            Paragraph = document.DefaultParagraph,
            Run = document.DefaultRun,
        };
        return document;
    }

    private static Paragraph BreakParagraph(bool withText)
    {
        var paragraph = new Paragraph();
        if (withText) paragraph.Runs.Add(new Run("Before"));
        paragraph.Runs.Add(Run.PageBreak());
        return paragraph;
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 5000));
        return view;
    }

    private static PdfText Text(PdfContentDocument pdf, string value) =>
        pdf.Pages.SelectMany(page => page.Ops).OfType<PdfText>().Should().ContainSingle(text => text.Text == value).Which;
}
