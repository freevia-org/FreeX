using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class StructureRecalculationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData("InsertSheetRows", 4, 3)]
    [InlineData("InsertSheetColumns", 3, 4)]
    [InlineData("DeleteSheetRows", 2, 3)]
    [InlineData("DeleteSheetColumns", 3, 2)]
    public Task RibbonStructureEdit_RecalculatesDirtyFormulaOnAnotherSheet(string handler, uint markerRow, uint markerCol) =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                var data = workbook.AddSheet("StructureData");
                var calculations = workbook.AddSheet("StructureCalculations");
                void Enter(Sheet sheet, uint row, uint col, string text)
                {
                    window.Session.SelectSheet(sheet.Id);
                    window.Session.BeginFormulaEdit(new CellAddress(sheet.Id, row, col));
                    window.Session.CommitCellText(text).Success.Should().BeTrue();
                }

                Enter(data, 3, 3, "Marker");
                Enter(calculations, 1, 1, "10");
                Enter(calculations, 2, 1, "=A1*2");
                var formula = new CellAddress(calculations.Id, 2, 1);
                calculations.GetValue(formula).Should().Be(new NumberValue(20));
                window.Session.ExecuteReviewCommand(new SetCalculationModeCommand(WorkbookCalculationMode.Manual))
                    .Success.Should().BeTrue();
                Enter(calculations, 1, 1, "100");
                calculations.GetValue(formula).Should().Be(new NumberValue(20));

                window.Session.SelectSheet(data.Id);
                window.Session.SelectRange(new GridRange(
                    new CellAddress(data.Id, 2, 2), new CellAddress(data.Id, 2, 2)));
                typeof(MainWindow).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);

                data.GetValue(markerRow, markerCol).Should().Be(new TextValue("Marker"));
                calculations.GetValue(formula).Should().Be(new NumberValue(200));
                workbook.CalculationMode.Should().Be(WorkbookCalculationMode.Manual);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
}
