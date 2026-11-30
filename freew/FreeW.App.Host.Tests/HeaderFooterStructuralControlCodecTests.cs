using System.Windows.Documents;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using ModelRun = FreeW.Core.Model.Run;
using ModelTable = FreeW.Core.Model.Table;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfTable = System.Windows.Documents.Table;

namespace FreeW.App.Host.Tests;

/// <summary>Windows native-codec preservation controls; these do not enable the canonical reader.</summary>
public sealed class HeaderFooterStructuralControlCodecTests
{
    [StaTheory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    [InlineData(HeaderFooterSlotKind.FirstHeader)]
    [InlineData(HeaderFooterSlotKind.FirstFooter)]
    [InlineData(HeaderFooterSlotKind.EvenHeader)]
    [InlineData(HeaderFooterSlotKind.EvenFooter)]
    public void ChangedReadbackPreservesStructuralDateAndIndependentInlineTitle(HeaderFooterSlotKind slot)
    {
        var table = DateTable();
        var source = Story(table);
        var owner = TextDocument.CreateEmpty();
        HeaderFooterDialogPlanner.SetSlot(owner.FinalSectionHeadersFooters, slot, source);
        var editor = Editor(owner, source, slot);
        ChangeAnotherRoot(editor);

        var output = Export(editor);
        var restored = Assert.IsType<ModelTable>(output.OrderedBlocks![1]);
        var control = Assert.IsType<TableContentControl>(restored.Rows[0].Cells[0].CellContentControl);
        Assert.Equal(table.Rows[0].Cells[0].CellContentControl!.Properties, control.Properties);
        Assert.NotSame(table.Rows[0].Cells[0].CellContentControl, control);
        Assert.Null(restored.Rows[0].RowContentControl);
        Assert.Null(restored.Rows[0].Cells[1].CellContentControl);
        Assert.Equal("Cached date", restored.Rows[0].Cells[0].PlainText);
        Assert.Null(Assert.Single(restored.Rows[0].Cells[0].Paragraphs[0].Runs).Control);
        var title = Assert.Single(restored.Rows[0].Cells[1].Paragraphs[0].Runs);
        Assert.Equal(table.Rows[0].Cells[1].Paragraphs[0].Runs[0].Control, title.Control);
        Assert.Equal("Cached title", title.Text);
        Assert.NotSame(table.Rows[0].Cells[1].Paragraphs[0], restored.Rows[0].Cells[1].Paragraphs[0]);
        Assert.NotSame(table.Rows[0].Cells[1].Paragraphs[0].Runs[0], title);
        Assert.Equal("before!", Assert.IsType<ModelParagraph>(output.OrderedBlocks[0]).PlainText);

        // Acceptance owns a separate graph from the still-open draft, not just from the source slot.
        restored.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "accepted-only";
        var again = Export(editor);
        var againTable = Assert.IsType<ModelTable>(again.OrderedBlocks![1]);
        Assert.Equal("Cached date", againTable.Rows[0].Cells[0].PlainText);
        Assert.NotSame(control, againTable.Rows[0].Cells[0].CellContentControl);
        Assert.Same(source, HeaderFooterDialogPlanner.GetSlot(owner.FinalSectionHeadersFooters, slot));
        Assert.Equal("before", source.Paragraphs[0].PlainText);
        Assert.Equal("Cached date", table.Rows[0].Cells[0].PlainText);
        source.EnsureValidStructure();
        again.EnsureValidStructure();
    }

    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadbackKeepsContiguousGroupIdentityWithoutMergingEqualValuedOwners(bool rows)
    {
        var table = Table(rows ? 5 : 1, rows ? 1 : 5);
        var first = Group();
        var second = Group();
        Assert.Equal(first.Properties, second.Properties);
        Assert.NotSame(first, second);
        if (rows)
        {
            table.Rows[0].RowContentControl = table.Rows[1].RowContentControl = first;
            table.Rows[3].RowContentControl = table.Rows[4].RowContentControl = second;
        }
        else
        {
            var cells = table.Rows[0].Cells;
            cells[0].CellContentControl = cells[1].CellContentControl = first;
            cells[3].CellContentControl = cells[4].CellContentControl = second;
        }
        var source = Story(table);
        var editor = Editor(TextDocument.CreateEmpty(), source);
        ChangeAnotherRoot(editor);
        var output = Export(editor);
        var restored = Assert.IsType<ModelTable>(output.OrderedBlocks![1]);
        var groups = Controls(restored, rows);
        Assert.NotNull(groups[0]);
        Assert.Same(groups[0], groups[1]);
        Assert.Null(groups[2]);
        Assert.NotNull(groups[3]);
        Assert.Same(groups[3], groups[4]);
        Assert.NotSame(groups[0], groups[3]);
        Assert.NotSame(first, groups[0]);
        Assert.NotSame(second, groups[3]);
        Assert.Equal(first.Properties, groups[0]!.Properties);
        Assert.Equal(second.Properties, groups[3]!.Properties);
        var again = Assert.IsType<ModelTable>(Export(editor).OrderedBlocks![1]);
        Assert.NotSame(groups[0], Controls(again, rows)[0]);
        Assert.Same(first, Controls(table, rows)[0]);
        Assert.Same(second, Controls(table, rows)[3]);
        source.EnsureValidStructure();
        output.EnsureValidStructure();
    }

    [StaFact]
    public void ReadbackPreservesNestedTableControlsAndIndependentOwnedGraphs()
    {
        var outer = Table(1, 1);
        outer.Rows[0].RowContentControl = Group();
        var inner = DateTable();
        inner.Rows[0].RowContentControl = Group();
        outer.Rows[0].Cells[0].NestedTables.Add(inner);
        outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        var source = Story(outer); // Existing cell paragraph remains the final paragraph after the nested table.
        source.EnsureValidStructure();
        var editor = Editor(TextDocument.CreateEmpty(), source);
        ChangeAnotherRoot(editor);
        var output = Export(editor);
        var restored = Assert.IsType<ModelTable>(output.OrderedBlocks![1]);
        Assert.NotNull(restored.Rows[0].RowContentControl);
        var nested = Assert.Single(restored.Rows[0].Cells[0].NestedTables);
        Assert.Equal(new[] { 0 }, restored.Rows[0].Cells[0].NestedTableParagraphOffsets);
        Assert.NotNull(nested.Rows[0].RowContentControl);
        Assert.Equal(inner.Rows[0].RowContentControl!.Properties, nested.Rows[0].RowContentControl!.Properties);
        Assert.Equal(inner.Rows[0].Cells[0].CellContentControl!.Properties, nested.Rows[0].Cells[0].CellContentControl!.Properties);
        Assert.NotSame(inner, nested);
        Assert.NotSame(inner.Rows[0].Cells[0], nested.Rows[0].Cells[0]);
        Assert.NotSame(inner.Rows[0].Cells[0].CellContentControl, nested.Rows[0].Cells[0].CellContentControl);
        Assert.Equal("Cached date", nested.Rows[0].Cells[0].PlainText);
        Assert.Equal("Cached title", nested.Rows[0].Cells[1].PlainText);
        Assert.Equal(2, output.ResolveCellContainer(nested.Rows[0].Cells[0]).Path.Count);
        source.EnsureValidStructure();
        output.EnsureValidStructure();
    }

    [StaTheory]
    [InlineData("table-missing")]
    [InlineData("table-malformed")]
    [InlineData("row-missing")]
    [InlineData("row-malformed")]
    [InlineData("row-duplicate")]
    [InlineData("row-swapped")]
    [InlineData("cell-missing")]
    [InlineData("cell-malformed")]
    [InlineData("cell-duplicate")]
    [InlineData("cell-swapped")]
    [InlineData("cell-other-story")]
    [InlineData("row-removed")]
    [InlineData("row-reordered")]
    [InlineData("cell-removed")]
    [InlineData("cell-reordered")]
    public void MissingMalformedOrWrongOwnerTagsRefuseReadbackWithoutChangingTheAcceptedSlot(string fault)
    {
        var table = ControlledTable();
        var rowGroup = table.Rows[0].RowContentControl;
        var source = Story(table);
        source.EnsureValidStructure();
        var owner = TextDocument.CreateEmpty();
        owner.Header = source;
        var editor = Editor(owner, source);
        ChangeAnotherRoot(editor);
        var native = Assert.Single(editor.Document.Blocks.OfType<WpfTable>());
        var first = native.RowGroups[0].Rows[0];
        var second = native.RowGroups[0].Rows[1];
        switch (fault)
        {
            case "row-removed": native.RowGroups[0].Rows.Remove(first); break;
            case "row-reordered": native.RowGroups[0].Rows.Remove(first); native.RowGroups[0].Rows.Add(first); break;
            case "cell-removed": first.Cells.Remove(first.Cells[0]); break;
            case "cell-reordered":
                var moved = first.Cells[0];
                first.Cells.Remove(moved);
                first.Cells.Add(moved);
                break;
            case "table-missing": native.Tag = null; break;
            case "table-malformed": native.Tag = new object(); break;
            case "row-missing": first.Tag = null; break;
            case "row-malformed": first.Tag = new object(); break;
            case "row-duplicate": first.Tag = second.Tag; break;
            case "row-swapped": (first.Tag, second.Tag) = (second.Tag, first.Tag); break;
            case "cell-missing": first.Cells[0].Tag = null; break;
            case "cell-malformed": first.Cells[0].Tag = new object(); break;
            case "cell-duplicate": first.Cells[0].Tag = first.Cells[1].Tag; break;
            case "cell-swapped": (first.Cells[0].Tag, first.Cells[1].Tag) = (first.Cells[1].Tag, first.Cells[0].Tag); break;
            case "cell-other-story":
                // Equal metadata/text in another story still has a different canonical owner.
                var other = Editor(TextDocument.CreateEmpty(), Story(ControlledTable()));
                first.Cells[0].Tag = Assert.Single(other.Document.Blocks.OfType<WpfTable>()).RowGroups[0].Rows[0].Cells[0].Tag;
                break;
        }
        var draftBlocks = editor.Model.Blocks.ToArray();
        Assert.ThrowsAny<InvalidOperationException>(() => Export(editor));
        Assert.Equal(draftBlocks.Length, editor.Model.Blocks.Count);
        for (var index = 0; index < draftBlocks.Length; index++) Assert.Same(draftBlocks[index], editor.Model.Blocks[index]);
        Assert.Same(source, owner.Header);
        Assert.Same(rowGroup, table.Rows[0].RowContentControl);
        Assert.Same(rowGroup, table.Rows[1].RowContentControl);
        Assert.Equal("before", source.Paragraphs[0].PlainText);
        Assert.Equal("r0c0", table.Rows[0].Cells[0].PlainText);
        source.EnsureValidStructure();
    }

    [StaFact]
    public void ControlledAbsorbedVerticalMergeContinuationIsExplicitlyUnsupported()
    {
        var table = Table(2, 1);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        table.Rows[1].Cells[0].Paragraphs[0].Runs.Clear();
        var control = Group();
        table.Rows[1].Cells[0].CellContentControl = control;
        var source = Story(table);
        source.EnsureValidStructure();
        Assert.Throws<NotSupportedException>(() => Editor(TextDocument.CreateEmpty(), source));
        Assert.Same(control, table.Rows[1].Cells[0].CellContentControl);
        source.EnsureValidStructure();
    }

    [StaFact]
    public void OrdinaryBodyTableReadbackStillAcceptsNativeTextEdits()
    {
        var model = TextDocument.CreateEmpty();
        model.Blocks.Clear();
        model.Blocks.Add(Table(1, 1));
        var editor = new DocumentView();
        editor.LoadModel(model);
        var native = Assert.Single(editor.Document.Blocks.OfType<WpfTable>());
        Assert.IsType<WpfParagraph>(native.RowGroups[0].Rows[0].Cells[0].Blocks.FirstBlock).ContentEnd.InsertTextInRun("!");
        editor.CommitToModel();
        var output = Assert.IsType<ModelTable>(Assert.Single(editor.Model.Blocks));
        Assert.Equal("r0c0!", output.Rows[0].Cells[0].PlainText);
        Assert.Null(output.Rows[0].RowContentControl);
        Assert.Null(output.Rows[0].Cells[0].CellContentControl);
    }

    private static TableContentControl?[] Controls(ModelTable table, bool rows) => rows
        ? table.Rows.Select(row => row.RowContentControl).ToArray()
        : table.Rows[0].Cells.Select(cell => cell.CellContentControl).ToArray();

    private static TableContentControl Group() => new(new ContentControl(ContentControlKind.RichText,
        Tag: "structural", Alias: "Group", LockMode: ContentControlLockMode.ControlLocked,
        WordMetadata: new ContentControlWordMetadata(Id: "501")));

    private static ModelTable DateTable()
    {
        var table = Table(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Clear();
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new ModelRun("Cached date"));
        table.Rows[0].Cells[0].CellContentControl = new(new ContentControl(ContentControlKind.DatePicker,
            Tag: "PublishDate", Alias: "Date", DateFormat: "MMMM d, yyyy", LockMode: ContentControlLockMode.ContentLocked,
            WordMetadata: new ContentControlWordMetadata(Id: "301", DataBinding: new("{00000000-1111-2222-3333-444444444444}",
                "/cp:CoverPageProperties[1]/cp:PublishDate[1]", "xmlns:cp='http://schemas.microsoft.com/office/2006/coverPageProps'")),
            DateMetadata: new("2008-08-20T00:00:00Z", "gregorian", "en-US", "dateTime")));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Clear();
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new ModelRun("Cached title")
        {
            Control = new ContentControl(ContentControlKind.PlainText, Alias: "Title", WordMetadata: new(Id: "302")),
        });
        return table;
    }

