using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;
using FreeX.App.Avalonia;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;
using CellVerticalAlignment = FreeX.Core.Model.VerticalAlignment;
using UiVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetCellScriptBaselineTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(UiVerticalAlignment.Top, true)]
    [InlineData(UiVerticalAlignment.Center, true)]
    [InlineData(UiVerticalAlignment.Bottom, true)]
    [InlineData(UiVerticalAlignment.Top, false)]
    [InlineData(UiVerticalAlignment.Center, false)]
    [InlineData(UiVerticalAlignment.Bottom, false)]
    public async Task CellText_OffsetsFullBaselineAfterVerticalAlignment(UiVerticalAlignment alignment, bool superscript)
    {
        await Session.Dispatch(() =>
        {
            const double fontSize = 12;
            var style = new CellStyle { Superscript = superscript, Subscript = !superscript };
            var border = MainWindow.CreateCellBorder("Sample", null, Brushes.Black, TextAlignment.Left,
                alignment, TextWrapping.NoWrap, FontWeight.Normal, FontStyle.Normal, fontSize,
                null, false, style: style);
            var text = Descendants(border).OfType<TextBlock>().Single();
            var origin = text.RenderTransform!.Value.Transform(new global::Avalonia.Point(0, 0));
            origin.Y.Should().BeApproximately(fontSize * (superscript ? -0.33 : 0.14), 0.001);
            text.FontSize.Should().BeApproximately(fontSize * 0.583, 0.001);
            text.Margin.Top.Should().Be(0, "baseline movement is applied after alignment");
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(CellVerticalAlignment.Top, true)]
    [InlineData(CellVerticalAlignment.Center, true)]
    [InlineData(CellVerticalAlignment.Bottom, true)]
    [InlineData(CellVerticalAlignment.Top, false)]
    [InlineData(CellVerticalAlignment.Center, false)]
    [InlineData(CellVerticalAlignment.Bottom, false)]
    public async Task Overflow_UsesFullBaselineOffsetAtEveryVerticalAlignment(CellVerticalAlignment alignment, bool superscript)
    {
        await Session.Dispatch(() =>
        {
            static (double Top, double FontSize) Measure(CellVerticalAlignment alignment, bool superscript, bool script)
            {
                var window = new MainWindow([]);
                try
                {
                    var sheet = window.Session.Workbook.AddSheet("BaselineOverflow");
                    window.Session.SelectSheet(sheet.Id);
                    var address = new CellAddress(sheet.Id, 1, 1);
                    sheet.SetCell(address, new TextValue("A long worksheet label extending into the adjacent cells"));
                    sheet.GetCell(address)!.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
                    {
                        FontSize = script ? 11 : 11 * 0.583,
                        Superscript = script && superscript,
                        Subscript = script && !superscript,
                        VerticalAlignment = alignment,
                    });
                    window.Session.UpdateViewportSize(881, 1440);
                    var overlay = Descendants(window.RebuildSheetGridForTest()).OfType<Canvas>()
                        .Single(c => AutomationProperties.GetAutomationId(c) == "WorksheetCellTextOverflowOverlay");
                    var text = Descendants(overlay).OfType<TextBlock>().Single();
                    return (Canvas.GetTop(text), text.FontSize);
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
            }

            var plain = Measure(alignment, superscript, false);
            var script = Measure(alignment, superscript, true);
            script.FontSize.Should().BeApproximately(plain.FontSize, 0.001);
            var expected = MainWindow.ToWorksheetDisplayFontSize(11) * (superscript ? -0.33 : 0.14);
            (script.Top - plain.Top).Should().BeApproximately(expected, 0.01);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RichText_UsesRunBaselineWithoutAddingCellOffset()
    {
        await Session.Dispatch(() =>
        {
            var runs = new[]
            {
                new ResolvedCellTextRun("Run", false, false, false, false, "Calibri", 7, 12,
                    new CellColor(0, 0, 0), CellTextRunVertAlign.Superscript)
            };
            var border = MainWindow.CreateCellBorder("Run", null, Brushes.Black, TextAlignment.Left,
                UiVerticalAlignment.Bottom, TextWrapping.NoWrap, FontWeight.Normal, FontStyle.Normal, 12,
                null, false, style: new CellStyle { Superscript = true }, richRuns: runs);
            var text = Descendants(border).OfType<TextBlock>().Single();
            text.RenderTransform.Should().BeNull("rich runs own their baseline alignment");
            text.Inlines!.OfType<Run>().Single().BaselineAlignment.Should().Be(BaselineAlignment.Superscript);
        }, CancellationToken.None);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        var children = root switch
        {
            Decorator { Child: { } child } => new[] { child }.AsEnumerable(),
            Panel panel => panel.Children.AsEnumerable(),
            ContentControl { Content: Control content } => new[] { content }.AsEnumerable(),
            _ => Enumerable.Empty<Control>(),
        };
        foreach (var child in children)
        foreach (var descendant in Descendants(child))
            yield return descendant;
    }
}
