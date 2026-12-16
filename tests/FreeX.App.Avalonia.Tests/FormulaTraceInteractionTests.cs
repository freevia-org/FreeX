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
    public async Task TraceUsesSelectionStartWhenActiveCellMovesWithinRange()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var start = new CellAddress(sheet.Id, 1, 1);
                var other = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(start, Cell.FromFormula("C1+1"));
                var range = new GridRange(start, other);
                window.Session.SelectRanges(range, [range], other);
                window.TraceFormulaPrecedentsForTest();
                window.FormulaTraceArrowsForTest.Should().ContainSingle().Which.To.Should().Be(start);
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
