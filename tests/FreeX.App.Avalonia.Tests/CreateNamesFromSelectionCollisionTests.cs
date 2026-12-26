using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using FreeX.App.Presentation.DefinedNames;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class CreateNamesFromSelectionCollisionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ExistingName_IsRedefinedAndRepeatedCreationIsNoOp_AndUndoRestoresIt() =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                var sheet = workbook.AddSheet("CreateNamesCollision");
                window.Session.SelectSheet(sheet.Id);
                CellAddress Address(uint row, uint col) => new(sheet.Id, row, col);
                sheet.SetCell(Address(1, 1), new TextValue("Revenue"));
                sheet.SetCell(Address(2, 1), new NumberValue(10));
                sheet.SetCell(Address(3, 1), new NumberValue(20));
                var original = new GridRange(Address(1, 4), Address(2, 4));
                workbook.DefineNamedRange("Revenue", original);
                window.Session.SelectRange(new GridRange(Address(1, 1), Address(3, 1)));
                var options = new CreateNamesFromSelectionOptions(true, false, false, false);

                InvokeCreate(window, options).Success.Should().BeTrue();
                workbook.NamedRanges["Revenue"].Should().Be(new GridRange(Address(2, 1), Address(3, 1)));
                workbook.NamedRanges.Should().NotContainKey("Revenue_2");
                var version = window.Session.UndoStackVersion;
                var repeated = InvokeCreate(window, options);
                repeated.Success.Should().BeTrue();
                repeated.IsNoOp.Should().BeTrue();
                window.Session.UndoStackVersion.Should().Be(version);
                workbook.NamedRanges.Should().NotContainKey("Revenue_2");

                window.Session.UndoLastEdit().Success.Should().BeTrue();
                workbook.NamedRanges["Revenue"].Should().Be(original);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private static WorkbookCellEditResult InvokeCreate(MainWindow window, CreateNamesFromSelectionOptions options) =>
        (WorkbookCellEditResult)typeof(MainWindow)
            .GetMethod("ExecuteCreateNamesFromSelection", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [options])!;
}
