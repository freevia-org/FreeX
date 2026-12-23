using System.Threading;
using Avalonia;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class StructuralPendingEditTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InsertRow_CommitsPendingEditBeforeShifting(bool inline) => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.Workbook.AddSheet("Structural edit");
            window.Session.SelectSheet(sheet.Id);
            var address = new CellAddress(sheet.Id, 3, 2);
            var shifted = new CellAddress(sheet.Id, 4, 2);
            sheet.SetCell(address, new TextValue("old"));
            window.Session.SelectCell(address);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            if (inline)
                window.BeginInlineCellEditForTest(address, "new", 3);
            else
                window.BeginFormulaEditForTest(address, "new");

            window.InsertSheetRowsForTest();

            sheet.GetValue(address).Should().Be(BlankValue.Instance);
            sheet.GetValue(shifted).Should().Be(new TextValue("new"));
            window.Session.FormulaEditAddress.Should().BeNull();
            window.InlineCellEditorTextForTest.Should().BeNull();
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);

    [Fact]
    public Task InsertRow_DuringPointMode_LeavesEditAndWorksheetUntouched() => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.Workbook.AddSheet("Point mode");
            window.Session.SelectSheet(sheet.Id);
            var address = new CellAddress(sheet.Id, 3, 2);
            sheet.SetCell(address, new TextValue("old"));
            window.Session.SelectCell(address);
            window.BeginFormulaPointModeEditForTest(address, "=SUM(");

            window.InsertSheetRowsForTest();

            sheet.GetValue(address).Should().Be(new TextValue("old"));
            sheet.GetValue(new CellAddress(sheet.Id, 4, 2)).Should().Be(BlankValue.Instance);
            window.Session.FormulaEditAddress.Should().Be(address);
            window.FormulaBoxTextForTest.Should().Be("=SUM(");
            window.FormulaPointModeForTest.Should().BeTrue();
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);

    [Fact]
    public Task InsertRow_RejectedEditLeavesRowAndEditorUntouched() => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.Workbook.AddSheet("Validation");
            window.Session.SelectSheet(sheet.Id);
            var address = new CellAddress(sheet.Id, 3, 2);
            sheet.SetCell(address, new NumberValue(5));
            sheet.DataValidations.Add(new DataValidation
            {
                AppliesTo = new GridRange(address, address),
                Type = DvType.WholeNumber,
                Operator = DvOperator.Between,
                Formula1 = "1",
                Formula2 = "10",
                AlertStyle = DvAlertStyle.Stop,
                ShowErrorMessage = true,
            });
            window.Session.SelectCell(address);
            window.BeginInlineCellEditForTest(address, "99", 2);

            window.InsertSheetRowsForTest();

            sheet.GetValue(address).Should().Be(new NumberValue(5));
            sheet.GetValue(new CellAddress(sheet.Id, 4, 2)).Should().Be(BlankValue.Instance);
            window.Session.FormulaEditAddress.Should().Be(address);
            window.InlineCellEditorTextForTest.Should().Be("99");
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);
}
