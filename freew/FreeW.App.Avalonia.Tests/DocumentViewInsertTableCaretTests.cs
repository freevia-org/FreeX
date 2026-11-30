using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewInsertTableCaretTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(2, 5)]
    public Task InsertTable_ImmediateInputBelongsToFirstCellAndPreservesBody(int rows, int columns) =>
        Session.Dispatch(() =>
        {
            using var host = new Host();
            host.View.InsertTable(rows, columns);
            host.Window.KeyTextInput("x");
            Pump();

            var table = host.AssertBodyAndTable(rows, columns);
            Assert.Equal("x", table.Rows[0].Cells[0].PlainText);
            Assert.All(table.Rows.SelectMany(row => row.Cells).Skip(1), cell => Assert.Empty(cell.PlainText));
            host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 1));
        }, CancellationToken.None);

    [Fact]
    public Task InsertTable_InsertionOnlyRedoOwnsFirstCellBeforeAnyTyping() => Session.Dispatch(() =>
    {
        using var host = new Host();
        host.View.InsertTable(2, 2);
        host.View.Undo();
        host.AssertOriginalBody();
        Assert.Null(host.View.CellCaretInfo);
        Assert.Equal((0, 3), host.View.CaretPositionForTest);
        Assert.False(host.View.CanUndo);

        host.View.Redo();
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        host.Window.KeyTextInput("q");
        Pump();
        var table = host.AssertBodyAndTable(2, 2);
        Assert.Equal("q", table.Rows[0].Cells[0].PlainText);
    }, CancellationToken.None);

    [Fact]
    public Task InsertTable_AndCellTypingHaveSeparateCaretAwareUndoRedoEntries() => Session.Dispatch(() =>
    {
        using var host = new Host();
        host.View.InsertTable(2, 2);
        host.Window.KeyTextInput("x");
        Pump();
        Assert.Equal("x", host.AssertBodyAndTable(2, 2).Rows[0].Cells[0].PlainText);

        host.View.Undo();
        Assert.Empty(host.AssertBodyAndTable(2, 2).Rows[0].Cells[0].PlainText);
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        host.View.Undo();
        host.AssertOriginalBody();
        Assert.Null(host.View.CellCaretInfo);
        Assert.Equal((0, 3), host.View.CaretPositionForTest);
        Assert.False(host.View.CanUndo);

        host.View.Redo();
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        host.View.Redo();
        Assert.Equal("x", host.AssertBodyAndTable(2, 2).Rows[0].Cells[0].PlainText);
        host.View.CellCaretInfo.Should().Be((1, 0, 0, 0, 1));
        host.Window.KeyTextInput("y");
        Pump();
        Assert.Equal("xy", host.AssertBodyAndTable(2, 2).Rows[0].Cells[0].PlainText);
    }, CancellationToken.None);

    [Fact]
    public Task InsertTable_LockedDocumentDoesNotChangeSourceCaretHistoryOrEvents() => Session.Dispatch(() =>
    {
        using var host = new Host(locked: true);
        var changed = 0;
        var caretMoved = 0;
        host.View.DocumentChanged += () => changed++;
        host.View.CaretMoved += () => caretMoved++;
        host.View.InsertTable(2, 2);
        Pump();

        host.AssertOriginalBody();
        Assert.Null(host.View.CellCaretInfo);
        Assert.Equal((0, 3), host.View.CaretPositionForTest);
        Assert.False(host.View.CanUndo);
        Assert.False(host.View.CanRedo);
        Assert.Equal(0, changed);
        Assert.Equal(0, caretMoved);
    }, CancellationToken.None);

    [Fact]
    public Task InsertTable_ChangedObserversSeeTheFinalInsertionAndHistoryCaret() => Session.Dispatch(() =>
    {
        using var host = new Host();
        var observations = new List<((int, int, int, int, int)? Cell, (int, int) Body, int Blocks)>();
        host.View.DocumentChanged += () => observations.Add((host.View.CellCaretInfo,
            host.View.CaretPositionForTest, host.View.Document.Blocks.Count));
        host.View.InsertTable(2, 2);
        Assert.Single(observations);
        observations[0].Cell.Should().Be((1, 0, 0, 0, 0));
        Assert.Equal((1, 0), observations[0].Body);
        Assert.Equal(3, observations[0].Blocks);

        observations.Clear();
        host.View.Undo();
        Assert.Single(observations);
        Assert.Equal(((int, int, int, int, int)?)null, observations[0].Cell);
        Assert.Equal((0, 3), observations[0].Body);
        Assert.Equal(2, observations[0].Blocks);

        observations.Clear();
        host.View.Redo();
        Assert.Single(observations);
        observations[0].Cell.Should().Be((1, 0, 0, 0, 0));
        Assert.Equal((1, 0), observations[0].Body);
        Assert.Equal(3, observations[0].Blocks);
    }, CancellationToken.None);

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    [InlineData("header-cell")]
    [InlineData("footer-cell")]
    [InlineData("shape")]
    public Task InsertTable_UnsupportedStoryDoesNotMutateBodyOwnerOrHistory(string story) =>
        Session.Dispatch(() =>
        {
            using var host = new Host(story: story);
            var blocks = host.View.Document.Blocks.ToArray();
            var sourceText = host.View.Document.PlainText;
            var header = host.View.Document.Header;
            var footer = host.View.Document.Footer;
            var headerText = header?.PlainText;
            var footerText = footer?.PlainText;
            var headerCaret = host.View.HeaderFooterCaretInfo;
            var shapeCaret = host.View.ShapeTextCaretInfo;
            var bodyCaret = host.View.CaretPositionForTest;
            var changed = 0;
            var caretMoved = 0;
            host.View.DocumentChanged += () => changed++;
            host.View.CaretMoved += () => caretMoved++;

            host.View.InsertTable(2, 2);
            Pump();

            Assert.Equal(blocks, host.View.Document.Blocks);
            Assert.Equal(sourceText, host.View.Document.PlainText);
            Assert.Same(header, host.View.Document.Header);
            Assert.Same(footer, host.View.Document.Footer);
            Assert.Equal(headerText, header?.PlainText);
            Assert.Equal(footerText, footer?.PlainText);
            Assert.Equal(headerCaret, host.View.HeaderFooterCaretInfo);
            Assert.Equal(shapeCaret, host.View.ShapeTextCaretInfo);
            Assert.Equal(bodyCaret, host.View.CaretPositionForTest);
            Assert.Null(host.View.CellCaretInfo);
            Assert.False(host.View.CanUndo);
            Assert.False(host.View.CanRedo);
            Assert.Equal(0, changed);
            Assert.Equal(0, caretMoved);
        }, CancellationToken.None);

    private sealed class Host : IDisposable
    {
        public Window Window { get; }
        public DocumentView View { get; } = new();
        private readonly Paragraph _before = new("before");
        private readonly Paragraph _after = new("after");
        private readonly Run _sourceRun;
        private readonly RunFormatting _sourceFormatting;

        public Host(bool locked = false, string story = "body")
        {
            _sourceRun = _before.Runs[0];
            _sourceRun.Formatting = _sourceRun.Formatting with { Bold = true };
            _sourceFormatting = _sourceRun.Formatting;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(_before);
            document.Blocks.Add(_after);
            document.MarkedAsFinal = locked;
            if (story.StartsWith("header", StringComparison.Ordinal) || story.StartsWith("footer", StringComparison.Ordinal))
            {
                HeaderFooter headerFooter;
                if (story.EndsWith("-cell", StringComparison.Ordinal))
                {
                    var table = Table.Create(1, 1);
                    table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("cell"));
                    headerFooter = HeaderFooter.FromOrderedBlocks([table]);
                    Assert.Same(table.Rows[0].Cells[0].Paragraphs[0], Assert.Single(headerFooter.Paragraphs));
                }
                else
                    headerFooter = new HeaderFooter("story");
                if (story.StartsWith("footer", StringComparison.Ordinal))
                    document.FinalSectionHeadersFooters.Footer = headerFooter;
                else
                    document.FinalSectionHeadersFooters.Header = headerFooter;
            }
            else if (story == "shape")
            {
                var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
                { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
                shape.TextParagraphs.Add(new Paragraph("shape"));
                _before.Runs.Add(new Run(shape.PlainText) { Shape = shape });
            }
            View.LoadDocument(document);
            Window = new Window { Width = 900, Height = 650, Content = View };
            Window.Show();
            Pump();
            Assert.True(View.Focus());
            View.MoveCaretToBlockForTest(0, 3);
            if (story.StartsWith("header", StringComparison.Ordinal) || story.StartsWith("footer", StringComparison.Ordinal))
            {
                View.PlaceCaretInHeaderFooter(story.StartsWith("footer", StringComparison.Ordinal), 0, 2);
                Assert.True(View.IsHeaderFooterCaretActive);
                Assert.NotNull(View.HeaderFooterCaretInfo);
            }
            else if (story == "shape")
            {
                View.SelectFloating(0, 1);
                Assert.True(View.EnterSelectedShapeTextEditing());
                Assert.NotNull(View.ShapeTextCaretInfo);
            }
        }

        public Table AssertBodyAndTable(int rows, int columns)
        {
            Assert.Equal(3, View.Document.Blocks.Count);
            AssertBody(0, 2);
            var table = Assert.IsType<Table>(View.Document.Blocks[1]);
            Assert.Equal(rows, table.Rows.Count);
            Assert.Equal(columns, table.ColumnCount);
            Assert.True(table.Formatting.Borders);
            Assert.True(table.Formatting.HeaderRow);
            return table;
        }

        public void AssertOriginalBody()
        {
            Assert.Equal(2, View.Document.Blocks.Count);
            AssertBody(0, 1);
        }

        private void AssertBody(int beforeIndex, int afterIndex)
        {
            Assert.Same(_before, View.Document.Blocks[beforeIndex]);
            Assert.Same(_after, View.Document.Blocks[afterIndex]);
            Assert.Equal("before", _before.PlainText);
            Assert.Equal("after", _after.PlainText);
            Assert.Same(_sourceRun, Assert.Single(_before.Runs));
            Assert.Equal(_sourceFormatting, _sourceRun.Formatting);
        }

        public void Dispose()
        {
            Window.Close();
            Pump();
        }
    }

    private static void Pump()
    {
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
    }
}
