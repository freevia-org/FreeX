using System.Threading;
using Avalonia.Headless;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaTraceInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task TraceUsesActiveCellWhenItDiffersFromSelectionStart()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var start = new CellAddress(sheet.Id, 1, 1);
                var other = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(start, Cell.FromFormula("D1+1"));
                sheet.SetCell(other, Cell.FromFormula("C1+1"));
                var range = new GridRange(start, other);
                window.Session.SelectRanges(range, [range], other);
                window.TraceFormulaPrecedentsForTest();
                window.FormulaTraceArrowsForTest.Should().ContainSingle().Which.To.Should().Be(other);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TraceDependentsUsesActiveCellWhenItDiffersFromSelectionStart()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var start = new CellAddress(sheet.Id, 1, 1);
                var active = new CellAddress(sheet.Id, 2, 2);
                var dependent = new CellAddress(sheet.Id, 1, 3);
                sheet.SetCell(dependent, Cell.FromFormula("B2+1"));
                var range = new GridRange(start, active);
                window.Session.SelectRanges(range, [range], active);
                window.TraceFormulaDependentsForTest();
                window.FormulaTraceArrowsForTest.Should().ContainSingle().Which.From.Should().Be(active);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyTraceShowsInformation(bool precedents)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                string? message = null;
                window.FormulaTraceInfoForTest = (text, _) => message = text;
                if (precedents) window.TraceFormulaPrecedentsForTest();
                else window.TraceFormulaDependentsForTest();
                message.Should().Contain(precedents ? "no direct precedents" : "no direct dependents");
                window.FormulaTraceArrowsForTest.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
