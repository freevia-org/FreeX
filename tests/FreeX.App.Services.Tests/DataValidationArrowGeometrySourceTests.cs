using FluentAssertions;

namespace FreeX.App.Services.Tests;

public sealed class DataValidationArrowGeometrySourceTests
{
    [Fact]
    public void WpfDropdownAndTextPickListUseSharedZoomAwareArrowGeometry()
    {
        var source = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Host", "MainWindow.EditingDropdowns.cs"));

        CountOccurrences(source, "DataValidationAffordancePlanner.GetArrowButtonRect(").Should().Be(2);
        source.Should().NotContain("DataValidationAffordancePlanner.ArrowButtonWidth * zoom");
    }

    [Fact]
    public void AvaloniaDropdownAndTextPickListUseSharedGeometryAndAllowNarrowCells()
    {
        var source = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Avalonia", "MainWindow.cs"));

        CountOccurrences(source, "DataValidationAffordancePlanner.GetArrowButtonRect(").Should().Be(2);
        source.Should().Contain("MinWidth = Math.Min(DataValidationDropdownPlanner.MinimumWidth, width)");
        source.Should().NotContain("Math.Max(DataValidationDropdownPlanner.MinimumWidth,");
    }

    private static int CountOccurrences(string source, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
