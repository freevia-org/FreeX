using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetSpillRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SpillMemberRendersItsFormattedValueInTheWorksheet()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("SpillRendering");
                var anchor = new CellAddress(sheet.Id, 1, 1);
                sheet.SetFormula(anchor, "SEQUENCE(2)");
                sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
                {
                    { new NumberValue(1) }, { new NumberValue(0.75) }
                }));
                sheet.SetStyleOnly(2, 1, window.Session.Workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" }));
                window.Session.SelectSheet(sheet.Id);

                var grid = (Grid)window.RebuildSheetGridForTest();
                var member = grid.Children.OfType<Border>()
                    .Single(cell => AutomationProperties.GetAutomationId(cell) == "Cell_A2");
                FindText(member).Should().Contain("75%");
                sheet.GetCell(2, 1).Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static IEnumerable<string?> FindText(Control control)
    {
        if (control is TextBlock text)
            yield return text.Text;
        if (control is Decorator { Child: { } child })
            foreach (var value in FindText(child)) yield return value;
        if (control is Panel panel)
            foreach (var childControl in panel.Children)
                foreach (var value in FindText(childControl)) yield return value;
    }
}
