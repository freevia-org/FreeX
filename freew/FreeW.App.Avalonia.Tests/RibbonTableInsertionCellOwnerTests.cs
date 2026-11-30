using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Presentation.Options;

namespace FreeW.App.Avalonia.Tests;

public sealed class RibbonTableInsertionCellOwnerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LiveTableCommandsBecomeUnavailableWhenCellOrRangeOwnsEditing(bool rectangularSelection) =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true) { Width = 1500, Height = 900 };
            try
            {
                var document = DocumentViewTableInsertionOwnerTests.CreateDocument();
                window.Editor.LoadDocument(document);
                window.Show();
                var tabs = Assert.IsType<TabControl>(window.RibbonControlForTest);
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "insert"));
                window.KeyTextInput(string.Empty);
                Pump();
                window.Editor.MoveCaretToBlockForTest(0, 3);
                var button = tabs.GetVisualDescendants().OfType<Button>()
                    .Single(item => Equals(item.Tag, "freew.table") && item.IsEffectivelyVisible);
                var registry = window.RibbonRegistryForTests!;
                var commands = new[] { "freew.table", "freew.table-2x2", "freew.table-3x3",
                    "freew.table-4x4", "freew.table-5x2", "freew.insert-table" }
                    .Select(id =>
                    {
                        Assert.True(registry.TryGet(new RibbonCommandId(id), out var command));
                        return command!;
                    }).ToArray();
                Assert.True(button.IsEnabled);
                Assert.All(commands, command => Assert.True(State(command).IsEnabled));

                DocumentViewTableInsertionOwnerTests.EnterOwner(window.Editor, rectangularSelection);
                Pump();
                Assert.False(button.IsEnabled,
                    "the visible Table button must refresh from the real owner-change event");
                Assert.All(commands, command => Assert.False(State(command).IsEnabled));
                var originalBlocks = document.Blocks.ToArray();
                var originalText = document.PlainText;
                var bodyCaret = window.Editor.CaretPositionForTest;
                var cellCaret = window.Editor.CellCaretInfo;
                var selectedCells = window.Editor.SelectedCellRange;
                foreach (var command in commands)
                    command.Execute(RibbonCommandContext.Empty);
                Assert.Equal(originalBlocks, document.Blocks);
                Assert.Equal(originalText, document.PlainText);
                Assert.Equal(bodyCaret, window.Editor.CaretPositionForTest);
                Assert.Equal(cellCaret, window.Editor.CellCaretInfo);
                Assert.Equal(selectedCells, window.Editor.SelectedCellRange);
                Assert.False(window.Editor.CanUndo);

                // Return through the real pointer route, which owns clearing alternate cell/range
                // selection. A test-only caret setter would leave a rectangular owner behind.
                var bodyGlyph = window.Editor.GetPlacedForBlock(0).First(glyph => glyph.Ch == 'b');
                var bodyPoint = window.Editor.TranslatePoint(new Point(
                    bodyGlyph.X + Math.Max(1, bodyGlyph.W) / 2,
                    bodyGlyph.Y + bodyGlyph.LineHeight / 2), window)
                    ?? throw new InvalidOperationException("Body glyph has no window transform.");
                window.MouseDown(bodyPoint, MouseButton.Left);
                window.MouseUp(bodyPoint, MouseButton.Left);
                Pump();
                Assert.Null(window.Editor.CellCaretInfo);
                Assert.Null(window.Editor.SelectedCellRange);
                Assert.Equal(0, window.Editor.CaretPositionForTest.Item1);
                Assert.True(window.Editor.CanInsertTable);
                Assert.True(button.IsEnabled);
                Assert.All(commands, command => Assert.True(State(command).IsEnabled));
            }
            finally
            {
                window.Close();
                Pump();
            }
        }, CancellationToken.None);

    private static RibbonCommandState State(IRibbonCommand command) =>
        command is IRibbonStatefulCommand stateful ? stateful.GetState() : new RibbonCommandState();

    private static void Pump()
    {
        for (var index = 0; index < 4; index++)
            Dispatcher.UIThread.RunJobs();
    }
}
