namespace FreeW.Core.Model.Tests;

public sealed class CellBorderAbsenceTests
{
    [Fact]
    public void LegacyRemovalAliasesAuthorNilAndShareCanonicalEquality()
    {
        var legacy = new CellBorders { NoTop = true, NoBottom = true, NoLeft = true, NoRight = true };
        var typed = new CellBorders
        {
            TopAbsence = CellBorderAbsence.Nil, BottomAbsence = CellBorderAbsence.Nil,
            LeftAbsence = CellBorderAbsence.Nil, RightAbsence = CellBorderAbsence.Nil,
        };
        legacy.Should().Be(typed);
        legacy.GetHashCode().Should().Be(typed.GetHashCode());
        typed.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void NoneNilAndOmissionHaveDifferentValuesAndWithCopiesRetainTheToken()
    {
        var none = new CellBorders { TopAbsence = CellBorderAbsence.None };
        var nil = none with { TopAbsence = CellBorderAbsence.Nil };
        none.Should().NotBe(nil);
        none.Should().NotBe(new CellBorders());
        none.NoTop.Should().BeTrue();
        nil.NoTop.Should().BeTrue();
        (none with { Right = new CellBorderEdge() }).TopAbsence.Should().Be(CellBorderAbsence.None);
        (none with { NoTop = false }).Should().Be(new CellBorders());
        new CellBorders().IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void AliasAndTypedInitializersUseLastAssignmentRatherThanParallelFlags()
    {
        new CellBorders { NoTop = true, TopAbsence = CellBorderAbsence.None }
            .TopAbsence.Should().Be(CellBorderAbsence.None);
        new CellBorders { TopAbsence = CellBorderAbsence.None, NoTop = true }
            .TopAbsence.Should().Be(CellBorderAbsence.Nil);
        new CellBorders { TopAbsence = CellBorderAbsence.None, NoTop = false }
            .IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void DeepClonedOuterAndNestedCellsRetainImmutableAbsenceValues()
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Borders = new CellBorders { TopAbsence = CellBorderAbsence.None };
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Borders = new CellBorders { RightAbsence = CellBorderAbsence.Nil };
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        var clone = (Table)DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve);
        clone.Rows[0].Cells[0].Borders.Should().Be(table.Rows[0].Cells[0].Borders);
        clone.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Borders
            .Should().Be(nested.Rows[0].Cells[0].Borders);
        clone.Rows[0].Cells[0].Borders = clone.Rows[0].Cells[0].Borders! with { NoTop = true };
        table.Rows[0].Cells[0].Borders!.TopAbsence.Should().Be(CellBorderAbsence.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditingOneEdgePreservesUnselectedAbsencesAndUndoRedo(bool clear)
    {
        var document = new TextDocument();
        var table = Table.Create(1, 1);
        document.Blocks.Add(table);
        var cell = table.Rows[0].Cells[0];
        var before = new CellBorders
        {
            TopAbsence = CellBorderAbsence.None, LeftAbsence = CellBorderAbsence.Nil,
            RightAbsence = CellBorderAbsence.None, Bottom = new CellBorderEdge(),
        };
        cell.Borders = before;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SetCellBordersCommand(0, 0, 0, CellBorderEdges.Top,
            BorderLineStyle.Dashed, "#123456", 1.5, clear));
        var after = cell.Borders!;
        after.TopAbsence.Should().Be(CellBorderAbsence.Unspecified);
        after.LeftAbsence.Should().Be(CellBorderAbsence.Nil);
        after.RightAbsence.Should().Be(CellBorderAbsence.None);
        after.Bottom.Should().Be(before.Bottom);
        if (clear) after.Top.Should().BeNull();
        else after.Top.Should().Be(new CellBorderEdge(BorderLineStyle.Dashed, "#123456", 1.5));
        bus.Undo().Should().BeTrue();
        cell.Borders.Should().Be(before);
        bus.Redo().Should().BeTrue();
        cell.Borders.Should().Be(after);
    }

    [Fact]
    public void ClearingLastSelectedAbsenceKeepsExistingOmissionContract()
    {
        var document = new TextDocument();
        var table = Table.Create(1, 1);
        document.Blocks.Add(table);
        table.Rows[0].Cells[0].Borders = new CellBorders { TopAbsence = CellBorderAbsence.None };
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SetCellBordersCommand(0, 0, 0, CellBorderEdges.Top,
            BorderLineStyle.Single, "#000000", 0.5, clearEdges: true));
        table.Rows[0].Cells[0].Borders.Should().BeNull();
        bus.Undo().Should().BeTrue();
        table.Rows[0].Cells[0].Borders!.TopAbsence.Should().Be(CellBorderAbsence.None);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
