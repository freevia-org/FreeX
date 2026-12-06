using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// r258: the two "save this again" commands r231 named and declined to guard, because the obvious
/// <c>newValue == previous</c> could not fire -- both records carry a list member, which record
/// equality compares by reference, so against a freshly built instance it is always false.
///
/// <para>The no-op direction is what r231 predicted and could not safely assert. The changed
/// direction is the one that proves the comparison is a comparison and not just a "true": a guard
/// that always fired would take both commands off the debt list and silently swallow real saves.</para>
/// </summary>
public sealed class R258_SaveAgainNoOpTests
{
    private static (Workbook Wb, Sheet Sheet, TestCommandContext Ctx) SetUp()
    {
        var wb = new Workbook("SaveAgainTest");
        var sheet = wb.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        return (wb, sheet, new TestCommandContext(wb));
    }

    private static SaveScenarioCommand Save(Sheet sheet, double value, string? comment = null) =>
        new("Base", [new ScenarioCellValue(new CellAddress(sheet.Id, 1, 1), new NumberValue(value))], comment);

    [Fact]
    public void SaveScenarioCommand_SavingTheSameScenarioAgainIsANoOp()
    {
        var (wb, sheet, ctx) = SetUp();

        Save(sheet, 1).Apply(ctx)
            .IsNoOp.Should().BeFalse("the first save adds a scenario that was not there");
        wb.Scenarios.Should().ContainSingle();

        // A freshly built scenario with identical content -- the case r231 named, where the list
        // member makes record equality answer "different" forever.
        Save(sheet, 1).Apply(ctx)
            .IsNoOp.Should().BeTrue("re-saving with nothing changed writes back an equal scenario");
        wb.Scenarios.Should().ContainSingle();
    }

    [Fact]
    public void SaveScenarioCommand_SavingAChangedValueIsNotANoOp()
    {
        var (_, sheet, ctx) = SetUp();

        Save(sheet, 1).Apply(ctx);

        Save(sheet, 2).Apply(ctx)
            .IsNoOp.Should().BeFalse("the changing cell's value differs");
    }

    [Fact]
    public void SaveScenarioCommand_SavingAChangedCommentIsNotANoOp()
    {
        var (_, sheet, ctx) = SetUp();

        Save(sheet, 1).Apply(ctx);

        Save(sheet, 1, comment: "Q3 assumptions").Apply(ctx)
            .IsNoOp.Should().BeFalse(
                "Comment is a scalar the stripped record-equality half must still catch");
    }

    [Fact]
    public void SaveCustomViewCommand_SavingTheSameViewAgainIsANoOp()
    {
        var (wb, _, ctx) = SetUp();

        new SaveCustomViewCommand("Draft").Apply(ctx)
            .IsNoOp.Should().BeFalse("the first save adds a view that was not there");
        wb.CustomViews.Should().ContainSingle();

        new SaveCustomViewCommand("Draft").Apply(ctx)
            .IsNoOp.Should().BeTrue(
                "nothing about the workbook changed, so the captured state is equal -- and every "
                + "capture builds a fresh Sheets list, which is why == could never say so");
        wb.CustomViews.Should().ContainSingle();
    }

    [Fact]
    public void SaveCustomViewCommand_SavingAfterTheViewStateChangesIsNotANoOp()
    {
        var (_, sheet, ctx) = SetUp();

        new SaveCustomViewCommand("Draft").Apply(ctx);

        sheet.ShowGridlines = !sheet.ShowGridlines;

        new SaveCustomViewCommand("Draft").Apply(ctx)
            .IsNoOp.Should().BeFalse("the captured per-sheet view state differs");
    }

