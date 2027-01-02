using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class FormulaTraceActiveCellSourceTests
{
    [Fact]
    public void TraceCommands_UseTheActiveCellWithinASelection()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.FormulaCommands.cs");
        source.Should().Contain("TracePrecedentsForCell(SheetGrid.ActiveCell ?? range.Start,");
        source.Should().Contain("var activeCell = SheetGrid.ActiveCell ?? range.Start;");
        source.Should().Contain("(SheetGrid.ActiveCell ?? SheetGrid.SelectedRange?.Start) is not { } address");
    }
}