    private static ModelTable ControlledTable()
    {
        var table = Table(2, 2);
        var rows = Group();
        foreach (var row in table.Rows)
        {
            row.RowContentControl = rows;
            var cells = Group();
            foreach (var cell in row.Cells) cell.CellContentControl = cells;
        }
        return table;
    }

    private static ModelTable Table(int rows, int columns)
    {
        var table = ModelTable.Create(rows, columns);
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
            {
                var paragraph = table.Rows[r].Cells[c].Paragraphs[0];
                paragraph.Runs.Clear();
                paragraph.Runs.Add(new ModelRun($"r{r}c{c}"));
            }
        return table;
    }

    private static HeaderFooter Story(ModelTable table) =>
        HeaderFooter.FromOrderedBlocks([new ModelParagraph("before"), table, new ModelParagraph("after")]);

    private static DocumentView Editor(TextDocument owner, HeaderFooter source, HeaderFooterSlotKind slot = HeaderFooterSlotKind.Header) =>
        PageBox.BuildHfSubEditor(owner, source, 0, 0,
            slot is HeaderFooterSlotKind.Header or HeaderFooterSlotKind.FirstHeader or HeaderFooterSlotKind.EvenHeader,
            true, hfPageNumber: 23, hfPageCount: 30);

    private static void ChangeAnotherRoot(DocumentView editor)
    {
        Assert.IsType<WpfParagraph>(editor.Document.Blocks.FirstBlock).ContentEnd.InsertTextInRun("!");
        Assert.True(HeaderFooterEditDraft.For(editor.Model)!.Changed, "The test must exercise changed native readback, not the untouched-source export shortcut.");
    }

    private static HeaderFooter Export(DocumentView editor)
    {
        editor.CommitToModel();
        return HeaderFooterEditDraft.For(editor.Model)!.Export(editor.Model);
    }
}
