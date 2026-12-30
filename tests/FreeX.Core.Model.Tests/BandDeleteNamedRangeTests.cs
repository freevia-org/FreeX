using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Model.Tests;

public sealed class BandDeleteNamedRangeTests
{
    [Theory]
    [InlineData(DeleteCellsShiftDirection.Left)]
    [InlineData(DeleteCellsShiftDirection.Up)]
    public void DeleteCells_FullyConsumedNamesBecomeRefErrors_AndUndoRestoresNames(DeleteCellsShiftDirection direction)
    {
        var workbook = new Workbook("Test");
        var data = workbook.AddSheet("Data");
        var report = workbook.AddSheet("Report");
        var target = new GridRange(new CellAddress(data.Id, 2, 2), new CellAddress(data.Id, 2, 2));
        var globalMetadata = new NamedRangeMetadata("Workbook", "Global comment", Hidden: true);
        var scopedMetadata = new NamedRangeMetadata("Report", "Scoped comment", Hidden: true);
        workbook.DefineNamedRange("GlobalTarget", target, globalMetadata);
        workbook.DefineNamedRange("LocalTarget", target, scopedMetadata, report.Id);
        var outside = new GridRange(new CellAddress(data.Id, 3, 3), new CellAddress(data.Id, 3, 3));
        workbook.DefineNamedRange("OutsideTarget", outside);

        var context = new TestCommandContext(workbook);
        var command = new DeleteCellsCommand(data.Id, target, direction);
        command.Apply(context).Success.Should().BeTrue();

        workbook.NamedRanges.Should().NotContainKey("GlobalTarget");
        workbook.NamedFormulas["GlobalTarget"].Should().Be("Data!#REF!");   // as Excel keeps it
        workbook.TryGetNamedRangeMetadata("GlobalTarget", out var globalAfter).Should().BeTrue();
        globalAfter.Should().Be(globalMetadata);
        workbook.ScopedNamedRanges.Should().NotContainKey(("LocalTarget", report.Id));
        workbook.ScopedNamedFormulas[("LocalTarget", report.Id)].Should().Be("Data!#REF!");
        workbook.TryGetScopedNamedRangeMetadata("LocalTarget", report.Id, out var scopedAfter).Should().BeTrue();
        scopedAfter.Should().Be(scopedMetadata);
        workbook.NamedRanges["OutsideTarget"].Should().Be(outside);

        command.Revert(context);
        workbook.NamedRanges["GlobalTarget"].Should().Be(target);
        workbook.ScopedNamedRanges[("LocalTarget", report.Id)].Should().Be(target);
        workbook.NamedFormulas.Should().NotContainKey("GlobalTarget");
        workbook.ScopedNamedFormulas.Should().NotContainKey(("LocalTarget", report.Id));
        workbook.TryGetNamedRangeMetadata("GlobalTarget", out var globalRestored).Should().BeTrue();
        globalRestored.Should().Be(globalMetadata);
        workbook.TryGetScopedNamedRangeMetadata("LocalTarget", report.Id, out var scopedRestored).Should().BeTrue();
        scopedRestored.Should().Be(scopedMetadata);
        workbook.NamedRanges["OutsideTarget"].Should().Be(outside);
    }
}
