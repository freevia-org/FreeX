using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBodyTableParagraphGeometryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double DipPerPoint = 4.0 / 3;

    [Theory]
    [InlineData(LineSpacingRule.Exact, 32)]
    [InlineData(LineSpacingRule.AtLeast, 32)]
    public Task ExplicitPointLineRuleControlsCellGlyphBandsAndRowPitch(LineSpacingRule rule, double heightPt) =>
        Session.Dispatch(() =>
        {
            var document = Document();
            var table = AddTable(document, 2);
            foreach (var row in table.Rows)
                row.Cells[0].Paragraphs[0].Formatting = Spacing() with
                {
                    LineRule = rule, LineHeightPt = heightPt, LineSpacingIsSet = true,
                };

            var view = Layout(document);
            var glyphs = view.GetPlacedForBlock(0).Where(g => g.Ch == 'X').ToArray();
            glyphs.Should().HaveCount(2);
            glyphs.Should().OnlyContain(g => Math.Abs(g.LineHeight - heightPt * DipPerPoint) < 0.001);
            (glyphs[1].Y - glyphs[0].Y).Should().BeApproximately(heightPt * DipPerPoint, 0.001);
            view.TableCellRects.Should().OnlyContain(c => Math.Abs(c.Rect.Height - heightPt * DipPerPoint) < 0.001);
        }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public Task ExplicitMultipleScalesCellLineAdvance(double multiple) => Session.Dispatch(() =>
    {
        static double Height(double value)
        {
            var document = Document();
            var table = AddTable(document, 1);
            table.Rows[0].Cells[0].Paragraphs[0].Formatting = Spacing() with
            {
                LineRule = LineSpacingRule.Multiple, LineSpacing = value, LineSpacingIsSet = true,
            };
            return Layout(document).GetPlacedForBlock(0).First(g => g.Ch == 'X').LineHeight;
        }

        var single = Height(1);
        single.Should().BeGreaterThan(0);
        Height(multiple).Should().BeApproximately(single * multiple, 0.001);
    }, CancellationToken.None);

    [Fact]
    public Task StyleLineRuleIsResolvedBeforeCellLayout() => Session.Dispatch(() =>
    {
        var document = Document();
        document.Styles["Cell"] = new DocumentStyle
        {
            Id = "Cell", Name = "Cell", Paragraph = Spacing() with
            {
                LineRule = LineSpacingRule.Exact, LineHeightPt = 36, LineSpacingIsSet = true,
            },
        };
        var table = AddTable(document, 1);
        table.Rows[0].Cells[0].Paragraphs[0].StyleId = "Cell";
        var effective = DocumentParagraphFormattingResolver.Resolve(document, table.Rows[0].Cells[0].Paragraphs[0]);
        effective.LineSpacingIsSet.Should().BeTrue();
        effective.LineHeightPt.Should().Be(36);
        Layout(document).GetPlacedForBlock(0).First(g => g.Ch == 'X').LineHeight
            .Should().BeApproximately(36 * DipPerPoint, 0.001);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EffectiveDirectOrStyleParagraphSpacingContributesToRowHeight(bool inherited) => Session.Dispatch(() =>
    {
        static double Height(bool inherited, double before, double after)
        {
            var document = Document();
            var table = AddTable(document, 1);
            var formatting = Spacing() with { SpaceBeforePt = before, SpaceAfterPt = after };
            if (inherited)
            {
                document.Styles["Cell"] = new DocumentStyle { Id = "Cell", Name = "Cell", Paragraph = formatting };
                table.Rows[0].Cells[0].Paragraphs[0].StyleId = "Cell";
                table.Rows[0].Cells[0].Paragraphs[0].Formatting = ParagraphFormatting.Default;
            }
            else
                table.Rows[0].Cells[0].Paragraphs[0].Formatting = formatting;
            return Layout(document).TableCellRects.Single().Rect.Height;
        }

        (Height(inherited, 5, 8) - Height(inherited, 0, 0)).Should().BeApproximately(13 * DipPerPoint, 0.001);
    }, CancellationToken.None);

    [Fact]
    public Task AtLeastBelowNaturalHeightRetainsTheNaturalCellBand() => Session.Dispatch(() =>
    {
        static double Height(LineSpacingRule rule)
        {
            var document = Document();
            var table = AddTable(document, 1);
            table.Rows[0].Cells[0].Paragraphs[0].Formatting = Spacing() with
            {
                LineRule = rule, LineHeightPt = 1, LineSpacing = 1, LineSpacingIsSet = true,
            };
            return Layout(document).GetPlacedForBlock(0).First(g => g.Ch == 'X').LineHeight;
        }

        Height(LineSpacingRule.AtLeast).Should().BeApproximately(Height(LineSpacingRule.Multiple), 0.001);
    }, CancellationToken.None);

    [Theory]
    [InlineData(LineSpacingRule.Exact)]
    [InlineData(LineSpacingRule.AtLeast)]
    public Task EmptyCellParagraphStillReservesItsAuthoredLineRule(LineSpacingRule rule) => Session.Dispatch(() =>
    {
        var document = Document();
        var table = AddTable(document, 1);
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        paragraph.Runs.Clear();
        paragraph.Formatting = Spacing() with
        {
            LineRule = rule, LineHeightPt = 32, LineSpacingIsSet = true,
        };
        var view = Layout(document);
        view.TableCellRects.Single().Rect.Height.Should().BeApproximately(32 * DipPerPoint, 0.001);
    }, CancellationToken.None);

    [Theory]
    [InlineData(8, 8)]
    [InlineData(24, 36)]
    public Task EachCellParagraphRetainsItsOwnExactBandAndAdvance(double firstPt, double secondPt) =>
        Session.Dispatch(() =>
        {
            var document = Document();
            var table = AddTable(document, 1);
            var cell = table.Rows[0].Cells[0];
            cell.Paragraphs.Clear();
            cell.Paragraphs.Add(new Paragraph("A")
            {
                Formatting = Spacing() with { LineRule = LineSpacingRule.Exact, LineHeightPt = firstPt },
            });
            cell.Paragraphs.Add(new Paragraph("B")
            {
                Formatting = Spacing() with { LineRule = LineSpacingRule.Exact, LineHeightPt = secondPt },
            });
            var view = Layout(document);
            var first = view.GetPlacedForBlock(0).Single(g => g.Ch == 'A');
            var second = view.GetPlacedForBlock(0).Single(g => g.Ch == 'B');
            first.LineHeight.Should().BeApproximately(firstPt * DipPerPoint, 0.001);
            second.LineHeight.Should().BeApproximately(secondPt * DipPerPoint, 0.001);
            (second.Y - first.Y).Should().BeApproximately(firstPt * DipPerPoint, 0.001);
            view.TableCellRects.Single().Rect.Height.Should().BeApproximately((firstPt + secondPt) * DipPerPoint, 0.001);
        }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public Task MixedRunMultipleUsesTheLargestNaturalRunOnTheLine(double multiple) => Session.Dispatch(() =>
    {
        static double Height(double multiple)
        {
            var document = Document();
            var table = AddTable(document, 1);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("A", RunFormatting.Default with { FontSizePt = 8 }));
            paragraph.Runs.Add(new Run("B", RunFormatting.Default with { FontSizePt = 24 }));
            paragraph.Formatting = Spacing() with
            {
                LineSpacing = multiple, LineSpacingIsSet = true,
            };
            var view = Layout(document);
            var glyphs = view.GetPlacedForBlock(0).Where(g => g.Ch is 'A' or 'B').ToArray();
            glyphs.Should().HaveCount(2);
            glyphs[0].LineHeight.Should().BeApproximately(glyphs[1].LineHeight, 0.001);
            return glyphs[0].LineHeight;
        }

        Height(multiple).Should().BeApproximately(Height(1) * multiple, 0.001);
    }, CancellationToken.None);

    private static ParagraphFormatting Spacing() => ParagraphFormatting.Default with
    {
        SpaceBeforePt = 0, SpaceBeforeIsSet = true,
        SpaceAfterPt = 0, SpaceAfterIsSet = true,
    };

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Arial", FontSizePt = 11 };
        return document;
    }

    private static Table AddTable(TextDocument document, int rows)
    {
        var table = Table.Create(rows, 1);
        table.ColumnWidthsPt.Add(120);
        table.DefaultCellMargins = new TableCellMargins(0, 0, 0, 0);
        foreach (var row in table.Rows)
            row.Cells[0].Paragraphs[0].Runs.Add(new Run("X"));
        document.Blocks.Add(table);
        return table;
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        return view;
    }
}
