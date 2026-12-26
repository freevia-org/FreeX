using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.App.Avalonia;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;
using System.Globalization;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class CellFillAlignmentRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task StackedRichTextKeepsRunFormatting()
    {
        await Session.Dispatch(() =>
        {
            var runs = new[]
            {
                new ResolvedCellTextRun("Ae", true, false, false, false, "Arial", 14, 14,
                    new CellColor(255, 0, 0), CellTextRunVertAlign.None),
                new ResolvedCellTextRun("\u0301B", false, true, false, false, "Arial", 14, 14,
                    new CellColor(0, 0, 255), CellTextRunVertAlign.None)
            };
            var border = MainWindow.CreateCellBorder("Ae\u0301B", null, Brushes.Black,
                TextAlignment.Left, global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.NoWrap,
                FontWeight.Normal, FontStyle.Normal, 14, null, false, textRotation: 255, richRuns: runs);
            var grid = (Grid)border.Child!;
            var canvas = grid.Children.OfType<Canvas>().Single();
            var text = canvas.Children.OfType<TextBlock>().Single();
            var inlines = text.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            Assert.Equal("A\ne\u0301\nB", string.Concat(inlines.Select(run => run.Text)));
            Assert.Equal(FontWeight.Bold, inlines[0].FontWeight);
            Assert.Equal(FontStyle.Italic, inlines[1].FontStyle);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DistributedWrappedTextSpacesWordsAndPreservesRuns()
    {
        await Session.Dispatch(() =>
        {
            var runs = new[]
            {
                new ResolvedCellTextRun("First line\n", true, false, false, false, "Arial", 14, 14,
                    new CellColor(255, 0, 0), CellTextRunVertAlign.None),
                new ResolvedCellTextRun("Second line", false, true, false, false, "Arial", 14, 14,
                    new CellColor(0, 0, 255), CellTextRunVertAlign.None)
            };
            var border = MainWindow.CreateCellBorder("First line\nSecond line", null, Brushes.Black,
                TextAlignment.Center, global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.Wrap,
                FontWeight.Normal, FontStyle.Normal, 14, null, false, cellWidth: 500,
                horizontalAlignment: FreeX.Core.Model.HorizontalAlignment.Distributed, richRuns: runs);
            var panel = ((Grid)border.Child!).Children.OfType<StackPanel>().Single();
            var lines = panel.Children.OfType<StackPanel>().ToArray();
            Assert.Equal(2, lines.Length);
            Assert.All(lines, line => Assert.True(line.Children.OfType<TextBlock>()
                .Sum(word => word.Width - word.TextLayout.WidthIncludingTrailingWhitespace) > 0));
            var words = lines.SelectMany(line => line.Children.OfType<TextBlock>()).ToArray();
            Assert.Equal(new[] { "First ", "line", "Second ", "line" },
                words.Select(w => string.Concat(w.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Select(r => r.Text))));
            Assert.All(words.Take(2), w => Assert.Equal(FontWeight.Bold, w.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single().FontWeight));
            Assert.All(words.Skip(2), w => Assert.Equal(FontStyle.Italic, w.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single().FontStyle));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DistributedSoftWrappedTextKeepsAllWords()
    {
        await Session.Dispatch(() =>
        {
            var border = MainWindow.CreateCellBorder("one two three four five six seven eight", null, Brushes.Black,
                TextAlignment.Center, global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.Wrap,
                FontWeight.Normal, FontStyle.Normal, 14, null, false, cellWidth: 90,
                horizontalAlignment: FreeX.Core.Model.HorizontalAlignment.Distributed);
            var panel = ((Grid)border.Child!).Children.OfType<StackPanel>().Single();
            var lines = panel.Children.Select(line => line is StackPanel row
                ? string.Concat(row.Children.OfType<TextBlock>().Select(word => word.Text)) : ((TextBlock)line).Text);
            Assert.Equal("one two three four five six seven eight", string.Join(" ", lines));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DistributedTextPreservesConsecutiveSpacesAndTheirFormatting()
    {
        await Session.Dispatch(() =>
        {
            var runs = new[]
            {
                new ResolvedCellTextRun("A ", true, false, false, false, "Arial", 14, 14,
                    new CellColor(255, 0, 0), CellTextRunVertAlign.None),
                new ResolvedCellTextRun(" B C", false, true, false, false, "Arial", 14, 14,
                    new CellColor(0, 0, 255), CellTextRunVertAlign.None)
            };
            var border = MainWindow.CreateCellBorder("A  B C", null, Brushes.Black,
                TextAlignment.Center, global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.Wrap,
                FontWeight.Normal, FontStyle.Normal, 14, null, false, cellWidth: 300,
                horizontalAlignment: FreeX.Core.Model.HorizontalAlignment.Distributed, richRuns: runs);
            var panel = ((Grid)border.Child!).Children.OfType<StackPanel>().Single();
            var row = Assert.IsType<StackPanel>(panel.Children.Single());
            var fragments = row.Children.OfType<TextBlock>().ToArray();
            var text = fragments.Select(block => string.Concat(block.Inlines!
                .OfType<global::Avalonia.Controls.Documents.Run>().Select(run => run.Text))).ToArray();
            Assert.Equal(new[] { "A ", " ", "B ", "C" }, text);
            Assert.Equal(FontWeight.Bold, fragments[0].Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single().FontWeight);
            Assert.Equal(FontStyle.Italic, fragments[1].Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single().FontStyle);
            Assert.True(fragments[0].Width > fragments[3].Width);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DistributedMixedDirectionTextUsesVisualOrder(bool rtl, bool rich)
    {
        if (!OperatingSystem.IsMacOS()) return;
        await Session.Dispatch(() =>
        {
            const string text = "abc שלום 123";
            ResolvedCellTextRun[]? runs = rich ?
            [
                new("abc ", true, false, false, false, "Arial", 14, 14, new CellColor(255, 0, 0), CellTextRunVertAlign.None),
                new("שלום 123", false, true, false, false, "Arial", 14, 14, new CellColor(0, 0, 255), CellTextRunVertAlign.None)
            ] : null;
            var border = MainWindow.CreateCellBorder(text, null, Brushes.Black,
                TextAlignment.Center, global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.Wrap,
                FontWeight.Normal, FontStyle.Normal, 14, null, false, cellWidth: 400,
                horizontalAlignment: FreeX.Core.Model.HorizontalAlignment.Distributed, richRuns: runs,
                flowDirection: rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
            var panel = ((Grid)border.Child!).Children.OfType<StackPanel>().Single();
            var row = Assert.IsType<StackPanel>(panel.Children.Single());
            Assert.Equal(FlowDirection.LeftToRight, row.FlowDirection);
            var blocks = row.Children.OfType<TextBlock>().ToArray();
            string Content(TextBlock block) => block.Text ??
                string.Concat(block.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Select(run => run.Text));
            var words = blocks.Select(Content).Where(word => !string.IsNullOrWhiteSpace(word)).ToArray();
            Assert.Equal(rtl ? new[] { "123", "שלום", "abc" } : new[] { "abc", "123", "שלום" }, words);
            Assert.All(blocks.Where(block => Content(block) == "שלום"),
                block => Assert.Equal(FlowDirection.RightToLeft, block.FlowDirection));
            Assert.True(blocks.Where(block => Content(block) == " ").Sum(block => block.Width) > 10);
            if (rich)
                Assert.Equal(FontWeight.Bold, blocks.Single(block => Content(block) == "abc")
                    .Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single().FontWeight);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(FreeX.Core.Model.VerticalAlignment.Justify)]
    [InlineData(FreeX.Core.Model.VerticalAlignment.Distributed)]
    public async Task VerticalDistributionSpacesWrappedLines(FreeX.Core.Model.VerticalAlignment alignment)
    {
        await Session.Dispatch(() =>
        {
            var border = MainWindow.CreateCellBorder("First\nSecond\nThird", null, Brushes.Black,
                TextAlignment.Left, global::Avalonia.Layout.VerticalAlignment.Top, TextWrapping.Wrap,
                FontWeight.Normal, FontStyle.Normal, 14, null, false, cellWidth: 500, cellHeight: 180,
                verticalAlignmentModel: alignment);
            var panel = ((Grid)border.Child!).Children.OfType<StackPanel>().Single();
            Assert.Equal(3, panel.Children.Count);
            Assert.True(panel.Spacing > 0);
            Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Top, panel.VerticalAlignment);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShrinkScalesRichRunsTogetherAndPreservesFormatting()
    {
        await Session.Dispatch(() =>
        {
            var runs = new[]
            {
                new ResolvedCellTextRun("Wide text ", true, false, false, false, "Arial", 24, 24,
                    new CellColor(255, 0, 0), CellTextRunVertAlign.None),
                new ResolvedCellTextRun("small text", false, true, false, false, "Arial", 16, 16,
                    new CellColor(0, 0, 255), CellTextRunVertAlign.None)
            };
            var border = MainWindow.CreateCellBorder("Wide text small text", null,
                Brushes.Black, TextAlignment.Left, global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.NoWrap,
                FontWeight.Normal, FontStyle.Normal, 24, null, false, style: new CellStyle { ShrinkToFit = true },
                cellWidth: 75, richRuns: runs);
            var text = ((Grid)border.Child!).Children.OfType<TextBlock>().Single();
            var inlines = text.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            Assert.Equal(2, inlines.Length);
            Assert.True(inlines[0].FontSize < 24);
            Assert.Equal(inlines[0].FontSize * (16.0 / 24), inlines[1].FontSize, 5);
            Assert.Equal(FontWeight.Bold, inlines[0].FontWeight);
            Assert.Equal(FontStyle.Italic, inlines[1].FontStyle);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillRepeatsMeasuredTextAndPreservesRichRuns()
    {
        await Session.Dispatch(() =>
        {
            var runs = new[]
            {
                new ResolvedCellTextRun("W", true, false, false, false, "Arial", 14, 14,
                    new CellColor(255, 0, 0), CellTextRunVertAlign.None),
                new ResolvedCellTextRun("i", false, true, false, false, "Arial", 14, 14,
                    new CellColor(0, 0, 255), CellTextRunVertAlign.None)
            };
            var border = MainWindow.CreateCellBorder("Wi", null, Brushes.Black, TextAlignment.Left,
                global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.NoWrap, FontWeight.Normal, FontStyle.Normal,
                14, null, false, cellWidth: 140, horizontalAlignment: FreeX.Core.Model.HorizontalAlignment.Fill, richRuns: runs);
            var text = ((Grid)border.Child!).Children.OfType<TextBlock>().Single();
            var inlines = text.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            Assert.True(inlines.Length > 2);
            Assert.Equal(0, inlines.Length % 2);
            Assert.All(inlines.Where((_, i) => i % 2 == 0), run => Assert.Equal(FontWeight.Bold, run.FontWeight));
            Assert.All(inlines.Where((_, i) => i % 2 == 1), run => Assert.Equal(FontStyle.Italic, run.FontStyle));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShrinkUsesTheRequestedFontFamily()
    {
        await Session.Dispatch(() =>
        {
            const string text = "iiiiiiiiiiiiiiii";
            var families = new[] { new FontFamily("Arial"), new FontFamily("Courier New") };
            foreach (var family in families)
            {
                var size = MainWindow.ResolveShrinkToFitFontSize(text, FontWeight.Normal, FontStyle.Normal, 24, 80, family);
                var expected = FreeX.App.Presentation.Rendering.CellTextShrinkPlanner.ResolveFontSize(
                    24, 80, s => new FormattedText(text, CultureInfo.InvariantCulture,
                        global::Avalonia.Media.FlowDirection.LeftToRight, new Typeface(family), s, Brushes.Black).Width, 8);
                Assert.Equal(expected, size);
            }
        }, CancellationToken.None);
    }
}
