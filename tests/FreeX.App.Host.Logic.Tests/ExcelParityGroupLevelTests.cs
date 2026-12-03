using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

/// <summary>Group/Ungroup level sequences measured against real Excel via COM.</summary>
public sealed class ExcelParityGroupLevelTests
{
    private static (Sheet Sheet, ICommandContext Ctx) Load()
    {
        var wb = new Workbook("group");
        var sheet = wb.AddSheet("Sheet1");
        return (sheet, new TestCommandContext(wb));
    }

    private static string Levels(Sheet sheet, uint n) => string.Join(",", Enumerable.Range(1, (int)n).Select(r => sheet.RowOutlineLevels.GetValueOrDefault((uint)r)));

    private static string ColLevels(Sheet sheet, uint n) => string.Join(",", Enumerable.Range(1, (int)n).Select(c => sheet.ColOutlineLevels.GetValueOrDefault((uint)c)));

    private static GridRange Rows(Sheet s, uint r1, uint r2) => new(new CellAddress(s.Id, r1, 1), new CellAddress(s.Id, r2, 16384));

    private static GridRange Cols(Sheet s, uint c1, uint c2) => new(new CellAddress(s.Id, 1, c1), new CellAddress(s.Id, 1048576, c2));

    [Fact]
    public void GroupUngroupSequenceMatchesExcelLevels()
    {
        var (sheet, ctx) = Load();
        void Group(uint a, uint b) => FreeX.App.Presentation.WorksheetStructureCommandPlanner.CreateGroupCommand(sheet, Rows(sheet, a, b)).Apply(ctx);
        void Ungroup(uint a, uint b) => FreeX.App.Presentation.WorksheetStructureCommandPlanner.CreateUngroupCommand(sheet, Rows(sheet, a, b)).Apply(ctx);
        Group(3, 5); Levels(sheet, 8).Should().Be("0,0,1,1,1,0,0,0");
        Group(4, 5); Levels(sheet, 8).Should().Be("0,0,1,2,2,0,0,0");
        Ungroup(3, 5); Levels(sheet, 8).Should().Be("0,0,0,1,1,0,0,0");
        Group(6, 7); Levels(sheet, 8).Should().Be("0,0,0,1,1,1,1,0");
        Group(3, 7); Levels(sheet, 8).Should().Be("0,0,1,2,2,2,2,0");
    }

    [Fact]
    public void ColumnGroupSequenceMatchesExcelLevels()
    {
        var (sheet, ctx) = Load();
        FreeX.App.Presentation.WorksheetStructureCommandPlanner.CreateGroupCommand(sheet, Cols(sheet, 2, 4)).Apply(ctx);
        ColLevels(sheet, 6).Should().Be("0,1,1,1,0,0");
        FreeX.App.Presentation.WorksheetStructureCommandPlanner.CreateGroupCommand(sheet, Cols(sheet, 3, 4)).Apply(ctx);
        ColLevels(sheet, 6).Should().Be("0,1,2,2,0,0");
        FreeX.App.Presentation.WorksheetStructureCommandPlanner.CreateUngroupCommand(sheet, Cols(sheet, 2, 4)).Apply(ctx);
        ColLevels(sheet, 6).Should().Be("0,0,1,1,0,0");
    }

}
