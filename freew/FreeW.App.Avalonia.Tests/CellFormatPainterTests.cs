using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellFormatPainterTests
{
    [Theory]
    [InlineData(false, ContentControlLockMode.ContentLocked)]
    [InlineData(true, ContentControlLockMode.ControlAndContentLocked)]
    public async Task LockedEnclosingTableRejectsEntireSelectionWithoutConsumingPainter(bool rectangle, ContentControlLockMode mode)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter();
            var paragraphs = table.Rows[0].Cells.SelectMany(c => c.Paragraphs).ToArray();
            var formats = paragraphs.Select(p => p.Formatting).ToArray();
            var locked = new BlockContentControl(BlockContentControlKind.Group, LockMode: mode);
            table.BlockContentControl = new(BlockContentControlKind.Group, Parent: locked);
            if (rectangle) view.SetCellBlockSelection(1, 0, 0, 0, 1);
            else view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 1, 0, 3);

            Assert.False(view.ApplyFormatPainterToSelection());
            Assert.True(view.IsFormatPainterArmed);
            Assert.False(view.CanUndo);
            Assert.Equal(formats, paragraphs.Select(p => p.Formatting));
            Assert.All(paragraphs.SelectMany(p => p.Runs), r => Assert.False(r.Formatting.Bold));

            table.BlockContentControl = null;
            Assert.True(view.ApplyFormatPainterToSelection());
            Assert.False(view.IsFormatPainterArmed);
            view.Undo();
            Assert.False(view.CanUndo);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PaintsOnlySelectedCellTextAndParagraphsAsOneUndo(bool reverse, bool lockedPainter)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var first = table.Rows[0].Cells[0].Paragraphs[0];
            var second = table.Rows[0].Cells[1].Paragraphs[0];
            var firstFormat = first.Formatting;
            var secondFormat = second.Formatting;
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter(lockedPainter);
            view.SetCellTextSelectionForTest(1, 0, reverse ? 1 : 0, 0, reverse ? 3 : 1,
                0, reverse ? 0 : 1, 0, reverse ? 1 : 3);

            Assert.True(view.ApplyFormatPainterToSelection());
            Assert.Equal(lockedPainter, view.IsFormatPainterArmed);
            Assert.Equal("abcd", first.PlainText);
            Assert.Equal("efgh", second.PlainText);
            Assert.Contains(first.Runs, r => r.Text == "a" && !r.Formatting.Bold);
            Assert.Contains(first.Runs, r => r.Text == "bcd" && r.Formatting.Bold);
            Assert.Contains(second.Runs, r => r.Text == "efg" && r.Formatting.Bold);
            Assert.Contains(second.Runs, r => r.Text == "h" && !r.Formatting.Bold);
            Assert.Equal(TextAlignment.Center, first.Formatting.Alignment);
            Assert.Equal(TextAlignment.Center, second.Formatting.Alignment);

            view.Undo();
            Assert.Equal(firstFormat, first.Formatting);
            Assert.Equal(secondFormat, second.Formatting);
            Assert.All(first.Runs.Concat(second.Runs), r => Assert.False(r.Formatting.Bold));
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task CharacterStyleIsRemovedOnlyFromPaintedTextAndUndoRestoresIt()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var body = (Paragraph)view.Document.Blocks[0];
            body.Runs[0].Formatting = RunFormatting.Default;
            view.Document.Styles["Red"] = new DocumentStyle
            {
                Id = "Red", Name = "Red", Type = StyleType.Character,
                Run = RunFormatting.Default with { ColorHex = "#FF0000" }
            };
            var second = table.Rows[0].Cells[1].Paragraphs[0];
            second.Runs[0].StyleId = "Red";
            var first = table.Rows[0].Cells[0].Paragraphs[0];
            var original = first.Formatting;
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 1, 0, 3);

            Assert.True(view.ApplyFormatPainterToSelection());
            Assert.False(view.IsFormatPainterArmed);
            Assert.Contains(second.Runs, r => r.Text == "efg" && r.StyleId is null);
            Assert.Contains(second.Runs, r => r.Text == "h" && r.StyleId == "Red");
            view.Undo();
            Assert.Equal(original, first.Formatting);
            Assert.Equal("abcd", Assert.Single(first.Runs).Text);
            Assert.Equal("Red", Assert.Single(second.Runs).StyleId);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task IncompatibleParagraphStyleRejectsWithoutChangingOtherCells()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            view.Document.Styles["Right"] = new DocumentStyle
            {
                Id = "Right", Name = "Right", Type = StyleType.Paragraph,
                Paragraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Right, AlignmentIsSet = true }
            };
            var second = table.Rows[0].Cells[1].Paragraphs[0];
            second.StyleId = "Right";
            var body = (Paragraph)view.Document.Blocks[0];
            body.Formatting = ParagraphFormatting.Default;
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 1, 0, 3);
            Assert.False(view.ApplyFormatPainterToSelection());
            Assert.True(view.IsFormatPainterArmed);
            Assert.Equal("Right", second.StyleId);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task ImportedCellStyleIsCapturedAndPlainSourceOverridesInheritedBold()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            view.Document.Styles["Conditional"] = new DocumentStyle
            {
                Id = "Conditional", Name = "Conditional", Type = StyleType.Table,
                PreservedTableStyleXml = """
                    <w:style xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:tblStylePr w:type="firstRow"><w:rPr><w:b/></w:rPr></w:tblStylePr>
                    </w:style>
                    """
            };
            table.TableStyleId = "Conditional";
            table.Formatting = table.Formatting with { HeaderRow = true };
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            view.ArmFormatPainter();
            view.SetSelectionRangePublic(0, 0, 0, 6);
            Assert.True(view.ApplyFormatPainterToSelection());
            Assert.True(((Paragraph)view.Document.Blocks[0]).Runs[0].Formatting.Bold);
            view.Undo();

            var body = (Paragraph)view.Document.Blocks[0];
            body.Runs[0].Formatting = RunFormatting.Default;
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 3);
            Assert.True(view.ApplyFormatPainterToSelection());
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Contains(paragraph.Runs, r => r.Text == "bc"
                && r.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Bold));
            view.Undo();
            Assert.All(paragraph.Runs, r => Assert.False(r.Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.Bold)));
        }));
    }

    [Fact]
    public async Task SelectionAcrossEmptyCellPaintsItsParagraphAndUndoesTogether()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var empty = table.Rows[0].Cells[1].Paragraphs[0];
            empty.Runs.Clear();
            var original = empty.Formatting;
            var last = new TableCell("last");
            table.Rows[0].Cells.Add(last);
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 2, 0, 2, 0, 2);
            Assert.True(view.ApplyFormatPainterToSelection());
            Assert.Equal(TextAlignment.Center, empty.Formatting.Alignment);
            view.Undo();
            Assert.Equal(original, empty.Formatting);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task CollapsedAndProtectedTargetsDoNotConsumePainterOrChangeDocument()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var first = table.Rows[0].Cells[0].Paragraphs[0];
            var second = table.Rows[0].Cells[1].Paragraphs[0];
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ArmFormatPainter();
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            Assert.False(view.ApplyFormatPainterToSelection());
            Assert.True(view.IsFormatPainterArmed);

            second.Runs.Clear();
            var control = Run.PlainTextControl("efgh", tag: "Locked");
            control.Control = control.Control! with { LockMode = ContentControlLockMode.ContentLocked };
            second.Runs.Add(control);
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 1, 0, 3);
            Assert.False(view.ApplyFormatPainterToSelection());
            Assert.True(view.IsFormatPainterArmed);
            Assert.All(first.Runs.Concat(second.Runs), r => Assert.False(r.Formatting.Bold));
            Assert.False(view.CanUndo);

            view.SetProtection(ProtectionMode.ReadOnly);
            Assert.False(view.ApplyFormatPainterToSelection());
            Assert.True(view.IsFormatPainterArmed);
        }));
    }

    private static (DocumentView View, Table Table) CreateView()
    {
        var source = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Center }
        };
        source.Runs.Add(new Run("Source", RunFormatting.Default with { Bold = true }));
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("abcd");
        table.Rows[0].Cells[1] = new TableCell("efgh");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(source);
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (view, table);
    }
}
