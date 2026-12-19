using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Excel's Auto Fill Options: the same fill-handle drag can be redone as Copy Cells, Fill Series,
/// Fill Formatting Only or Fill Without Formatting.
/// </summary>
public sealed class AutofillCommandModeTests
{
    private static (Workbook Wb, Sheet Sheet, ICommandContext Ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (wb, sheet, new TestCommandContext(wb));
    }

    private static GridRange Range(Sheet sheet, uint r1, uint r2) =>
        new(new CellAddress(sheet.Id, r1, 1), new CellAddress(sheet.Id, r2, 1));

    [Fact]
    public void FormattingOnly_WithMergedSourcePreservesDestinationContentsAndMerges()
    {
        var (wb, sheet, ctx) = Setup();
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        var source = Range(sheet, 1, 2);
        var destination = Range(sheet, 3, 4);
        sheet.SetCell(source.Start, new TextValue("source"));
        sheet.GetCell(source.Start)!.StyleId = bold;
        sheet.AddMergedRegion(source);
        sheet.SetCell(destination.Start, new TextValue("left"));
        sheet.SetCell(destination.End, new TextValue("right"));
        var command = new AutofillCommand(sheet.Id, source, destination) { Mode = AutofillMode.FormattingOnly };

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(destination.Start).Should().Be(new TextValue("left"));
        sheet.GetValue(destination.End).Should().Be(new TextValue("right"));
        sheet.GetCell(destination.Start)!.StyleId.Should().Be(bold);
        sheet.GetMergeRegion(destination.Start).Should().BeNull();
        command.Revert(ctx);
        sheet.GetCell(destination.Start)!.StyleId.Should().NotBe(bold);
    }

    [Theory]
    [InlineData(AutofillMode.CopyCells, "Jan")]
    [InlineData(AutofillMode.FillSeries, "Feb")]
    public void MergedSource_RespectsExplicitFillMode(AutofillMode mode, string expected)
    {
        var (_, sheet, ctx) = Setup();
        var source = Range(sheet, 1, 2);
        var destination = Range(sheet, 3, 4);
        sheet.SetCell(source.Start, new TextValue("Jan"));
        sheet.AddMergedRegion(source);
        var command = new AutofillCommand(sheet.Id, source, destination) { Mode = mode };

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(destination.Start).Should().Be(new TextValue(expected));
        sheet.GetMergeRegion(destination.Start).Should().Be(destination);
        command.Revert(ctx);
        sheet.GetMergeRegion(destination.Start).Should().BeNull();
    }

