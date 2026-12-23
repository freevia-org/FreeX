using System.Reflection;
using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaAuditSelectionCursorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Audit_UsesMovingEndOfReversedKeyboardSelection(bool dependents) => Session.Dispatch(async () =>
    {
        var window = CreateWindow();
        try
        {
            var session = window.Session;
            var id = session.ActiveSheet.Id;
            CellAddress At(uint row, uint col) => new(id, row, col);
            var anchor = At(4, 4);
            var cursor = At(2, 2);
            session.SelectCell(anchor);
            foreach (var key in new[] { Key.Up, Key.Up, Key.Left, Key.Left })
            {
                var args = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.Shift };
                await window.RaiseKeyDownForTest(args);
                args.Handled.Should().BeTrue();
            }
            session.ActiveCell.Should().Be(anchor);
            session.SelectedRange.Start.Should().Be(cursor);

            Invoke(window, "SelectFormulaAuditCells", dependents, false);
            var expected = dependents ? At(2, 5) : At(1, 1);
            var wrong = dependents ? At(4, 6) : At(3, 3);
            session.SelectedRanges.Should().Contain(range => range.Contains(expected));
            session.SelectedRanges.Should().NotContain(range => range.Contains(wrong));
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Audit_AfterPlainSelectionDoesNotUseStaleExtensionCursor() => Session.Dispatch(() =>
    {
        var window = CreateWindow();
        try
        {
            var session = window.Session;
            var id = session.ActiveSheet.Id;
            var anchor = new CellAddress(id, 4, 4);
            var cursor = new CellAddress(id, 2, 2);
            session.SelectCell(anchor);
            Invoke(window, "AddOrExtendKeyboardSelection", cursor, true);
            Invoke(window, "SelectCell", anchor);
            Invoke(window, "SelectFormulaAuditCells", false, false);
            session.SelectedRanges.Should().Contain(range => range.Contains(new CellAddress(id, 3, 3)));
            session.SelectedRanges.Should().NotContain(range => range.Contains(new CellAddress(id, 1, 1)));
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task Audit_AfterCornerCycleUsesNewActiveCorner() => Session.Dispatch(() =>
    {
        var window = CreateWindow();
        try
        {
            var session = window.Session;
            var id = session.ActiveSheet.Id;
            var anchor = new CellAddress(id, 4, 4);
            var cursor = new CellAddress(id, 2, 2);
            session.SelectCell(anchor);
            Invoke(window, "AddOrExtendKeyboardSelection", cursor, true);
            Invoke(window, "CycleSelectionCorner");
            var corner = session.ActiveCell;
            corner.Should().NotBe(cursor);
            var expected = corner == anchor ? new CellAddress(id, 3, 3) : new CellAddress(id, 1, 3);
            Invoke(window, "SelectFormulaAuditCells", false, false);
            session.SelectedRanges.Should().Contain(range => range.Contains(expected));
            session.SelectedRanges.Should().NotContain(range => range.Contains(new CellAddress(id, 1, 1)));
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    private static MainWindow CreateWindow()
    {
        var window = new MainWindow([]);
        var session = window.Session;
        var id = session.ActiveSheet.Id;
        void Enter(uint row, uint col, string text)
        {
            session.BeginFormulaEdit(new CellAddress(id, row, col));
            session.CommitCellText(text).Success.Should().BeTrue();
        }

        Enter(1, 1, "10");
        Enter(1, 3, "30");
        Enter(3, 3, "20");
        Enter(2, 2, "=A1");
        Enter(2, 4, "=C1");
        Enter(4, 2, "=C1");
        Enter(4, 4, "=C3");
        Enter(2, 5, "=B2");
        Enter(4, 6, "=D4");
        window.Show();
        return window;
    }

    private static void Invoke(MainWindow window, string method, params object[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);

    private static void Close(MainWindow window)
    {
        window.AllowCloseWithoutDirtyPromptForParityCapture();
        window.Close();
    }
}
