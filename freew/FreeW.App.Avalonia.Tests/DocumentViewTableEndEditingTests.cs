using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableEndEditingTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public Task EndTableCanBeLeftByRightArrowAndTypingContinuesInBodyWithSeparateHistory(int rows, int columns) => Run(() =>
    {
        using var host = new Host();
        host.View.InsertTable(rows, columns);
        var table = Assert.IsType<Table>(host.Document.Blocks[1]);
        for (var index = 1; index < rows * columns; index++) host.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
        host.Window.KeyTextInput("cell");
        host.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        var cellAfterRight = host.View.CellCaretInfo;
        host.Window.KeyTextInput("after");
        Pump();
        var lastCell = table.Rows[^1].Cells[^1];
        using (new FluentAssertions.Execution.AssertionScope())
        {
            cellAfterRight.Should().BeNull("Right after the last cell text must reach the following body paragraph");
            lastCell.PlainText.Should().Be("cell", "continued body typing must not append inside the last cell");
            var tailText = (host.Document.Blocks.LastOrDefault() as Paragraph)?.PlainText;
            tailText.Should().Be("after");
        }
        var tail = Assert.IsType<Paragraph>(host.Document.Blocks[^1]);
        host.AssertPrefix();
        host.View.CaretPositionForTest.Should().Be((2, 5));

        host.View.Undo(); Pump();
        Assert.Empty(tail.PlainText); Assert.Equal("cell", lastCell.PlainText);
        host.View.CellCaretInfo.Should().BeNull();
        host.View.CaretPositionForTest.Should().Be((2, 0));
        host.View.Undo(); Pump();
        Assert.Empty(lastCell.PlainText);
        host.View.CellCaretInfo.Should().Be((1, rows - 1, columns - 1, 0, 0));
        host.View.Undo(); Pump();
        host.AssertOriginal(); Assert.False(host.View.CanUndo);
        host.View.CellCaretInfo.Should().BeNull();
        host.View.CaretPositionForTest.Should().Be(host.OriginalCaret);

        host.View.Redo(); Pump();
        Assert.Same(table, host.Document.Blocks[1]); Assert.Same(tail, host.Document.Blocks[2]);
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        host.View.Redo(); Pump();
        Assert.Equal("cell", lastCell.PlainText);
        host.View.CellCaretInfo.Should().Be((1, rows - 1, columns - 1, 0, 4));
        host.View.Redo(); Pump();
        Assert.Equal("after", tail.PlainText); Assert.Equal("cell", lastCell.PlainText);
        host.View.CellCaretInfo.Should().BeNull();
        host.View.CaretPositionForTest.Should().Be((2, 5));
        host.AssertPrefix();
    });

    [Fact]
    public Task InsertionAndHistoryPublishOnlyTheFinalTableTailAndFirstCellCaret() => Run(() =>
    {
        using var host = new Host();
        var observed = new List<Observation>();
        host.View.DocumentChanged += () => observed.Add(new(host.Document.Blocks.ToArray(), host.View.CellCaretInfo,
            host.View.CaretPositionForTest, host.View.CanUndo, host.View.CanRedo));
        host.View.InsertTable(1, 1); Pump();
        var inserted = Assert.Single(observed);
        Assert.Equal(3, inserted.Blocks.Length);
        var table = Assert.IsType<Table>(inserted.Blocks[1]);
        var tail = Assert.IsType<Paragraph>(inserted.Blocks[2]);
        Assert.Same(host.Before, inserted.Blocks[0]); Assert.Empty(tail.PlainText);
        inserted.Cell.Should().Be((1, 0, 0, 0, 0)); inserted.Body.Should().Be((1, 0));
        Assert.True(inserted.CanUndo); Assert.False(inserted.CanRedo);

        observed.Clear(); host.View.Undo(); Pump();
        var undone = Assert.Single(observed);
        Assert.Single(undone.Blocks); Assert.Same(host.Before, undone.Blocks[0]);
        Assert.Null(undone.Cell); Assert.Equal(host.OriginalCaret, undone.Body);
        Assert.False(undone.CanUndo); Assert.True(undone.CanRedo); host.AssertOriginal();

        observed.Clear(); host.View.Redo(); Pump();
        var redone = Assert.Single(observed);
        Assert.Equal(3, redone.Blocks.Length);
        Assert.Same(table, redone.Blocks[1]); Assert.Same(tail, redone.Blocks[2]);
        redone.Cell.Should().Be((1, 0, 0, 0, 0)); redone.Body.Should().Be((1, 0));
        Assert.True(redone.CanUndo); Assert.False(redone.CanRedo); host.AssertPrefix();
    });

    [Theory]
    [InlineData("")]
    [InlineData("before")]
    public Task EndInsertionKeepsThePrecedingParagraphAndItsRunEvenWhenEmpty(string text) => Run(() =>
    {
        using var host = new Host(before: text);
        host.View.InsertTable(1, 1); Pump();
        Assert.Equal(3, host.Document.Blocks.Count); host.AssertPrefix();
        Assert.IsType<Table>(host.Document.Blocks[1]);
        Assert.Empty(Assert.IsType<Paragraph>(host.Document.Blocks[2]).PlainText);
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        host.View.Undo(); Pump(); host.AssertOriginal();
    });

    [Fact]
    public Task ExistingFollowingParagraphRetainsIdentityAndReceivesCellExitCaret() => Run(() =>
    {
        using var host = new Host(withAfter: true);
        var after = Assert.IsType<Paragraph>(host.Document.Blocks[1]);
        var run = Assert.Single(after.Runs); var formatting = run.Formatting;
        host.View.InsertTable(1, 1);
        host.Window.KeyTextInput("cell"); host.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null); Pump();
        Assert.Equal(3, host.Document.Blocks.Count); Assert.Same(after, host.Document.Blocks[2]);
        Assert.Same(run, Assert.Single(after.Runs)); Assert.Same(formatting, run.Formatting);
        Assert.Equal("after", after.PlainText); host.AssertPrefix();
        host.View.CellCaretInfo.Should().BeNull(); host.View.CaretPositionForTest.Should().Be((2, 0));
    });

    [Fact]
    public Task LoadingASourceEndingInATableDoesNotMaterializeOrDirtyAnExtraParagraph() => Run(() =>
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var before = new Paragraph("source"); var table = Table.Create(1, 1);
        document.Blocks.Add(before); document.Blocks.Add(table);
        var original = document.Blocks.ToArray(); var originalText = document.PlainText;
        var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(816, 4000));
        Assert.Equal(original, document.Blocks); Assert.Same(table, document.Blocks[^1]);
        Assert.Equal(originalText, document.PlainText); Assert.False(view.CanUndo); Assert.False(view.CanRedo);
    });

    [Fact]
    public Task LockedEndInsertionLeavesTopologyHistoryCaretAndNotificationsUnchanged() => Run(() =>
    {
        using var host = new Host(locked: true);
        var changed = 0; var caretMoved = 0;
        host.View.DocumentChanged += () => changed++;
        host.View.CaretMoved += () => caretMoved++;
        host.View.InsertTable(2, 2); Pump();
        host.AssertOriginal(); host.View.CaretPositionForTest.Should().Be(host.OriginalCaret);
        Assert.Null(host.View.CellCaretInfo); Assert.False(host.View.CanUndo); Assert.False(host.View.CanRedo);
        Assert.Equal(0, changed); Assert.Equal(0, caretMoved);
    });

    [Fact]
    public Task PlainTabAtTheLastCellStillAddsARowAndUndoKeepsTheExistingTail() => Run(() =>
    {
        using var host = new Host(withAfter: true);
        var tail = host.Document.Blocks[1]; host.View.InsertTable(1, 1);
        var table = Assert.IsType<Table>(host.Document.Blocks[1]);
        host.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t"); Pump();
        Assert.Equal(2, table.Rows.Count); Assert.Same(tail, host.Document.Blocks[2]);
        host.View.CellCaretInfo.Should().Be((1, 1, 0, 0, 0));
        host.View.Undo(); Pump();
        Assert.Single(table.Rows); Assert.Same(tail, host.Document.Blocks[2]); host.AssertPrefix();
    });

    [Fact]
    public Task EnterStillSplitsTheCurrentCellAndUndoRestoresItsCaret() => Run(() =>
    {
        using var host = new Host(withAfter: true);
        var tail = host.Document.Blocks[1]; host.View.InsertTable(1, 1);
        var table = Assert.IsType<Table>(host.Document.Blocks[1]);
        host.Window.KeyTextInput("abcd"); host.Window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null); host.Window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        host.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r"); Pump();
        var cell = table.Rows[0].Cells[0];
        Assert.Equal(new[] { "ab", "cd" }, cell.Paragraphs.Select(paragraph => paragraph.PlainText));
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 1, 0)); Assert.Same(tail, host.Document.Blocks[2]);
        host.View.Undo(); Pump();
        Assert.Equal("abcd", Assert.Single(cell.Paragraphs).PlainText);
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 2)); host.AssertPrefix();
    });

    private sealed record Observation(Block[] Blocks, (int, int, int, int, int)? Cell,
        (int, int) Body, bool CanUndo, bool CanRedo);

    private sealed class Host : IDisposable
    {
        public TextDocument Document { get; } = TextDocument.CreateEmpty();
        public DocumentView View { get; } = new();
        public Window Window { get; }
        public Paragraph Before { get; } = new();
        public (int, int) OriginalCaret { get; }
        private readonly Run _run;
        private readonly RunFormatting _formatting;
        private readonly int _originalCount;
        private readonly string _originalText;

        public Host(string before = "before", bool withAfter = false, bool locked = false)
        {
            _originalText = before; _formatting = RunFormatting.Default with { Bold = true };
            _run = new Run(before, _formatting); Before.Runs.Add(_run);
            Document.Blocks.Clear(); Document.Blocks.Add(Before);
            if (withAfter) Document.Blocks.Add(new Paragraph("after"));
            _originalCount = Document.Blocks.Count; Document.MarkedAsFinal = locked;
            View.LoadDocument(Document); Window = new Window { Width = 900, Height = 650, Content = View };
            Window.Show(); Pump(); Assert.True(View.Focus());
            Window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null); Pump();
            Assert.True(View.IsFocused); Assert.Same(Window, TopLevel.GetTopLevel(View));
            OriginalCaret = View.CaretPositionForTest;
            Assert.Equal((0, before.Length), OriginalCaret);
        }

        public void AssertPrefix()
        {
            Assert.Same(Before, Document.Blocks[0]); Assert.Equal(_originalText, Before.PlainText);
            Assert.Same(_run, Assert.Single(Before.Runs)); Assert.Same(_formatting, _run.Formatting);
        }

        public void AssertOriginal() { Assert.Equal(_originalCount, Document.Blocks.Count); AssertPrefix(); }
        public void Dispose() { Window.Close(); Pump(); }
    }

    private static void Pump() { for (var index = 0; index < 4; index++) Dispatcher.UIThread.RunJobs(); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