    [Fact]
    public void CopyCells_RepeatsTheSourceInsteadOfContinuingASeries()
    {
        var (_, sheet, ctx) = Setup();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));

        new AutofillCommand(sheet.Id, Range(sheet, 1, 2), Range(sheet, 3, 5)) { Mode = AutofillMode.CopyCells }.Apply(ctx)
            .Success.Should().BeTrue();

        sheet.GetValue(3, 1).Should().Be(new NumberValue(1));
        sheet.GetValue(4, 1).Should().Be(new NumberValue(2));
        sheet.GetValue(5, 1).Should().Be(new NumberValue(1));
    }

    [Fact]
    public void FillSeries_CountsUpFromASingleNumber_WhichPlainFillWouldCopy()
    {
        var (_, sheet, ctx) = Setup();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(5));

        new AutofillCommand(sheet.Id, Range(sheet, 1, 1), Range(sheet, 2, 3)) { Mode = AutofillMode.FillSeries }.Apply(ctx)
            .Success.Should().BeTrue();

        sheet.GetValue(2, 1).Should().Be(new NumberValue(6));
        sheet.GetValue(3, 1).Should().Be(new NumberValue(7));
    }

    [Fact]
    public void FillSeries_IgnoresCtrl_AndKeepsTheDetectedSeries()
    {
        var (_, sheet, ctx) = Setup();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));

        new AutofillCommand(sheet.Id, Range(sheet, 1, 2), Range(sheet, 3, 4), ctrlHeld: true) { Mode = AutofillMode.FillSeries }.Apply(ctx)
            .Success.Should().BeTrue();

        sheet.GetValue(3, 1).Should().Be(new NumberValue(3));
        sheet.GetValue(4, 1).Should().Be(new NumberValue(4));
    }

    [Fact]
    public void FormattingOnly_CopiesTheFormatAndLeavesDestinationValuesAlone_AndUndoRestoresThem()
    {
        var (wb, sheet, ctx) = Setup();
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var a3 = new CellAddress(sheet.Id, 3, 1);
        sheet.SetCell(a1, new NumberValue(10));
        sheet.GetCell(a1)!.StyleId = bold;
        sheet.SetCell(a2, new TextValue("keep"));

        var command = new AutofillCommand(sheet.Id, Range(sheet, 1, 1), Range(sheet, 2, 3)) { Mode = AutofillMode.FormattingOnly };
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.GetValue(a2).Should().Be(new TextValue("keep"), "values are left alone");
        sheet.GetCell(a2)!.StyleId.Should().Be(bold, "an existing destination cell takes the source format");
        sheet.GetValue(a3).Should().Be(BlankValue.Instance, "an empty destination cell stays empty");
        sheet.GetStyleOnly(3, 1).Should().Be(bold, "but takes the source format");

        command.Revert(ctx);
        sheet.GetCell(a2)!.StyleId.Should().NotBe(bold);
        sheet.GetStyleOnly(3, 1).Should().BeNull();
    }

    [Fact]
    public void FormattingOnly_PreservesDestinationValidationAndValues()
    {
        var (wb, sheet, ctx) = Setup();
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 2, 1);
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetCell(source, new NumberValue(1));
        sheet.GetCell(source)!.StyleId = bold;
        sheet.SetCell(destination, new TextValue("keep"));
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(destination, destination), Type = DvType.List,
            Operator = DvOperator.Between, Formula1 = "\"keep,other\""
        });
        var command = new AutofillCommand(sheet.Id, new GridRange(source, source), new GridRange(destination, destination))
            { Mode = AutofillMode.FormattingOnly };

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(destination).Should().Be(new TextValue("keep"));
        sheet.GetCell(destination)!.StyleId.Should().Be(bold);
        sheet.DataValidations.Should().ContainSingle(rule => rule.AppliesTo.Contains(destination) && rule.Formula1 == "\"keep,other\"");
        command.Revert(ctx);
        sheet.DataValidations.Should().ContainSingle(rule => rule.AppliesTo.Contains(destination) && rule.Formula1 == "\"keep,other\"");
        sheet.GetCell(destination)!.StyleId.Should().NotBe(bold);
    }

    [Fact]
    public void WithoutFormatting_FillsValuesButKeepsTheDestinationsOwnFormat()
    {
        var (wb, sheet, ctx) = Setup();
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        var italic = wb.RegisterStyle(new CellStyle { Italic = true });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
        sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.StyleId = bold;
        sheet.GetCell(new CellAddress(sheet.Id, 2, 1))!.StyleId = bold;
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("old"));
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.StyleId = italic;

        new AutofillCommand(sheet.Id, Range(sheet, 1, 2), Range(sheet, 3, 4)) { Mode = AutofillMode.WithoutFormatting }.Apply(ctx)
            .Success.Should().BeTrue();

        sheet.GetValue(3, 1).Should().Be(new NumberValue(3));
        sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.StyleId.Should().Be(italic, "the destination keeps its own format");
        sheet.GetCell(new CellAddress(sheet.Id, 4, 1))!.StyleId.Should().NotBe(bold, "no source format reaches a blank destination");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutFormatting_DoesNotCopySourceRichTextFormatting(bool merged)
    {
        var (wb, sheet, ctx) = Setup();
        var italic = wb.RegisterStyle(new CellStyle { Italic = true });
        var source = Range(sheet, 1, merged ? 2u : 1u);
        var destination = merged ? Range(sheet, 3, 4) : Range(sheet, 2, 2);
        sheet.SetCell(source.Start, new TextValue("Example"));
        sheet.RichTextRuns[source.Start] = [new CellTextRun("Example", true, null, null, null, null, null, null)];
        if (merged)
            sheet.AddMergedRegion(source);
        sheet.SetCell(destination.Start, new TextValue("old"));
        sheet.GetCell(destination.Start)!.StyleId = italic;
        sheet.RichTextRuns[destination.Start] = [new CellTextRun("old", null, true, null, null, null, null, null)];
        var command = new AutofillCommand(sheet.Id, source, destination) { Mode = AutofillMode.WithoutFormatting };

        command.Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(destination.Start).Should().Be(new TextValue("Example"));
        sheet.GetCell(destination.Start)!.StyleId.Should().Be(italic);
        sheet.RichTextRuns.Should().NotContainKey(destination.Start);
        sheet.RichTextRuns.Should().ContainKey(source.Start);
        command.Revert(ctx);
        sheet.GetValue(destination.Start).Should().Be(new TextValue("old"));
        sheet.RichTextRuns[destination.Start].Should().ContainSingle(run => run.Italic == true);
    }

    [Fact]
    public void DefaultMode_StillCopiesTheSourceFormatting()
    {
        var (wb, sheet, ctx) = Setup();
        var bold = wb.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.StyleId = bold;

        new AutofillCommand(sheet.Id, Range(sheet, 1, 1), Range(sheet, 2, 2)).Apply(ctx).Success.Should().BeTrue();

        sheet.GetCell(new CellAddress(sheet.Id, 2, 1))!.StyleId.Should().Be(bold);
    }
}
