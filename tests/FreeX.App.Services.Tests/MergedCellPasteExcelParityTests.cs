using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Pastes, cuts and array formulas over a merged cell, each run in Excel through COM on the
/// same sheet (A1:C5 data, B3:C3 merged, src1/src2 in E1:E2) and compared with FreeX.
/// </summary>
public sealed class MergedCellPasteExcelParityTests
{
    [Fact]
    public void PastingCellsThatCoverAWholeMerge_ReplacesTheMerge()
    {
        using var session = CreateSession(out var sheet);

        CopyPaste(session, sheet.Id, "A2:C2", "A3", cut: false).Success.Should().BeTrue();

        sheet.MergedRegions.Should().BeEmpty();
        Row(sheet, 3).Should().Be("b,2,x");

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.MergedRegions.Should().Equal(GridRange.Parse("B3:C3", sheet.Id));
        Row(sheet, 3).Should().Be("a,3,");
    }

    [Fact]
    public void PastingValuesOverAWholeMerge_IsRefused()
    {
        using var session = CreateSession(out var sheet);
        session.SelectRange(GridRange.Parse("A2:C2", sheet.Id));
        var copied = session.TryCopySelectedRangeText();
        session.SelectCell(CellAddress.Parse("A3", sheet.Id));

        var result = session.PasteSpecialClipboardAtActiveCell(copied.Text, PasteCellsMode.Values, default, clipboardMarker: copied.ClipboardMarker);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("To do this, all the merged cells need to be the same size.");
        Row(sheet, 3).Should().Be("a,3,");
    }

    [Fact]
    public void PastingOverPartOfAMerge_IsRefusedInsteadOfDroppingValues()
    {
        using var session = CreateSession(out var sheet);

        var result = CopyPaste(session, sheet.Id, "E1:E2", "C2", cut: false);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("We can't do that to a merged cell.");
        Row(sheet, 2).Should().Be("b,2,x");
    }

    [Fact]
    public void PastingAMergedBlockOntoTheSameShapedMerge_StillWorks()
    {
        using var session = CreateSession(out var sheet);
        session.ExecuteCommandPreservingSelection(new MergeCellsCommand(sheet.Id, GridRange.Parse("B5:C5", sheet.Id)));

        session.SelectRange(GridRange.Parse("B5:C5", sheet.Id));
        var copied = session.TryCopySelectedRangeText();
        session.SelectCell(CellAddress.Parse("B3", sheet.Id));
        session.PasteSpecialClipboardAtActiveCell(copied.Text, PasteCellsMode.Values, default, clipboardMarker: copied.ClipboardMarker)
            .Success.Should().BeTrue();

        sheet.MergedRegions.Should().Contain(GridRange.Parse("B3:C3", sheet.Id));
    }

    [Theory]
    [InlineData("A2:C2", "A3", ",,", "b,2,x")]
    [InlineData("E1:E1", "C3", "b,2,x", "a,3,src1")]
    public void CuttingOntoAMerge_UnmergesItAndMovesTheCells(string from, string to, string row2, string row3)
    {
        using var session = CreateSession(out var sheet);

        CopyPaste(session, sheet.Id, from, to, cut: true).Success.Should().BeTrue();

        sheet.MergedRegions.Should().BeEmpty();
        Row(sheet, 2).Should().Be(row2);
        Row(sheet, 3).Should().Be(row3);

        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.MergedRegions.Should().Equal(GridRange.Parse("B3:C3", sheet.Id));
        Row(sheet, 3).Should().Be("a,3,");
    }

    [Fact]
    public void CuttingPartOfAMerge_IsStillRefused()
    {
        using var session = CreateSession(out var sheet);

        CopyPaste(session, sheet.Id, "B3:B3", "E5", cut: true).Success.Should().BeFalse();

        sheet.MergedRegions.Should().Equal(GridRange.Parse("B3:C3", sheet.Id));
    }

    [Theory]
    [InlineData("B3:C3")]
    [InlineData("B3:C4")]
    [InlineData("A3:B3")]
    public void AnArrayFormulaOverMergedCells_IsRefused(string range)
    {
        using var session = CreateSession(out var sheet);
        session.SelectRange(GridRange.Parse(range, sheet.Id));

        var result = session.CommitArrayFormulaAcrossSelection("=1");

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("Array formulas are not valid in merged cells.");
        Row(sheet, 3).Should().Be("a,3,");
    }

    private static WorkbookCellEditResult CopyPaste(WorkbookSession session, SheetId id, string from, string to, bool cut)
    {
        session.SelectRange(GridRange.Parse(from, id));
        var copied = cut ? session.TryCutSelectedRangeText() : session.TryCopySelectedRangeText();
        copied.Success.Should().BeTrue();
        session.SelectCell(CellAddress.Parse(to, id));
        return session.PasteClipboardTextAtActiveCell(copied.Text, clipboardMarker: copied.ClipboardMarker);
    }

    private static string Row(Sheet sheet, uint row) =>
        string.Join(",", Enumerable.Range(1, 3).Select(col => sheet.GetValue(row, (uint)col) switch
        {
            TextValue text => text.Value,
            NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => "",
        }));

    private static WorkbookSession CreateSession(out Sheet sheet)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var id = sheet.Id;
        object[][] rows = [["Name", "Score", "Note"], ["b", 2.0, "x"], ["a", 3.0, "y"], ["c", 1.0, "z"], ["a", 3.0, "y"]];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                sheet.SetCell(
                    new CellAddress(id, (uint)r + 1, (uint)c + 1),
                    rows[r][c] is double number ? new NumberValue(number) : new TextValue((string)rows[r][c]));
            }
        }

        sheet.SetCell(CellAddress.Parse("E1", id), new TextValue("src1"));
        sheet.SetCell(CellAddress.Parse("E2", id), new TextValue("src2"));
        session.ExecuteCommandPreservingSelection(new MergeCellsCommand(id, GridRange.Parse("B3:C3", id))).Success.Should().BeTrue();
        return session;
    }
}
