using System.Text.Json;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class ExcelE2ERowDeleteScenarioTests
{
    [Fact]
    public void RowDelete_VerifiesTargetAndWaitsForDeleteDialogBeforeChoosingEntireRow()
    {
        using var scenarios = JsonDocument.Parse(WorkspaceFileLocator.ReadAllText(
            "tools", "FreeX.ExcelE2E", "scenarios", "20-grid.json"));
        var scenario = scenarios.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == "grid-delete-row-dialog");
        var steps = scenario.GetProperty("steps").EnumerateArray().ToArray();

        steps.Should().HaveCount(4);
        steps[0].GetProperty("select").GetString().Should().Be("A3");
        steps[0].GetProperty("verifySelection").GetBoolean().Should().BeTrue();
        steps[1].GetProperty("keys").GetString().Should().Be("^-");
        steps[1].GetProperty("requireSelection").GetString().Should().Be("A3");
        steps[2].GetProperty("waitForWindow").GetString().Should().Be("Delete");
        steps[2].GetProperty("keys").GetString().Should().Be("%r{ENTER}");
    }
}
