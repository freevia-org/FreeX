using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Merging formats the whole area from the top-left cell and Unmerge leaves every cell with that
/// formatting (Excel, probed through COM): after Merge then Unmerge of A1:C1 where A1 had a red
/// fill and B1 a green one, all three cells are red; outer borders stay, interior ones go.
/// </summary>
public sealed class MergeFormattingExcelParityTests
{
    private static (Workbook wb, Sheet sheet, ICommandContext ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (wb, sheet, new TestCommandContext(wb));
    }

    private static void Put(Workbook wb, Sheet sheet, string a1, string text, CellStyle? style = null)
    {
        var cell = Cell.FromValue(new TextValue(text));
        if (style is not null)
            cell.StyleId = wb.RegisterStyle(style);
        sheet.SetCell(CellAddress.Parse(a1, sheet.Id), cell);
    }

    private static CellStyle StyleAt(Workbook wb, Sheet sheet, string a1)
    {
        var address = CellAddress.Parse(a1, sheet.Id);
        return wb.GetStyle(sheet.GetCell(address)?.StyleId ?? sheet.GetStyleOnly(address.Row, address.Col) ?? StyleId.Default);
    }

    private static GridRange Range(Sheet sheet, string from, string to) =>
        new(CellAddress.Parse(from, sheet.Id), CellAddress.Parse(to, sheet.Id));

    [Fact]
    public void MergeThenUnmerge_GivesEveryCellTheAnchorFill()
    {
        var (wb, sheet, ctx) = Setup();
        var red = new CellColor(255, 0, 0);
        var green = new CellColor(0, 255, 0);
        Put(wb, sheet, "A1", "x", new CellStyle { FillColor = red });
        Put(wb, sheet, "B1", "y", new CellStyle { FillColor = green });
        var range = Range(sheet, "A1", "C1");

        new MergeCellsCommand(sheet.Id, range).Apply(ctx);
        StyleAt(wb, sheet, "B1").FillColor.Should().Be(red);
        new UnmergeCellsCommand(sheet.Id, range).Apply(ctx);

        StyleAt(wb, sheet, "A1").FillColor.Should().Be(red);
        StyleAt(wb, sheet, "B1").FillColor.Should().Be(red);
        StyleAt(wb, sheet, "C1").FillColor.Should().Be(red);
        sheet.GetCell(CellAddress.Parse("B1", sheet.Id))!.Value.Should().Be(BlankValue.Instance);
    }

    [Fact]
    public void Unmerge_CopiesFormattingAppliedToTheAnchorWhileMerged()
    {
        var (wb, sheet, ctx) = Setup();
        Put(wb, sheet, "A1", "x");
        var range = Range(sheet, "A1", "C1");
        new MergeCellsCommand(sheet.Id, range).Apply(ctx);
        new ApplyStyleCommand(sheet.Id, new GridRange(range.Start, range.Start), new StyleDiff(Bold: true, HAlign: HorizontalAlignment.Center)).Apply(ctx);

        var unmerge = new UnmergeCellsCommand(sheet.Id, range);
        unmerge.Apply(ctx);

        StyleAt(wb, sheet, "C1").Bold.Should().BeTrue();
        StyleAt(wb, sheet, "B1").HorizontalAlignment.Should().Be(HorizontalAlignment.Center);

        unmerge.Revert(ctx);
        StyleAt(wb, sheet, "C1").Bold.Should().BeFalse();
        sheet.MergedRegions.Should().Contain(range);
    }

    [Fact]
    public void Merge_KeepsOuterBordersAndDropsInteriorOnes()
    {
        var (wb, sheet, ctx) = Setup();
        var thin = new CellBorder(BorderStyle.Thin, CellColor.Black);
        foreach (var a1 in new[] { "A1", "B1", "C1" })
            Put(wb, sheet, a1, "v", new CellStyle { BorderTop = thin, BorderBottom = thin, BorderLeft = thin, BorderRight = thin });
        var range = Range(sheet, "A1", "C1");

        new MergeCellsCommand(sheet.Id, range).Apply(ctx);

        StyleAt(wb, sheet, "A1").BorderLeft.Style.Should().Be(BorderStyle.Thin);
        StyleAt(wb, sheet, "A1").BorderRight.Style.Should().Be(BorderStyle.None);
        StyleAt(wb, sheet, "B1").BorderLeft.Style.Should().Be(BorderStyle.None);
        StyleAt(wb, sheet, "B1").BorderTop.Style.Should().Be(BorderStyle.Thin);
        StyleAt(wb, sheet, "C1").BorderRight.Style.Should().Be(BorderStyle.Thin);
    }

    [Fact]
    public void MergeThenUndo_RestoresEachCellsOwnFormatting()
    {
        var (wb, sheet, ctx) = Setup();
        var green = new CellColor(0, 255, 0);
        Put(wb, sheet, "A1", "x", new CellStyle { FillColor = new CellColor(255, 0, 0) });
        Put(wb, sheet, "B1", "y", new CellStyle { FillColor = green });
        var merge = new MergeCellsCommand(sheet.Id, Range(sheet, "A1", "B1"));

        merge.Apply(ctx);
        merge.Revert(ctx);

        StyleAt(wb, sheet, "B1").FillColor.Should().Be(green);
        sheet.GetCell(CellAddress.Parse("B1", sheet.Id))!.Value.Should().Be(new TextValue("y"));
    }
}
