using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionBorderDrawTests
{
    private static readonly CellColor Accent = new(41, 92, 173);

    [Fact]
    public void SetSelectedRangeDrawBorder_DrawGridCarriesSelectedStyleAndColor()
    {
        using var session = CreateTwoByTwoSelection();

        var result = session.SetSelectedRangeDrawBorder(
            BorderDrawMode.DrawGrid,
            BorderStyle.Double,
            Accent);

        result.Success.Should().BeTrue(result.ErrorMessage);
        foreach (var address in session.SelectedRange.AllCells())
        {
            var style = GetStyle(session, address);
            style.BorderTop.Should().Be(new CellBorder(BorderStyle.Double, Accent));
            style.BorderRight.Should().Be(new CellBorder(BorderStyle.Double, Accent));
            style.BorderBottom.Should().Be(new CellBorder(BorderStyle.Double, Accent));
            style.BorderLeft.Should().Be(new CellBorder(BorderStyle.Double, Accent));
        }
    }

    [Fact]
    public void SetSelectedRangeDrawBorder_DrawAppliesOnlyRangeOutline()
    {
        using var session = CreateTwoByTwoSelection();

        var result = session.SetSelectedRangeDrawBorder(
            BorderDrawMode.Draw,
            BorderStyle.Dotted,
            Accent);

        result.Success.Should().BeTrue(result.ErrorMessage);
        var topLeft = GetStyle(session, session.SelectedRange.Start);
        topLeft.BorderTop.Should().Be(new CellBorder(BorderStyle.Dotted, Accent));
        topLeft.BorderLeft.Should().Be(new CellBorder(BorderStyle.Dotted, Accent));
        topLeft.BorderRight.Should().Be(new CellBorder(BorderStyle.None));
        topLeft.BorderBottom.Should().Be(new CellBorder(BorderStyle.None));

        var bottomRight = GetStyle(session, session.SelectedRange.End);
        bottomRight.BorderRight.Should().Be(new CellBorder(BorderStyle.Dotted, Accent));
        bottomRight.BorderBottom.Should().Be(new CellBorder(BorderStyle.Dotted, Accent));
        bottomRight.BorderTop.Should().Be(new CellBorder(BorderStyle.None));
        bottomRight.BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
    }

    [Fact]
    public void SetSelectedRangeDrawBorder_EraseClearsEveryEdge()
    {
        using var session = CreateTwoByTwoSelection();
        session.SetSelectedRangeDrawBorder(BorderDrawMode.DrawGrid, BorderStyle.Thick, Accent)
            .Success.Should().BeTrue();

        var result = session.SetSelectedRangeDrawBorder(BorderDrawMode.Erase);

        result.Success.Should().BeTrue(result.ErrorMessage);
        foreach (var address in session.SelectedRange.AllCells())
        {
            var style = GetStyle(session, address);
            style.BorderTop.Should().Be(new CellBorder(BorderStyle.None));
            style.BorderRight.Should().Be(new CellBorder(BorderStyle.None));
            style.BorderBottom.Should().Be(new CellBorder(BorderStyle.None));
            style.BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        }
    }

    [Fact]
    public void SetSelectedRangeDrawBorder_EraseAlsoClearsNeighbourFacingEdges()
    {
        using var session = CreateTwoByTwoSelection();
        var sheetId = session.ActiveSheet.Id;
        // Outline drawn from outside: C1's left edge and A3's top edge face the A1:B2 block.
        session.SelectRange(new GridRange(new CellAddress(sheetId, 1, 3), new CellAddress(sheetId, 3, 3)));
        session.SetSelectedRangeDrawBorder(BorderDrawMode.DrawGrid, BorderStyle.Thin, Accent).Success.Should().BeTrue();
        session.SelectRange(new GridRange(new CellAddress(sheetId, 3, 1), new CellAddress(sheetId, 3, 2)));
        session.SetSelectedRangeDrawBorder(BorderDrawMode.DrawGrid, BorderStyle.Thin, Accent).Success.Should().BeTrue();
        session.SelectRange(new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 2, 2)));

        session.SetSelectedRangeDrawBorder(BorderDrawMode.Erase).Success.Should().BeTrue();

        GetStyle(session, new CellAddress(sheetId, 1, 3)).BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        GetStyle(session, new CellAddress(sheetId, 2, 3)).BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        GetStyle(session, new CellAddress(sheetId, 3, 1)).BorderTop.Should().Be(new CellBorder(BorderStyle.None));
        // Edges not facing the erased block stay.
        GetStyle(session, new CellAddress(sheetId, 1, 3)).BorderRight.Should().Be(new CellBorder(BorderStyle.Thin, Accent));
        GetStyle(session, new CellAddress(sheetId, 3, 3)).BorderLeft.Should().Be(new CellBorder(BorderStyle.Thin, Accent));
    }

    [Fact]
    public void SetCellEdgeDrawBorder_DrawsSharedGridlineOnBothCells()
    {
        using var session = CreateTwoByTwoSelection();
        var sheetId = session.ActiveSheet.Id;
        var b2 = new CellAddress(sheetId, 2, 2);
        session.SelectRange(new GridRange(b2, b2));

        session.SetCellEdgeDrawBorder(b2, Core.Commands.BorderEdge.Top, BorderDrawMode.Draw, BorderStyle.Medium, Accent)
            .Success.Should().BeTrue();

        var style = GetStyle(session, b2);
        style.BorderTop.Should().Be(new CellBorder(BorderStyle.Medium, Accent));
        style.BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        style.BorderBottom.Should().Be(new CellBorder(BorderStyle.None));
        GetStyle(session, new CellAddress(sheetId, 1, 2)).BorderBottom.Should().Be(new CellBorder(BorderStyle.Medium, Accent));
    }

    [Fact]
    public void SetCellEdgeDrawBorder_EraseRemovesOnlyThatGridline()
    {
        using var session = CreateTwoByTwoSelection();
        session.SetSelectedRangeDrawBorder(BorderDrawMode.DrawGrid, BorderStyle.Thin, Accent).Success.Should().BeTrue();
        var sheetId = session.ActiveSheet.Id;
        var a1 = new CellAddress(sheetId, 1, 1);

        session.SetCellEdgeDrawBorder(a1, Core.Commands.BorderEdge.Right, BorderDrawMode.Erase)
            .Success.Should().BeTrue();

        GetStyle(session, a1).BorderRight.Should().Be(new CellBorder(BorderStyle.None));
        GetStyle(session, a1).BorderBottom.Should().Be(new CellBorder(BorderStyle.Thin, Accent));
        GetStyle(session, new CellAddress(sheetId, 1, 2)).BorderLeft.Should().Be(new CellBorder(BorderStyle.None));
        GetStyle(session, new CellAddress(sheetId, 1, 2)).BorderRight.Should().Be(new CellBorder(BorderStyle.Thin, Accent));
    }

    [Fact]
    public void SetCellEdgeDrawBorder_SheetEdgeHasNoNeighbour()
    {
        using var session = CreateTwoByTwoSelection();
        var a1 = new CellAddress(session.ActiveSheet.Id, 1, 1);

        session.SetCellEdgeDrawBorder(a1, Core.Commands.BorderEdge.Top, BorderDrawMode.Draw, BorderStyle.Thin, Accent)
            .Success.Should().BeTrue();

        GetStyle(session, a1).BorderTop.Should().Be(new CellBorder(BorderStyle.Thin, Accent));
    }

    [Fact]
    public void SetSelectedRangeDrawBorder_RejectsInactiveMode()
    {
        using var session = CreateTwoByTwoSelection();

        var act = () => session.SetSelectedRangeDrawBorder(BorderDrawMode.None);

        act.Should().Throw<ArgumentException>()
            .WithParameterName("mode");
    }

    private static WorkbookSession CreateTwoByTwoSelection()
    {
        var session = new WorkbookSessionFactory().CreateNew(viewportHeight: 240, viewportWidth: 320);
        var sheetId = session.ActiveSheet.Id;
        session.SelectRange(new GridRange(
            new CellAddress(sheetId, 1, 1),
            new CellAddress(sheetId, 2, 2)));
        return session;
    }

    private static CellStyle GetStyle(WorkbookSession session, CellAddress address)
    {
        var styleId = session.ActiveSheet.GetCell(address)?.StyleId ??
            session.ActiveSheet.GetStyleOnly(address.Row, address.Col) ??
            StyleId.Default;
        return session.Workbook.GetStyle(styleId);
    }
}
