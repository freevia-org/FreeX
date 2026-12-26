using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class InlineValidationCommitTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(Key.Enter, KeyModifiers.None)]
    [InlineData(Key.Tab, KeyModifiers.None)]
    [InlineData(Key.Enter, KeyModifiers.Control)]
    public Task StopValidation_KeepsInlineEditorForCorrection(Key key, KeyModifiers modifiers) =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var (sheet, address) = SeedRule(window, DvAlertStyle.Stop);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                window.BeginInlineCellEditForTest(address, "99", 2);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var editor = window.FocusManager!.GetFocusedElement().Should().BeAssignableTo<TextBox>().Subject;

                var rejected = new KeyEventArgs { Key = key, KeyModifiers = modifiers };
                window.RaiseInlineCellEditorKeyDownForTest(rejected);
                rejected.Handled.Should().BeTrue();
                window.Session.FormulaEditAddress.Should().Be(address);
                window.Session.ActiveCell.Should().Be(address);
                sheet.GetCell(address).Should().BeNull();
                window.InlineCellEditorTextForTest.Should().Be("99");
                window.FocusManager.GetFocusedElement().Should().BeSameAs(editor);

                editor.SelectAll();
                window.RaiseInlineCellEditorTextInputForTest("5");
                window.InlineCellEditorTextForTest.Should().Be("5");
                window.RaiseInlineCellEditorKeyDownForTest(new KeyEventArgs { Key = Key.Enter });
                sheet.GetValue(address).Should().Be(new NumberValue(5));
                window.Session.FormulaEditAddress.Should().BeNull();
                window.InlineCellEditorTextForTest.Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task WarningCancel_DiscardsInlineEditor() =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var (sheet, address) = SeedRule(window, DvAlertStyle.Warning);
                window.DataValidationPromptOverrideForTest = _ => UserMessageResult.Cancel;
                window.BeginInlineCellEditForTest(address, "99", 2);
                window.RaiseInlineCellEditorKeyDownForTest(new KeyEventArgs { Key = Key.Enter });
                window.Session.FormulaEditAddress.Should().BeNull();
                window.InlineCellEditorTextForTest.Should().BeNull();
                sheet.GetCell(address).Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private static (Sheet Sheet, CellAddress Address) SeedRule(MainWindow window, DvAlertStyle style)
    {
        var sheet = window.Session.Workbook.AddSheet("Inline validation");
        window.Session.SelectSheet(sheet.Id);
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(address, address),
            Type = DvType.WholeNumber,
            Operator = DvOperator.Between,
            Formula1 = "1",
            Formula2 = "10",
            AlertStyle = style,
            ShowErrorMessage = true,
        });
        window.Session.SelectCell(address);
        return (sheet, address);
    }
}
