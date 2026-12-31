using System.Windows;
using FluentAssertions;
using FreeX.App.UI;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class DataValidationActiveCellTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReverseSelection_UsesActiveRuleForMatchingChangesAndClear(bool clear)
    {
        StaTestRunner.Run(() =>
        {
            var window = CreateWindow();
            try
            {
                var workbook = window.Session.Workbook;
                var sheet = workbook.GetSheetAt(0);
                CellAddress Cell(uint row, uint col) => new(sheet.Id, row, col);
                GridRange Single(uint row, uint col) => new(Cell(row, col), Cell(row, col));

                var topRule = new DataValidation
                {
                    AppliesTo = Single(2, 2), Type = DvType.WholeNumber, Formula1 = "1", Formula2 = "10"
                };
                var activeRule = new DataValidation
                {
                    AppliesTo = Single(4, 2), Type = DvType.List, Formula1 = "X,Y"
                };
                var matchingList = activeRule.CloneForRanges(Single(4, 4), [], Guid.NewGuid());
                var matchingNumber = topRule.CloneForRanges(Single(2, 5), [], Guid.NewGuid());
                sheet.DataValidations.Add(topRule);
                sheet.DataValidations.Add(activeRule);
                sheet.DataValidations.Add(matchingList);
                sheet.DataValidations.Add(matchingNumber);

                var range = new GridRange(Cell(4, 2), Cell(2, 2));
                window.SetSelectionRange(range, Cell(4, 2));
                var rule = window.ResolveDataValidationDialogRule(sheet, range);
                rule.Should().BeSameAs(activeRule);

                var command = clear
                    ? window.CreateClearMatchingDataValidationCommand(sheet.Id, range, rule!)
                    : window.CreateDataValidationCommand(sheet.Id, new DataValidation
                    {
                        AppliesTo = range, Type = DvType.List, Formula1 = "X,Y,Z"
                    }, rule, applyToSameSettings: true);
                var context = new TestCommandContext(workbook);
                command.Apply(context).Success.Should().BeTrue();

                DataValidationService.GetApplicable(sheet, Cell(4, 4)).SingleOrDefault()?.Formula1
                    .Should().Be(clear ? null : "X,Y,Z");
                DataValidationService.GetApplicable(sheet, Cell(2, 5)).Single().Formula1.Should().Be("1");

                command.Revert(context);
                DataValidationService.GetApplicable(sheet, Cell(4, 4)).Single().Formula1.Should().Be("X,Y");
                DataValidationService.GetApplicable(sheet, Cell(2, 2)).Single().Formula1.Should().Be("1");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void DialogRule_UsesNoRuleAtActiveCellAndFallsBackForStaleAnchor()
    {
        StaTestRunner.Run(() =>
        {
            var window = CreateWindow();
            try
            {
                var sheet = window.Session.Workbook.GetSheetAt(0);
                var start = new CellAddress(sheet.Id, 2, 2);
                var end = new CellAddress(sheet.Id, 4, 2);
                var range = new GridRange(start, end);
                var rule = new DataValidation { AppliesTo = new GridRange(start, start), Type = DvType.List, Formula1 = "A,B" };
                sheet.DataValidations.Add(rule);
                window.SetSelectionRange(range, end);
                window.ResolveDataValidationDialogRule(sheet, range).Should().BeNull();

                var grid = (GridView)window.FindName("SheetGrid");
                grid.ActiveCell = new CellAddress(sheet.Id, 9, 2);
                window.ResolveDataValidationDialogRule(sheet, range).Should().BeSameAs(rule);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static MainWindow CreateWindow()
    {
        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1");
        var workbookRef = new WorkbookRef { Current = workbook };
        return new MainWindow(
            NullLogger<MainWindow>.Instance,
            new ViewportService(),
            new CommandBus(_ => new TestCommandContext(workbookRef.Current)),
            new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()),
            [], workbookRef, workbook, NullUserMessageService.Instance)
        {
            WindowState = WindowState.Normal,
            Width = 1280,
            Height = 720
        };
    }
}
