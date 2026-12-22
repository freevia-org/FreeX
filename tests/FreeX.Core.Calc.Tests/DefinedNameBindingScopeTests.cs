using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class DefinedNameBindingScopeTests
{
    [Fact]
    public void IndirectInsideGlobalFormula_ResolvesTextInCallingSheet()
    {
        var workbook = new Workbook("Book");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var globalValue = new CellAddress(first.Id, 1, 1);
        var localValue = new CellAddress(second.Id, 1, 1);
        var output = new CellAddress(second.Id, 1, 2);
        first.SetCell(globalValue, new NumberValue(10));
        second.SetCell(localValue, new NumberValue(30));
        workbook.DefineNamedRange("Rate", new GridRange(globalValue, globalValue));
        workbook.NamedFormulas["Calc"] = "INDIRECT(\"Rate\")";
        workbook.DefineNamedRange("Rate", new GridRange(localValue, localValue), metadata: null, scopeSheetId: second.Id);
        second.SetFormula(output, "Calc");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        engine.RebuildFormulaDependencies(workbook);
        engine.Recalculate(workbook, [output]);
        second.GetValue(output).Should().Be(new NumberValue(30));
    }

    [Fact]
    public void GlobalReferenceFormula_UsesGlobalRangeForReferenceFunctions()
    {
        var workbook = new Workbook("Book");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var globalValue = new CellAddress(first.Id, 4, 1);
        var localValue = new CellAddress(second.Id, 9, 1);
        var output = new CellAddress(second.Id, 1, 2);
        var countOutput = new CellAddress(second.Id, 1, 4);
        first.SetCell(globalValue, new NumberValue(10));
        second.SetCell(localValue, new NumberValue(30));
        workbook.DefineNamedRange("Rate", new GridRange(globalValue, new CellAddress(first.Id, 6, 1)));
        workbook.NamedFormulas["Alias"] = "Rate";
        workbook.DefineNamedRange("Rate", new GridRange(localValue, new CellAddress(second.Id, 12, 1)), metadata: null, scopeSheetId: second.Id);
        second.SetFormula(output, "ROW(Alias)");
        second.SetFormula(countOutput, "ROWS(Alias)");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        engine.RebuildFormulaDependencies(workbook);
        engine.Recalculate(workbook, [output, countOutput]);
        second.GetValue(output).Should().Be(new NumberValue(4));
        second.GetValue(countOutput).Should().Be(new NumberValue(3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Formula_UsesGlobalNameEvenWhenCallerHasLocalName(bool scopedFormula)
    {
        var workbook = new Workbook("Book");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var globalValue = new CellAddress(first.Id, 1, 1);
        var localValue = new CellAddress(second.Id, 1, 1);
        var output = new CellAddress(second.Id, 2, 2);
        var sumOutput = new CellAddress(second.Id, 3, 2);
        var letOutput = new CellAddress(second.Id, 4, 2);
        first.SetCell(globalValue, new NumberValue(10));
        second.SetCell(localValue, new NumberValue(30));
        workbook.DefineNamedRange("Rate", new GridRange(globalValue, globalValue));
        if (scopedFormula)
            workbook.DefineNamedFormula("Calc", "Rate*2", second.Id);
        else
            workbook.NamedFormulas["Calc"] = "Rate*2";
        workbook.DefineNamedRange("Rate", new GridRange(localValue, localValue), metadata: null, scopeSheetId: second.Id);
        second.SetFormula(output, "Calc");
        second.SetFormula(sumOutput, "SUM(Calc)");
        second.SetFormula(letOutput, "LET(Rate,99,Calc)");
        var engine = new RecalcEngine(new DependencyGraph(), new FormulaEvaluator());
        engine.RebuildFormulaDependencies(workbook);
        engine.Recalculate(workbook, [output, sumOutput, letOutput]);
        second.GetValue(output).Should().Be(new NumberValue(20));
        second.GetValue(sumOutput).Should().Be(new NumberValue(20));
        second.GetValue(letOutput).Should().Be(new NumberValue(20));

        first.SetCell(globalValue, new NumberValue(12));
        engine.Recalculate(workbook, [globalValue]);
        second.GetValue(output).Should().Be(new NumberValue(24));
        second.GetValue(sumOutput).Should().Be(new NumberValue(24));
        second.GetValue(letOutput).Should().Be(new NumberValue(24));
    }
}
