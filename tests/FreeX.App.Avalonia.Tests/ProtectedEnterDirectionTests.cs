using System.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ProtectedEnterDirectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(AppOptionsEnterDirection.Down, false, false)]
    [InlineData(AppOptionsEnterDirection.Down, true, false)]
    [InlineData(AppOptionsEnterDirection.Up, false, false)]
    [InlineData(AppOptionsEnterDirection.Up, true, false)]
    [InlineData(AppOptionsEnterDirection.Left, false, false)]
    [InlineData(AppOptionsEnterDirection.Left, true, false)]
    [InlineData(AppOptionsEnterDirection.Right, false, false)]
    [InlineData(AppOptionsEnterDirection.Right, true, false)]
    [InlineData(AppOptionsEnterDirection.Down, false, true)]
    [InlineData(AppOptionsEnterDirection.Down, true, true)]
    [InlineData(AppOptionsEnterDirection.Up, false, true)]
    [InlineData(AppOptionsEnterDirection.Up, true, true)]
    [InlineData(AppOptionsEnterDirection.Left, false, true)]
    [InlineData(AppOptionsEnterDirection.Left, true, true)]
    [InlineData(AppOptionsEnterDirection.Right, false, true)]
    [InlineData(AppOptionsEnterDirection.Right, true, true)]
    public Task Enter_SkipsLockedCellsAlongConfiguredDirection(
        AppOptionsEnterDirection direction, bool shift, bool editing) => Session.Dispatch(async () =>
    {
        var options = new AppOptions { MoveSelectionAfterEnter = true, AfterEnterDirection = direction };
        var runtime = new FreeXOptionsRuntimeSession(initialOptions: options, load: () => options.Clone(), save: _ => true);
        var window = new MainWindow([], null!, runtime);
        try
        {
            window.Show();
            var sheet = window.Session.Workbook.AddSheet("ProtectedEnter");
            window.Session.SelectSheet(sheet.Id);
            var (rowStep, colStep) = direction switch
            {
                AppOptionsEnterDirection.Up => (-1, 0),
                AppOptionsEnterDirection.Left => (0, -1),
                AppOptionsEnterDirection.Right => (0, 1),
                _ => (1, 0)
            };
            if (shift)
                (rowStep, colStep) = (-rowStep, -colStep);
            var start = new CellAddress(sheet.Id, 5, 5);
            var locked = new CellAddress(sheet.Id, (uint)(5 + rowStep), (uint)(5 + colStep));
            var expected = new CellAddress(sheet.Id, (uint)(5 + 2 * rowStep), (uint)(5 + 2 * colStep));
            var unlocked = window.Session.Workbook.RegisterStyle(new CellStyle { Locked = false });
            // Unlock the nearby rectangle except the first destination. This also makes
            // an incorrect perpendicular skip observable without scanning the sheet.
            for (uint row = 3; row <= 7; row++)
                for (uint col = 3; col <= 7; col++)
                    if (row != locked.Row || col != locked.Col)
                        sheet.SetStyleOnly(row, col, unlocked);
            sheet.IsProtected = true;
            sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
            window.Session.SelectCell(start);
            var args = new KeyEventArgs { Key = Key.Enter, KeyModifiers = shift ? KeyModifiers.Shift : KeyModifiers.None };
            if (editing)
            {
                window.Session.BeginFormulaEdit(start);
                window.FormulaBoxTextForTest = "42";
                window.RaiseFormulaBoxKeyDownForTest(args);
                sheet.GetValue(start).Should().Be(new NumberValue(42));
            }
            else
                await window.RaiseKeyDownForTest(args);

            window.Session.ActiveCell.Should().Be(expected);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