    [Fact]
    public void SaveCustomViewCommand_SavingWithDifferentIncludeFlagsIsNotANoOp()
    {
        var (_, _, ctx) = SetUp();

        new SaveCustomViewCommand("Draft").Apply(ctx);

        new SaveCustomViewCommand("Draft", includePrintSettings: false).Apply(ctx)
            .IsNoOp.Should().BeFalse(
                "IncludePrintSettings is a scalar the stripped record-equality half must still catch");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveCustomViewCommand_IdenticalDeepClonedAutoFiltersAreANoOp(bool richMetadata)
    {
        var (wb, sheet, ctx) = SetUp();
        sheet.AutoFilter = CreateAutoFilter(richMetadata);
        new SaveCustomViewCommand("Draft").Apply(ctx).IsNoOp.Should().BeFalse();
        var first = wb.CustomViews.Single().Sheets.Single().AutoFilter!;

        var outcome = new SaveCustomViewCommand("Draft").Apply(ctx);
        var second = wb.CustomViews.Single().Sheets.Single().AutoFilter!;

        first.Should().NotBeSameAs(second);
        first.FilterColumns.Should().NotBeSameAs(second.FilterColumns);
        outcome.IsNoOp.Should().BeTrue("unchanged filter content must not depend on fresh capture-list identities");
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("native-xml")]
    [InlineData("native-attributes")]
    [InlineData("native-child-order")]
    [InlineData("column-value")]
    [InlineData("column-native-attributes")]
    [InlineData("column-order")]
    [InlineData("remove-filter")]
    [InlineData("null-versus-empty-attributes")]
    [InlineData("null-versus-empty-children")]
    [InlineData("add-filter-to-null")]
    public void SaveCustomViewCommand_ChangedAutoFilterContentIsNotANoOp(string change)
    {
        var (wb, sheet, ctx) = SetUp();
        sheet.AutoFilter = change is "null-versus-empty-attributes" or "null-versus-empty-children"
            ? CreateAutoFilter(richMetadata: false)
            : change == "add-filter-to-null" ? null : CreateAutoFilter(richMetadata: true);
        new SaveCustomViewCommand("Draft").Apply(ctx).Success.Should().BeTrue();
        var filter = sheet.AutoFilter;
        switch (change)
        {
            case "reference": sheet.AutoFilter = filter! with { Reference = "C1:D5" }; break;
            case "native-xml": sheet.AutoFilter = filter! with { NativeXml = "<autoFilter ref='A1:B5' custom='changed'/>" }; break;
            case "native-attributes": sheet.AutoFilter = filter! with { NativeAttributes = new Dictionary<string, string> { ["synthetic"] = "changed" } }; break;
            case "native-child-order": sheet.AutoFilter = filter! with { NativeChildXmls = filter.NativeChildXmls!.Reverse().ToArray() }; break;
            case "column-value": filter!.FilterColumns[0] = filter.FilterColumns[0] with { Values = ["Changed"] }; break;
            case "column-native-attributes": filter!.FilterColumns[0] = filter.FilterColumns[0] with { NativeFiltersAttributes = new Dictionary<string, string> { ["synthetic"] = "changed" } }; break;
            case "column-order": filter!.FilterColumns.Reverse(); break;
            case "remove-filter": sheet.AutoFilter = null; break;
            case "null-versus-empty-attributes": sheet.AutoFilter = filter! with { NativeAttributes = new Dictionary<string, string>() }; break;
            case "null-versus-empty-children": sheet.AutoFilter = filter! with { NativeChildXmls = [] }; break;
            case "add-filter-to-null": sheet.AutoFilter = CreateAutoFilter(richMetadata: false); break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }

        new SaveCustomViewCommand("Draft").Apply(ctx).IsNoOp.Should().BeFalse("an actual filter or preserved metadata change must remain undoable");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveCustomViewCommand_UnchangedFilterCapturePreservesCommandBusRedo(bool richMetadata)
    {
        var (wb, sheet, ctx) = SetUp();
        sheet.AutoFilter = CreateAutoFilter(richMetadata);
        var bus = new CommandBus(_ => ctx);
        bus.Execute(wb.Id, new SaveCustomViewCommand("Draft")).Success.Should().BeTrue();
        bus.Execute(wb.Id, new SetWorksheetZoomCommand(sheet.Id, 125)).Success.Should().BeTrue();
        bus.Undo(wb.Id).Success.Should().BeTrue();
        sheet.ZoomPercent.Should().Be(100);
        bus.CanRedo(wb.Id).Should().BeTrue();
        var depth = bus.GetUndoStackDepth(wb.Id);
        var version = bus.GetUndoStackVersion(wb.Id);
        var undoLabels = bus.GetUndoHistory(wb.Id, 10).Select(entry => entry.Label).ToArray();
        var redoLabels = bus.GetRedoHistory(wb.Id, 10).Select(entry => entry.Label).ToArray();

        var outcome = bus.Execute(wb.Id, new SaveCustomViewCommand("Draft"));

        outcome.Success.Should().BeTrue();
        outcome.IsNoOp.Should().BeTrue();
        bus.GetUndoStackDepth(wb.Id).Should().Be(depth);
        bus.GetUndoStackVersion(wb.Id).Should().Be(version);
        bus.GetUndoHistory(wb.Id, 10).Select(entry => entry.Label).Should().Equal(undoLabels);
        bus.GetRedoHistory(wb.Id, 10).Select(entry => entry.Label).Should().Equal(redoLabels);
        bus.CanRedo(wb.Id).Should().BeTrue();
        bus.Redo(wb.Id).Success.Should().BeTrue();
        sheet.ZoomPercent.Should().Be(125);
    }

    private static WorksheetAutoFilterModel CreateAutoFilter(bool richMetadata)
    {
        var filter = new WorksheetAutoFilterModel("A1:B5", richMetadata ? "<autoFilter ref='A1:B5'/>" : null)
        {
            NativeAttributes = richMetadata ? new Dictionary<string, string> { ["synthetic"] = "same" } : null,
            NativeChildXmls = richMetadata ? ["<sortState ref='A1:B5'/>", "<extLst/>"] : null,
        };
        if (richMetadata)
        {
            filter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, ["Blue"])
            {
                NativeFiltersAttributes = new Dictionary<string, string> { ["synthetic"] = "same" },
                NativeAttributes = new Dictionary<string, string> { ["showButton"] = "1" },
            });
            filter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(1, ["Green"]));
        }
        return filter;
    }
}
