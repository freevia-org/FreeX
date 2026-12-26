using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GeneralCellAlignmentTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public void GeneralCentersBooleansAndErrorsWithoutOverridingExplicitAlignment()
    {
        foreach (var value in new ScalarValue[] { new BoolValue(true), ErrorValue.DivByZero })
        {
            Assert.Equal(HorizontalAlignment.Center, FreeX.Core.Calc.CellTextOrientationLayoutPlanner.ResolveGeneralValueAlignment(HorizontalAlignment.General, value));
            foreach (var alignment in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right, HorizontalAlignment.Center })
                Assert.Equal(alignment, FreeX.Core.Calc.CellTextOrientationLayoutPlanner.ResolveGeneralValueAlignment(alignment, value));
        }

        foreach (var value in new ScalarValue?[] { null, new TextValue("text"), new NumberValue(42), new DateTimeValue(42) })
            Assert.Equal(HorizontalAlignment.General, FreeX.Core.Calc.CellTextOrientationLayoutPlanner.ResolveGeneralValueAlignment(HorizontalAlignment.General, value));
    }

    [Fact]
    public async Task WorksheetRendersBooleanAndErrorCentered()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("GeneralAlignment");
            window.Session.SelectSheet(sheet.Id);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new BoolValue(true));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), ErrorValue.DivByZero);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("plain text"));
            window.Session.UpdateViewportSize(881, 1440);
            var grid = window.RebuildSheetGridForTest();
            var cells = Descendants(grid).OfType<WorksheetCellBorder>()
                .ToDictionary(cell => cell.AutomationCoordinate);
            Assert.Equal(TextAlignment.Center, Assert.Single(Descendants(cells[(1u, 1u)]).OfType<TextBlock>()).TextAlignment);
            Assert.Equal(TextAlignment.Center, Assert.Single(Descendants(cells[(1u, 2u)]).OfType<TextBlock>()).TextAlignment);
            Assert.Equal(TextAlignment.Left, Assert.Single(Descendants(cells[(1u, 3u)]).OfType<TextBlock>()).TextAlignment);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WorksheetDistributedSpacesWords()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("Distributed");
            window.Session.SelectSheet(sheet.Id);
            var cell = Cell.FromValue(new TextValue("A B C"));
            cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { HorizontalAlignment = HorizontalAlignment.Distributed });
            sheet.ColumnWidths[1] = 30;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
            window.Session.UpdateViewportSize(881, 1440);
            var border = Descendants(window.RebuildSheetGridForTest()).OfType<WorksheetCellBorder>()
                .Single(c => c.AutomationCoordinate == (1u, 1u));
            var words = Descendants(border).OfType<StackPanel>()
                .Single(p => p.Orientation == global::Avalonia.Layout.Orientation.Horizontal);
            var fragments = words.Children.OfType<TextBlock>().ToArray();
            Assert.Equal(new[] { "A ", "B ", "C" }, fragments.Select(t => t.Text));
            Assert.True(fragments.Sum(fragment => fragment.Width - fragment.TextLayout.WidthIncludingTrailingWhitespace) > 0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WorksheetJustifyUsesWrappedJustifiedText()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("Justified");
            window.Session.SelectSheet(sheet.Id);
            var style = new CellStyle { HorizontalAlignment = HorizontalAlignment.Justify, WrapText = true };
            var cell = Cell.FromValue(new TextValue("Several words in a justified cell"));
            cell.StyleId = window.Session.Workbook.RegisterStyle(style);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
            window.Session.UpdateViewportSize(881, 1440);
            var grid = window.RebuildSheetGridForTest();
            var border = Descendants(grid).OfType<WorksheetCellBorder>()
                .Single(c => c.AutomationCoordinate == (1u, 1u));
            var text = Assert.Single(Descendants(border).OfType<TextBlock>());
            Assert.Equal(TextAlignment.Justify, text.TextAlignment);
            Assert.Equal(global::Avalonia.Media.TextWrapping.Wrap, text.TextWrapping);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(HorizontalAlignment.Justify)]
    [InlineData(HorizontalAlignment.Distributed)]
    public async Task WorksheetJustifyAndDistributedDoNotWrapUnlessRequested(HorizontalAlignment alignment)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("NoWrap");
            window.Session.SelectSheet(sheet.Id);
            var cell = Cell.FromValue(new TextValue("Several long words that cannot fit in this narrow cell"));
            cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
            {
                HorizontalAlignment = alignment,
                WrapText = false
            });
            sheet.ColumnWidths[1] = 8;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
            window.Session.UpdateViewportSize(881, 1440);
            var border = Descendants(window.RebuildSheetGridForTest()).OfType<WorksheetCellBorder>()
                .Single(c => c.AutomationCoordinate == (1u, 1u));
            var textBlocks = Descendants(border).OfType<TextBlock>().ToArray();
            Assert.NotEmpty(textBlocks);
            Assert.All(textBlocks, text => Assert.Equal(TextWrapping.NoWrap, text.TextWrapping));
            Assert.DoesNotContain(Descendants(border).OfType<StackPanel>(),
                panel => panel.Orientation == global::Avalonia.Layout.Orientation.Vertical && panel.Children.Count > 1);
            if (alignment == HorizontalAlignment.Justify)
                Assert.Equal(TextAlignment.Center, Assert.Single(textBlocks).TextAlignment);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(HorizontalAlignment.Justify, false)]
    [InlineData(HorizontalAlignment.Distributed, false)]
    [InlineData(HorizontalAlignment.Justify, true)]
    [InlineData(HorizontalAlignment.Distributed, true)]
    public async Task WorksheetRotatedTextBreaksLinesOnlyWhenWrapIsRequested(HorizontalAlignment alignment, bool wrap)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("RotatedWrap");
            window.Session.SelectSheet(sheet.Id);
            var cell = Cell.FromValue(new TextValue("Several long words that cannot fit in this narrow cell"));
            cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
            {
                HorizontalAlignment = alignment,
                TextRotation = 45,
                WrapText = wrap
            });
            sheet.ColumnWidths[1] = 8;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
            window.Session.UpdateViewportSize(881, 1440);
            var border = Descendants(window.RebuildSheetGridForTest()).OfType<WorksheetCellBorder>()
                .Single(c => c.AutomationCoordinate == (1u, 1u));
            var text = Assert.Single(Descendants(border).OfType<TextBlock>());
            Assert.Equal(wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, text.TextWrapping);
            Assert.Equal(wrap, text.TextLayout.TextLines.Count > 1);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task WorksheetDistributedWrapsWhenRequested()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("DistributedWrap");
            window.Session.SelectSheet(sheet.Id);
            var cell = Cell.FromValue(new TextValue("Several long words that cannot fit in this narrow cell"));
            cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
            {
                HorizontalAlignment = HorizontalAlignment.Distributed,
                WrapText = true
            });
            sheet.ColumnWidths[1] = 8;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
            window.Session.UpdateViewportSize(881, 1440);
            var border = Descendants(window.RebuildSheetGridForTest()).OfType<WorksheetCellBorder>()
                .Single(c => c.AutomationCoordinate == (1u, 1u));
            Assert.Contains(Descendants(border).OfType<StackPanel>(),
                panel => panel.Orientation == global::Avalonia.Layout.Orientation.Vertical && panel.Children.Count > 1);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LargeNumericTextFitsTheCellAndShrinkToFitKeepsTheValue()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("NumericFit");
            window.Session.SelectSheet(sheet.Id);
            var fixedStyle = new CellStyle { FontSize = 36, NumberFormat = "0.00" };
            var shrinkStyle = fixedStyle.Clone();
            shrinkStyle.ShrinkToFit = true;
            var first = Cell.FromValue(new NumberValue(123456.78));
            first.StyleId = window.Session.Workbook.RegisterStyle(fixedStyle);
            var second = Cell.FromValue(new NumberValue(123456.78));
            second.StyleId = window.Session.Workbook.RegisterStyle(shrinkStyle);
            sheet.ColumnWidths[1] = 12;
            sheet.ColumnWidths[2] = 12;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), first);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), second);
            window.Session.UpdateViewportSize(881, 1440);
            var cells = Descendants(window.RebuildSheetGridForTest()).OfType<WorksheetCellBorder>()
                .ToDictionary(cell => cell.AutomationCoordinate);
            string? TextAt(uint column) => Assert.Single(Descendants(cells[(1u, column)]).OfType<TextBlock>()).Text;
            Assert.All(TextAt(1)!, ch => Assert.Equal('#', ch));
            Assert.Equal("123456.78", TextAt(2));
        }, CancellationToken.None);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is Decorator { Child: { } child })
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
        else if (root is Panel panel)
        {
            foreach (var item in panel.Children)
            {
                yield return item;
                foreach (var descendant in Descendants(item))
                    yield return descendant;
            }
        }
        else if (root is ContentControl { Content: Control content })
        {
            yield return content;
            foreach (var descendant in Descendants(content))
                yield return descendant;
        }
    }
}
