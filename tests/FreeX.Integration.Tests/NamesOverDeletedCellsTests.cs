using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// A defined name whose cells are all deleted keeps the sheet they were on, as Excel writes it:
/// checked in Excel, a name over Main!$A$5:$A$6 is saved as <c>Main!#REF!</c> once rows 5:6 are
/// deleted, while one over a deleted sheet becomes a bare <c>#REF!</c>.
/// </summary>
public sealed class NamesOverDeletedCellsTests
{
    [Fact]
    public void DeletingAllOfANamesRows_LeavesItsSheetBeforeTheError_AndUndoRestoresIt()
    {
        var (workbook, bus, main) = Setup();
        workbook.DefineNamedRange("RowsGone", new GridRange(new CellAddress(main.Id, 5, 1), new CellAddress(main.Id, 6, 1)));
        workbook.DefineNamedRange("Local", new GridRange(new CellAddress(main.Id, 5, 2), new CellAddress(main.Id, 6, 2)), null, main.Id);
        main.SetCell(new CellAddress(main.Id, 10, 1), Cell.FromFormula("SUM(RowsGone)"));

        bus.Execute(workbook.Id, new DeleteRowsCommand(main.Id, 5, 2)).Success.Should().BeTrue();

        workbook.NamedFormulas["RowsGone"].Should().Be("'My Main'!#REF!");
        workbook.ScopedNamedFormulas[("Local", main.Id)].Should().Be("'My Main'!#REF!");
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        main.GetCell(new CellAddress(main.Id, 8, 1))!.Value.Should().Be(ErrorValue.Ref);

        using (var saved = new MemoryStream())
        {
            new XlsxFileAdapter().Save(workbook, saved);
            saved.Position = 0;
            new XlsxFileAdapter().Load(saved).NamedFormulas["RowsGone"].Should().Be("'My Main'!#REF!");
        }

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        workbook.NamedFormulas.Should().NotContainKey("RowsGone");
        workbook.TryGetNamedRange("RowsGone", out var range).Should().BeTrue();
        range.Start.Row.Should().Be(5u);
    }

    [Fact]
    public void DeletingAllOfANamesColumns_LeavesItsSheetBeforeTheError()
    {
        var (workbook, bus, main) = Setup();
        workbook.DefineNamedRange("ColsGone", new GridRange(new CellAddress(main.Id, 1, 3), new CellAddress(main.Id, 4, 4)));

        bus.Execute(workbook.Id, new DeleteColumnsCommand(main.Id, 3, 2)).Success.Should().BeTrue();

        workbook.NamedFormulas["ColsGone"].Should().Be("'My Main'!#REF!");
    }

    [Fact]
    public void TheErrorFollowsItsSheet_RenamedWithIt_AndBareOnceTheSheetIsDeleted()
    {
        var (workbook, bus, main) = Setup();
        var other = workbook.AddSheet("Other");
        workbook.DefineNamedRange("RowsGone", new GridRange(new CellAddress(main.Id, 5, 1), new CellAddress(main.Id, 6, 1)));
        workbook.DefineNamedRange("Local", new GridRange(new CellAddress(main.Id, 5, 2), new CellAddress(main.Id, 6, 2)), null, other.Id);
        bus.Execute(workbook.Id, new DeleteRowsCommand(main.Id, 5, 2)).Success.Should().BeTrue();

        bus.Execute(workbook.Id, new RenameSheetCommand(main.Id, "Bob's")).Success.Should().BeTrue();
        workbook.NamedFormulas["RowsGone"].Should().Be("'Bob''s'!#REF!");
        workbook.ScopedNamedFormulas[("Local", other.Id)].Should().Be("'Bob''s'!#REF!");

        bus.Execute(workbook.Id, new RemoveSheetCommand(main.Id)).Success.Should().BeTrue();
        workbook.NamedFormulas["RowsGone"].Should().Be("#REF!");
        workbook.ScopedNamedFormulas[("Local", other.Id)].Should().Be("#REF!");

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        workbook.NamedFormulas["RowsGone"].Should().Be("'My Main'!#REF!");
    }

    private static (Workbook, CommandBus, Sheet) Setup()
    {
        var workbook = new Workbook("test");
        var main = workbook.AddSheet("My Main");
        return (workbook, new CommandBus(_ => new TestContext(workbook)), main);
    }

    private sealed class TestContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
