using FluentAssertions;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class CopyFromAboveEditPlannerTests
{
    [Theory]
    [InlineData(false, "=A1+$C$4")]
    [InlineData(true, "=R[-1]C[-1]+R4C3")]
    public void FormulaMode_ReturnsEditableFormulaWithoutShiftingReferences(bool r1c1, string expected)
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromFormula("A1+$C$4"));

        CopyFromAboveEditPlanner.CreateText(sheet, new CellAddress(sheet.Id, 2, 2),
            CopyFromAboveMode.FormulaOrContent, r1c1).Should().Be(expected);
    }

    [Fact]
    public void ValueMode_ReturnsCalculatedValueInsteadOfFormula()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell
        {
            FormulaText = "A1*2",
            Value = new NumberValue(10)
        });

        CopyFromAboveEditPlanner.CreateText(sheet, new CellAddress(sheet.Id, 2, 2),
            CopyFromAboveMode.Value, false).Should().Be("10");
    }

    [Theory]
    [InlineData("123", "'123")]
    [InlineData("=1+2", "'=1+2")]
    public void LiteralText_IsEscapedToAvoidBeingParsedAsANumberOrFormula(string value, string expected)
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue(value));

        foreach (var mode in new[] { CopyFromAboveMode.FormulaOrContent, CopyFromAboveMode.Value })
            CopyFromAboveEditPlanner.CreateText(sheet, new CellAddress(sheet.Id, 2, 2), mode, false)
                .Should().Be(expected);
    }

    [Theory]
    [InlineData(CopyFromAboveMode.FormulaOrContent)]
    [InlineData(CopyFromAboveMode.Value)]
    public void FirstRow_HasNoSource(CopyFromAboveMode mode)
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");

        CopyFromAboveEditPlanner.CreateText(sheet, new CellAddress(sheet.Id, 1, 2), mode, false)
            .Should().BeNull();
    }

    [Fact]
    public void CreatingDraft_DoesNotMutateSourceOrTarget()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var source = new CellAddress(sheet.Id, 1, 2);
        var target = new CellAddress(sheet.Id, 2, 2);
        sheet.SetCell(source, Cell.FromFormula("A1*2"));
        sheet.SetCell(target, new TextValue("existing"));

        CopyFromAboveEditPlanner.CreateText(sheet, target, CopyFromAboveMode.FormulaOrContent, false)
            .Should().Be("=A1*2");

        sheet.GetCell(source)!.FormulaText.Should().Be("A1*2");
        sheet.GetValue(target).Should().Be(new TextValue("existing"));
    }
}
