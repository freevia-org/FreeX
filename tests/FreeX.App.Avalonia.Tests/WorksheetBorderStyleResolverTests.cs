using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorksheetBorderStyleResolverTests
{
    [Fact]
    public void ConditionalEdgesOverrideOnlyMatchingEdgesAndCells()
    {
        var workbook = new Workbook("Borders");
        var sheet = workbook.AddSheet("Sheet1");
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var b1 = new CellAddress(sheet.Id, 1, 2);
        var red = new CellBorder(BorderStyle.Thin, new CellColor(220, 20, 20));
        var blue = new CellBorder(BorderStyle.Thick, new CellColor(20, 40, 220));
        var style = workbook.RegisterStyle(new CellStyle { BorderTop = red, BorderBottom = red });
        sheet.SetCell(a1, new NumberValue(0));
        sheet.SetCell(b1, new NumberValue(5));
        sheet.GetCell(a1)!.StyleId = style;
        sheet.GetCell(b1)!.StyleId = style;
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "1",
            AppliesTo = new GridRange(a1, b1), FormatIfTrue = new CellStyle { BorderTop = blue }
        });

        var resolver = new WorksheetBorderStyleResolver(sheet, workbook);
        Assert.Equal(red, resolver.Resolve(1, 1)!.BorderTop);
        Assert.Equal(blue, resolver.Resolve(1, 2)!.BorderTop);
        Assert.Equal(red, resolver.Resolve(1, 2)!.BorderBottom);
        Assert.Equal(red, workbook.GetStyle(style).BorderTop);
    }

    [Fact]
    public void ConditionalDiagonalsOverrideOnlySpecifiedDirections()
    {
        var workbook = new Workbook("Borders");
        var sheet = workbook.AddSheet("Sheet1");
        var target = new CellAddress(sheet.Id, 1, 1);
        var red = new CellBorder(BorderStyle.Thin, new CellColor(220, 20, 20));
        var blue = new CellBorder(BorderStyle.Thick, new CellColor(20, 40, 220));
        sheet.SetCell(target, new NumberValue(5));
        sheet.GetCell(target)!.StyleId = workbook.RegisterStyle(new CellStyle { BorderDiagonalUp = red });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "1",
            AppliesTo = new GridRange(target, target), FormatIfTrue = new CellStyle { BorderDiagonalDown = blue }
        });

        var resolved = new WorksheetBorderStyleResolver(sheet, workbook).Resolve(1, 1)!;
        Assert.Equal(blue, resolved.BorderDiagonalDown);
        Assert.Equal(red, resolved.BorderDiagonalUp);
    }

    [Fact]
    public void StyleOnlyCellsRetainTheirBorders()
    {
        var workbook = new Workbook("Borders");
        var sheet = workbook.AddSheet("Sheet1");
        var border = new CellBorder(BorderStyle.Dotted, new CellColor(10, 20, 30));
        sheet.SetStyleOnly(2, 3, workbook.RegisterStyle(new CellStyle { BorderRight = border }));
        Assert.Equal(border, new WorksheetBorderStyleResolver(sheet, workbook).Resolve(2, 3)!.BorderRight);
    }

    [Fact]
    public void PopulatedCellsUseInheritedBordersUnlessExplicitlyFormatted()
    {
        var workbook = new Workbook("Borders");
        var sheet = workbook.AddSheet("Sheet1");
        var border = new CellBorder(BorderStyle.Dotted, new CellColor(10, 20, 30));
        var inherited = workbook.RegisterStyle(new CellStyle { BorderRight = border });
        var explicitStyle = workbook.RegisterStyle(new CellStyle { Bold = true });
        sheet.RowStyles[2] = inherited;
        var address = new CellAddress(sheet.Id, 2, 3);
        sheet.SetCell(address, new NumberValue(1));
        var resolver = new WorksheetBorderStyleResolver(sheet, workbook);
        Assert.Equal(border, resolver.Resolve(2, 3)!.BorderRight);
        sheet.GetCell(address)!.StyleId = explicitStyle;
        Assert.Equal(BorderStyle.None, resolver.Resolve(2, 3)!.BorderRight.Style);
    }
}
