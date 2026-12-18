using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class FormulaEvaluationSummaryServiceTests
{
    [Fact]
    public void GetSummary_ReturnsFormulaAndCurrentValueForFormulaCell()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell
        {
            FormulaText = "B1*2",
            Value = new NumberValue(10)
        });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address);

        summary.Should().NotBeNull();
        summary!.FormulaText.Should().Be("=B1*2");
        summary.ValueText.Should().Be("10");
    }

    [Fact]
    public void GetSummary_ReturnsEvaluationStepsForReferencesAndExpressions()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(5));
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell
        {
            FormulaText = "B1*2",
            Value = new NumberValue(10)
        });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address);

        summary.Should().NotBeNull();
        summary!.Steps.Select(step => (step.Expression, step.ValueText))
            .Should().Equal(("B1", "5"), ("2", "2"), ("B1*2", "10"));
    }

    [Fact]
    public void FormulaEvaluationSession_StepsForwardAndBackwardThroughSummary()
    {
        var summary = new FormulaEvaluationSummary(
            new SheetId(Guid.NewGuid()),
            "Sheet1",
            new CellAddress(new SheetId(Guid.NewGuid()), 1, 1),
            "=B1*2",
            "10",
            [
                new FormulaEvaluationStep("B1", "5"),
                new FormulaEvaluationStep("2", "2"),
                new FormulaEvaluationStep("B1*2", "10")
            ]);

        var session = FormulaEvaluationSession.Start(summary);

        session.CurrentStep.Should().Be(summary.Steps[0]);
        session.CurrentStepNumber.Should().Be(1);
        session.CanMovePrevious.Should().BeFalse();
        session.CanMoveNext.Should().BeTrue();

        session.MoveNext().Should().BeTrue();
        session.CurrentStep.Should().Be(summary.Steps[1]);
        session.CurrentStepNumber.Should().Be(2);
        session.CanMovePrevious.Should().BeTrue();

        session.MovePrevious().Should().BeTrue();
        session.CurrentStep.Should().Be(summary.Steps[0]);
    }

    [Fact]
    public void FormulaEvaluationSession_ExposesCurrentFormulaHighlight()
    {
        var summary = new FormulaEvaluationSummary(
            new SheetId(Guid.NewGuid()),
            "Sheet1",
            new CellAddress(new SheetId(Guid.NewGuid()), 1, 1),
            "=B1*2",
            "10",
            [
                new FormulaEvaluationStep("B1", "5"),
                new FormulaEvaluationStep("2", "2"),
                new FormulaEvaluationStep("B1*2", "10")
            ]);

        var session = FormulaEvaluationSession.Start(summary);

        session.CurrentHighlight.Should().Be(new FormulaEvaluationHighlight("=", "B1", "*2"));

        session.MoveNext();

        session.CurrentHighlight.Should().Be(new FormulaEvaluationHighlight("=B1*", "2", ""));
    }

    [Fact]
    public void FormulaEvaluationSession_StepOutMovesToContainingExpression()
    {
        var summary = new FormulaEvaluationSummary(
            new SheetId(Guid.NewGuid()),
            "Sheet1",
            new CellAddress(new SheetId(Guid.NewGuid()), 1, 1),
            "=SUM(B1*2,C1)",
            "13",
            [
                new FormulaEvaluationStep("B1", "5"),
                new FormulaEvaluationStep("2", "2"),
                new FormulaEvaluationStep("B1*2", "10"),
                new FormulaEvaluationStep("C1", "3"),
                new FormulaEvaluationStep("SUM(B1*2,C1)", "13")
            ]);

        var session = FormulaEvaluationSession.Start(summary);

        session.CanStepOut.Should().BeTrue();
        session.StepOut().Should().BeTrue();

        session.CurrentStep.Should().Be(summary.Steps[2]);
        session.CurrentStepNumber.Should().Be(3);

        session.StepOut().Should().BeTrue();
        session.CurrentStep.Should().Be(summary.Steps[4]);
    }

    [Fact]
    public void Highlight_PreservesWhitespaceInOriginalFormula()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 3, 3);
        sheet.SetCell(address, new Cell { FormulaText = "SUM( A1 , B1 ) * 2", Value = new NumberValue(0) });
        var session = FormulaEvaluationSession.Start(FormulaEvaluationSummaryService.GetSummary(workbook, address)!);

        session.StepOut().Should().BeTrue();
        session.CurrentHighlight.Should().Be(new FormulaEvaluationHighlight("=", "SUM( A1 , B1 )", " * 2"));
    }

    [Fact]
    public void Highlight_PreservesSpacesInsideStringLiterals()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 3, 3);
        sheet.SetCell(address, new Cell { FormulaText = "IF(TRUE, \"a b\", \"ab\")", Value = new TextValue("a b") });
        var session = FormulaEvaluationSession.Start(FormulaEvaluationSummaryService.GetSummary(workbook, address)!);

        session.MoveNext().Should().BeTrue();
        session.CurrentHighlight.Should().Be(new FormulaEvaluationHighlight("=IF(TRUE, ", "\"a b\"", ", \"ab\")"));
    }

    [Fact]
    public void StepOut_UsesStructuralParentWhenReferenceNamesOverlap()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(address, new Cell { FormulaText = "A1+A11*B1", Value = new NumberValue(0) });
        var session = FormulaEvaluationSession.Start(FormulaEvaluationSummaryService.GetSummary(workbook, address)!);

        session.CurrentStep!.Expression.Should().Be("A1");
        session.StepOut().Should().BeTrue();
        session.CurrentStep!.Expression.Should().Be("A1+A11*B1");
        session.CanStepOut.Should().BeFalse();
    }

    [Fact]
    public void FormulaEvaluationSession_StepInIsUnavailableWithoutNestedEvaluationTarget()
    {
        var summary = new FormulaEvaluationSummary(
            new SheetId(Guid.NewGuid()),
            "Sheet1",
            new CellAddress(new SheetId(Guid.NewGuid()), 1, 1),
            "=B1*2",
            "10",
            [
                new FormulaEvaluationStep("B1", "5"),
                new FormulaEvaluationStep("2", "2"),
                new FormulaEvaluationStep("B1*2", "10")
            ]);

        var session = FormulaEvaluationSession.Start(summary);

        session.CanStepIn.Should().BeFalse();
        session.StepIn().Should().BeFalse();
        session.CurrentStep.Should().Be(summary.Steps[0]);
    }

    [Fact]
    public void GetSummary_AttachesNestedSummaryForSameSheetFormulaReference()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(4));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell
        {
            FormulaText = "C1+1",
            Value = new NumberValue(5)
        });
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell
        {
            FormulaText = "B1*2",
            Value = new NumberValue(10)
        });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address);

        summary.Should().NotBeNull();
        var referenceStep = summary!.Steps[0];
        referenceStep.Expression.Should().Be("B1");
        referenceStep.ValueText.Should().Be("5");
        referenceStep.NestedSummary.Should().NotBeNull();
        referenceStep.NestedSummary!.Address.Should().Be(new CellAddress(sheet.Id, 1, 2));
        referenceStep.NestedSummary.FormulaText.Should().Be("=C1+1");
        referenceStep.NestedSummary.Steps.Select(step => (step.Expression, step.ValueText))
            .Should().Equal(("C1", "4"), ("1", "1"), ("C1+1", "5"));
    }

    [Fact]
    public void NestedSummaryRecursion_ReusesTheBacktrackedVisitedSet()
    {
        var source = TestWorkspaceFileLocator.ReadAllText(
            "src", "FreeX.Core.Commands", "FormulaEvaluationSummaryService.cs");

        source.Should().Contain(
            "return BuildSummary(workbook, targetSheet, address, cell, visited);");
        source.Should().NotContain("new HashSet<CellAddress>(visited)");
    }

    [Fact]
    public void FormulaEvaluationSession_StepInAndStepOutNavigateSameSheetFormulaReference()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(4));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell
        {
            FormulaText = "C1+1",
            Value = new NumberValue(5)
        });
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell
        {
            FormulaText = "B1*2",
            Value = new NumberValue(10)
        });
        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address)!;
        var session = FormulaEvaluationSession.Start(summary);

        session.CanStepIn.Should().BeTrue();
        session.StepIn().Should().BeTrue();

        session.Summary.Address.Should().Be(new CellAddress(sheet.Id, 1, 2));
        session.Summary.FormulaText.Should().Be("=C1+1");
        session.CurrentStep.Should().Be(session.Summary.Steps[0]);
        session.CurrentHighlight.Should().Be(new FormulaEvaluationHighlight("=", "C1", "+1"));
        session.CanStepOut.Should().BeTrue();

        session.StepOut().Should().BeTrue();

        session.Summary.Should().Be(summary);
        session.CurrentStep.Should().Be(summary.Steps[0]);
        session.CanStepIn.Should().BeTrue();
    }

    [Fact]
    public void GetSummary_UsesFormulaCellContextForPositionDependentFunctions()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var nested = new CellAddress(sheet.Id, 9, 2);
        sheet.SetCell(nested, new Cell { FormulaText = "ROW()+COLUMN()", Value = new NumberValue(11) });
        var root = new CellAddress(sheet.Id, 5, 3);
        sheet.SetCell(root, new Cell { FormulaText = "ROW()+COLUMN()+B9", Value = new NumberValue(19) });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, root)!;

        summary.Steps.First(step => step.Expression == "ROW()").ValueText.Should().Be("5");
        summary.Steps.First(step => step.Expression == "COLUMN()").ValueText.Should().Be("3");
        var nestedSummary = summary.Steps.Single(step => step.Expression == "B9").NestedSummary!;
        nestedSummary.Steps.First(step => step.Expression == "ROW()").ValueText.Should().Be("9");
        nestedSummary.Steps.First(step => step.Expression == "COLUMN()").ValueText.Should().Be("2");
    }

    [Theory]
    [InlineData("IF(TRUE,7,1/0)", "1/0", "7")]
    [InlineData("IF(FALSE,1/0,7)", "1/0", "7")]
    [InlineData("IFERROR(7,1/0)", "1/0", "7")]
    [InlineData("IFNA(7,1/0)", "1/0", "7")]
    [InlineData("IFS(TRUE,7,FALSE,1/0)", "1/0", "7")]
    [InlineData("CHOOSE(2,1/0,7)", "1/0", "7")]
    [InlineData("CHOOSE(0,1/0,7)", "1/0", "#VALUE!")]
    [InlineData("SWITCH(2,1,1/0,2,7,1/0)", "1/0", "7")]
    [InlineData("SWITCH(\"a\",\"A\",7,1/0)", "1/0", "7")]
    [InlineData("SWITCH(3,1,1/0,7)", "1/0", "7")]
    [InlineData("IFNA(1/0,7)", "7", "#DIV/0!")]
    [InlineData("IFNA(NA(),7)", "1/0", "7")]
    [InlineData("IFS(FALSE,1/0,TRUE,7,TRUE,2/0)", "1/0", "7")]
    public void GetSummary_ScalarConditionalStepsSkipUnselectedBranches(string formula, string skipped, string result)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell { FormulaText = formula, Value = new NumberValue(7) });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address)!;

        summary.Steps.Should().NotContain(step => step.Expression == skipped);
        summary.Steps[^1].ValueText.Should().Be(result);
    }

    [Fact]
    public void GetSummary_ArrayConditionRetainsBothBranches()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(-1));
        var address = new CellAddress(sheet.Id, 1, 3);
        sheet.SetCell(address, new Cell { FormulaText = "IF(A1:A2>0,10,20)", Value = new NumberValue(10) });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address)!;

        summary.Steps.Select(step => step.Expression).Should().Contain(["10", "20"]);
    }

    [Fact]
    public void GetSummary_VolatileConditionRetainsBothBranches()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell { FormulaText = "IF(RAND()>0.5,10,20)", Value = new NumberValue(10) });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address)!;

        summary.Steps.Select(step => step.Expression).Should().Contain(["10", "20"]);
    }

    [Fact]
    public void ConditionalHighlight_UsesSelectedOccurrenceAfterSkippedReference()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(7));
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell { FormulaText = "IF(FALSE,B1,B1)", Value = new NumberValue(7) });

        var session = FormulaEvaluationSession.Start(FormulaEvaluationSummaryService.GetSummary(workbook, address)!);
        session.MoveNext().Should().BeTrue();
        session.CurrentHighlight.Should().Be(new FormulaEvaluationHighlight("=IF(FALSE,B1,", "B1", ")"));
    }

    [Fact]
    public void Restart_ReturnsToOriginalFormulaAfterNestedSteps()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(4));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell { FormulaText = "C1+1", Value = new NumberValue(5) });
        var root = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(root, new Cell { FormulaText = "B1*2", Value = new NumberValue(10) });
        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, root)!;
        var session = FormulaEvaluationSession.Start(summary);

        session.StepIn().Should().BeTrue();
        session.MoveNext().Should().BeTrue();
        session.Restart();

        session.Summary.Should().BeSameAs(summary);
        session.CurrentStepIndex.Should().Be(0);
        session.CanMovePrevious.Should().BeFalse();
        session.CanStepIn.Should().BeTrue();
        session.StepIn().Should().BeTrue();
        session.StepOut().Should().BeTrue();
        session.Summary.Should().BeSameAs(summary);
        session.CurrentStepIndex.Should().Be(0);
    }

    [Fact]
    public void GetSummary_DoesNotAttachNestedSummaryForValueReference()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(5));
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell
        {
            FormulaText = "B1*2",
            Value = new NumberValue(10)
        });

        var summary = FormulaEvaluationSummaryService.GetSummary(workbook, address);

        summary.Should().NotBeNull();
        summary!.Steps[0].NestedSummary.Should().BeNull();
        var session = FormulaEvaluationSession.Start(summary);
        session.CanStepIn.Should().BeFalse();
    }

    [Fact]
    public void GetSummary_ReturnsNullForNonFormulaCell()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(10));

        FormulaEvaluationSummaryService.GetSummary(workbook, address).Should().BeNull();
    }
}
