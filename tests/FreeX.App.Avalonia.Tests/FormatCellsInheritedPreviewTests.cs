using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormatCellsInheritedPreviewTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task GeneralSampleUsesEffectiveStyleAndSpillValue()
    {
        string? sample = null;
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var workbook = window.Session.Workbook;
                var sheet = workbook.AddSheet("Sample");
                var anchor = new CellAddress(sheet.Id, 1, 1);
                sheet.SetFormula(anchor, "SEQUENCE(2)");
                sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
                {
                    { new NumberValue(1) }, { new NumberValue(0.75) }
                }));
                sheet.RowStyles[2] = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" });
                window.Session.SelectSheet(sheet.Id);
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 1));
                await window.ShowFormatCellsInputDialogAsync(probe =>
                {
                    probe.NumberCategoryList.SelectedItem = "General";
                    sample = probe.NumberPreview.Text;
                    probe.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
        sample.Should().Be("75%");
    }
}
