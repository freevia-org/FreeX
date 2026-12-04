using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Excel keeps one border per shared cell edge (probed through COM): setting B1's left border also
/// sets A1's right border, the last write wins whatever the weights, and clearing one side clears
/// the other.
/// </summary>
public sealed class BorderSharedEdgeExcelParityTests
{
    private static (Workbook wb, Sheet sheet, ICommandContext ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (wb, sheet, new TestCommandContext(wb));
    }

    private static CellStyle StyleAt(Workbook wb, Sheet sheet, uint row, uint col)
    {
        var id = sheet.GetCell(row, col)?.StyleId ?? sheet.GetStyleOnly(row, col) ?? StyleId.Default;
        return wb.GetStyle(id);
    }

    private static void Apply(Sheet sheet, ICommandContext ctx, string cell, StyleDiff diff)
    {
        var address = CellAddress.Parse(cell, sheet.Id);
        new ApplyStyleCommand(sheet.Id, new GridRange(address, address), diff).Apply(ctx);
    }

    private static readonly CellBorder Thin = new(BorderStyle.Thin, CellColor.Black);
    private static readonly CellBorder Thick = new(BorderStyle.Thick, CellColor.Black);
    private static readonly CellBorder None = new(BorderStyle.None, CellColor.Black);

    [Fact]
    public void SettingALeftBorder_AlsoSetsTheNeighboursRightBorder()
    {
        var (wb, sheet, ctx) = Setup();

        Apply(sheet, ctx, "B1", new StyleDiff(BorderLeft: Thick));

        StyleAt(wb, sheet, 1, 1).BorderRight.Style.Should().Be(BorderStyle.Thick);
        StyleAt(wb, sheet, 1, 2).BorderLeft.Style.Should().Be(BorderStyle.Thick);
    }

    [Fact]
    public void LastWriteWinsOnASharedEdge_EvenWhenThinnerThanTheExistingLine()
    {
        var (wb, sheet, ctx) = Setup();
        Apply(sheet, ctx, "B1", new StyleDiff(BorderLeft: Thick));

        Apply(sheet, ctx, "A1", new StyleDiff(BorderRight: Thin));

        StyleAt(wb, sheet, 1, 1).BorderRight.Style.Should().Be(BorderStyle.Thin);
        StyleAt(wb, sheet, 1, 2).BorderLeft.Style.Should().Be(BorderStyle.Thin);
    }

    [Fact]
    public void ClearingOneSideOfASharedEdge_ClearsTheOtherSide()
    {
        var (wb, sheet, ctx) = Setup();
        Apply(sheet, ctx, "A1", new StyleDiff(BorderRight: Thin));

        Apply(sheet, ctx, "B1", new StyleDiff(BorderLeft: None));

        StyleAt(wb, sheet, 1, 1).BorderRight.Style.Should().Be(BorderStyle.None);
        StyleAt(wb, sheet, 1, 2).BorderLeft.Style.Should().Be(BorderStyle.None);
    }

    [Fact]
    public void TopAndBottomEdges_UpdateTheCellsAboveAndBelow()
    {
        var (wb, sheet, ctx) = Setup();

        Apply(sheet, ctx, "C3", new StyleDiff(BorderTop: Thick, BorderBottom: Thin));

        StyleAt(wb, sheet, 2, 3).BorderBottom.Style.Should().Be(BorderStyle.Thick);
        StyleAt(wb, sheet, 4, 3).BorderTop.Style.Should().Be(BorderStyle.Thin);
    }

    [Fact]
    public void UndoRestoresTheNeighbourEdge()
    {
        var (wb, sheet, ctx) = Setup();
        var address = CellAddress.Parse("B1", sheet.Id);
        var cmd = new ApplyStyleCommand(sheet.Id, new GridRange(address, address), new StyleDiff(BorderLeft: Thick));

        cmd.Apply(ctx);
        cmd.Revert(ctx);

        StyleAt(wb, sheet, 1, 1).BorderRight.Style.Should().Be(BorderStyle.None);
        StyleAt(wb, sheet, 1, 2).BorderLeft.Style.Should().Be(BorderStyle.None);
    }
}
