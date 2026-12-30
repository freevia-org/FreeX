using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Checked in Excel over COM: adding horizontal page breaks stops at 1,023 ("You can't add more
/// than 1026 horizontal page breaks to a worksheet"), and an .xlsx with 1,025 does not open. FreeX
/// stops at the same count, and still lets a sheet with more remove some.
/// </summary>
public sealed class PageBreakCountLimitTests
{
    [Fact]
    public void AddingPastExcelsCount_IsRefused_ButRemovingIsNot()
    {
        var workbook = new Workbook("b");
        var sheet = workbook.AddSheet("S");
        var bus = new CommandBus(_ => new TestCommandContext(workbook));
        var rows = Enumerable.Range(1, SetPageBreaksCommand.MaxManualBreaks).Select(index => (uint)index * 2).ToList();

        bus.Execute(workbook.Id, new SetPageBreaksCommand(sheet.Id, rows, [])).Success.Should().BeTrue();
        var refused = bus.Execute(workbook.Id, new SetPageBreaksCommand(sheet.Id, [.. rows, 5000], []));
        refused.Success.Should().BeFalse();
        sheet.RowPageBreaks.Should().HaveCount(SetPageBreaksCommand.MaxManualBreaks);
        bus.Execute(workbook.Id, new SetPageBreaksCommand(sheet.Id, [], [.. Enumerable.Range(2, 1100).Select(index => (uint)index)])).Success.Should().BeFalse();

        for (var row = 1u; row <= 1100; row++)
            sheet.RowPageBreaks.Add(row * 3);
        bus.Execute(workbook.Id, new SetPageBreaksCommand(sheet.Id, sheet.RowPageBreaks.Skip(1).ToList(), [])).Success.Should().BeTrue();
    }
}
