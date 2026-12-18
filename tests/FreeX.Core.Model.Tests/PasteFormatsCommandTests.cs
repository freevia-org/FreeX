using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Model.Tests;

public sealed class PasteFormatsCommandTests
{
    [Fact]
    public void PasteFormats_PreservesLiveSpillAndRestoresBlankInheritance()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 2, 1);
        var blank = new CellAddress(sheet.Id, 3, 1);
        sheet.SetFormula(anchor, "SEQUENCE(2)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new NumberValue(1) }, { new NumberValue(2) } }));
        var bold = workbook.RegisterStyle(new CellStyle { Bold = true });
        var italic = workbook.RegisterStyle(new CellStyle { Italic = true });
        sheet.RowStyles[3] = bold;
        var context = new TestCommandContext(workbook);
        var command = new PasteFormatsCommand(sheet.Id, [(anchor, italic), (member, italic), (blank, italic)]);

        command.Apply(context).Success.Should().BeTrue();
        sheet.GetCell(anchor)!.FormulaText.Should().Be("SEQUENCE(2)");
        sheet.GetValue(member).Should().Be(new NumberValue(2));
        sheet.GetCell(member).Should().BeNull();
        sheet.GetCell(blank).Should().BeNull();
        sheet.GetStyleOnly(member.Row, member.Col).Should().Be(italic);
        command.Revert(context);
        sheet.GetValue(member).Should().Be(new NumberValue(2));
        sheet.GetStyleOnly(member.Row, member.Col).Should().BeNull();
        sheet.StyleOnlyCellCount.Should().Be(0);
        sheet.RowStyles[3] = italic;
        sheet.GetStyleOnly(blank.Row, blank.Col).Should().Be(italic);
    }

    [Fact]
    public void PasteFormatsCommand_ReplacesOnlyStyleAndUndoRestores()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);

        var oldStyle = wb.RegisterStyle(new CellStyle { Bold = true });
        var newStyle = wb.RegisterStyle(new CellStyle { Italic = true });
        var cell = Cell.FromFormula("A1+B1");
        cell.Value = new NumberValue(12);
        cell.StyleId = oldStyle;
        sheet.SetCell(addr, cell);

        var command = new PasteFormatsCommand(sheet.Id, [(addr, newStyle)]);

        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetCell(addr)!.StyleId.Should().Be(newStyle);
        sheet.GetCell(addr)!.FormulaText.Should().Be("A1+B1");
        sheet.GetCell(addr)!.Value.Should().Be(new NumberValue(12));

        command.Revert(ctx);

        sheet.GetCell(addr)!.StyleId.Should().Be(oldStyle);
        sheet.GetCell(addr)!.FormulaText.Should().Be("A1+B1");
        sheet.GetCell(addr)!.Value.Should().Be(new NumberValue(12));
    }

    [Fact]
    public void PasteFormatsCommand_RejectsProtectedSheetWithoutFormatCellsPermission()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        var style = wb.RegisterStyle(new CellStyle { Italic = true });
        sheet.IsProtected = true;

        var outcome = new PasteFormatsCommand(sheet.Id, [(addr, style)]).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("protected");
        sheet.GetCell(addr).Should().BeNull();
    }

    [Fact]
    public void PasteFormatsCommand_AllowsProtectedSheetWithFormatCellsPermission()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var addr = new CellAddress(sheet.Id, 1, 1);
        var style = wb.RegisterStyle(new CellStyle { Italic = true });
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);

        var outcome = new PasteFormatsCommand(sheet.Id, [(addr, style)]).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.GetStyleOnly(addr.Row, addr.Col).Should().Be(style);
    }

}
