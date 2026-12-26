using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class ViewportSpillMembersTests
{
    [Fact]
    public void ClearFormattedSpillMember_PreservesSpillValueAndFormatThroughUndo()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 2, 1);
        sheet.SetFormula(anchor, "SEQUENCE(3)");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        engine.RebuildFormulaDependencies(workbook);
        engine.Recalculate(workbook, [anchor]);
        var context = new TestCommandContext(workbook);
        new ApplyStyleCommand(sheet.Id, new GridRange(member, member), new StyleDiff(NumberFormat: "0.00"))
            .Apply(context).Success.Should().BeTrue();
        var style = sheet.GetStyleOnly(member.Row, member.Col);
        var clear = new ClearContentsCommand(sheet.Id, new GridRange(member, member));

        clear.Apply(context).Success.Should().BeTrue();
        engine.Recalculate(workbook, [member]);
        sheet.GetValue(member).Should().Be(new NumberValue(2));
        sheet.GetStyleOnly(member.Row, member.Col).Should().Be(style);
        clear.Revert(context);
        engine.Recalculate(workbook, [member]);
        sheet.GetValue(member).Should().Be(new NumberValue(2));
        sheet.GetStyleOnly(member.Row, member.Col).Should().Be(style);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StyleUndo_PreservesLiveSpillAndDisplayedValues(bool grouped)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var other = workbook.AddSheet("Sheet2");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 2, 1);
        sheet.SetFormula(anchor, "SEQUENCE(2)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new NumberValue(1) }, { new NumberValue(0.75) } }));
        var range = new GridRange(anchor, member);
        var diff = new StyleDiff(NumberFormat: "0%");
        IWorkbookCommand command = grouped
            ? new GroupedApplyStyleCommand([sheet.Id, other.Id], range, diff)
            : new ApplyStyleCommand(sheet.Id, range, diff);
        var context = new TestCommandContext(workbook);
        var viewport = new ViewportService();

        command.Apply(context).Success.Should().BeTrue();
        viewport.ResolveDisplayCell(workbook, member)!.Value.DisplayText.Should().Be("75%");
        command.Revert(context);
        viewport.ResolveDisplayCell(workbook, member)!.Value.DisplayText.Should().Be("0.75");
        sheet.GetValue(member).Should().Be(new NumberValue(0.75));
        sheet.GetCell(member).Should().BeNull();
    }

    [Fact]
    public void PasteFormats_UpdatesDisplayedSpillTextAndUndoRestoresIt()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 2, 1);
        sheet.SetFormula(anchor, "SEQUENCE(2)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new NumberValue(1) }, { new NumberValue(0.75) } }));
        var percent = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" });
        var context = new TestCommandContext(workbook);
        var command = new PasteFormatsCommand(sheet.Id, [(anchor, percent), (member, percent)]);
        var viewport = new ViewportService();

        command.Apply(context).Success.Should().BeTrue();
        viewport.ResolveDisplayCell(workbook, member)!.Value.DisplayText.Should().Be("75%");
        sheet.GetCell(member).Should().BeNull();
        command.Revert(context);
        viewport.ResolveDisplayCell(workbook, member)!.Value.DisplayText.Should().Be("0.75");
        sheet.GetCell(anchor)!.FormulaText.Should().Be("SEQUENCE(2)");
    }

    [Fact]
    public void SplitPaneProjectsSpillMembersInPinnedCells()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetFormula(anchor, "SEQUENCE(2,2)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
        {
            { new NumberValue(1), new NumberValue(2) },
            { new NumberValue(3), new NumberValue(4) }
        }));
        sheet.SplitRow = 3;
        sheet.SplitColumn = 3;

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(10, 10, 100, 300));
        var member = viewport.SplitPanes!.Cells.Single(cell => cell.Row == 2 && cell.Col == 2);
        member.DisplayText.Should().Be("4");
        member.RawValue.Should().Be(new NumberValue(4));
    }

    [Fact]
    public void ChartDataProjectsFormattedSpillMembersFromAnotherSheet()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var source = workbook.AddSheet("Source");
        var anchor = new CellAddress(source.Id, 1, 1);
        source.SetFormula(anchor, "SEQUENCE(2)");
        source.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
        {
            { new NumberValue(1) }, { new NumberValue(0.75) }
        }));
        source.SetStyleOnly(2, 1, workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" }));
        sheet.Charts.Add(new ChartModel { DataRange = new GridRange(anchor, new CellAddress(source.Id, 2, 1)) });

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 100, 300));
        var member = viewport.ChartDataCells.Single(cell => cell.Row == 2 && cell.Col == 1);
        member.RawValue.Should().Be(new NumberValue(0.75));
        member.DisplayText.Should().Be("75%");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ViewportProjectsSpillMembersInSparseAndDensePaths(bool styled)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 2, 1);
        sheet.SetFormula(anchor, "SEQUENCE(3)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
        {
            { new NumberValue(1) }, { new NumberValue(0.75) }, { new NumberValue(3) }
        }));
        if (styled)
            sheet.SetStyleOnly(2, 1, workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" }));
        sheet.HiddenRows.Add(3);

        var service = new ViewportService();
        var viewport = service.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));
        var displayed = viewport.Cells.Single(cell => cell.Row == 2 && cell.Col == 1);
        displayed.RawValue.Should().Be(new NumberValue(0.75));
        displayed.DisplayText.Should().Be(styled ? "75%" : "0.75");
        viewport.Cells.Should().NotContain(cell => cell.Row == 3 && cell.Col == 1);
        service.ResolveDisplayCell(workbook, member)!.Value.DisplayText.Should().Be(displayed.DisplayText);
        sheet.GetCell(member).Should().BeNull("spill projection must not write a stored cell");
    }
}
