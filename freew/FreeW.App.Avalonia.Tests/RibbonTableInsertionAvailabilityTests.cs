using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RibbonTableInsertionAvailabilityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public void ExistingTablePortConstructorAndDeconstructionKeepDefaultAvailability()
    {
        var inserted = new List<(int, int)>();
        Action<int, int> insert = (rows, columns) => inserted.Add((rows, columns));
        var ports = new TableInsertionRibbonPorts(insert);
        ports.Deconstruct(out var originalDelegate);
        Assert.Same(insert, originalDelegate);
        var registry = new RibbonCommandRegistry();
        TableInsertionRibbonWorkflow.Register(registry, ports);
        Assert.True(registry.TryGet("freew.table", out var command));
        Assert.True(State(command!).IsEnabled);
        command!.Execute(RibbonCommandContext.Empty);
        Assert.Equal((2, 2), Assert.Single(inserted));
    }

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    [InlineData("header-cell")]
    [InlineData("footer-cell")]
    [InlineData("shape")]
    public Task TableAvailabilityRefreshesAcrossBodyAndUnsupportedOwnerTransitions(string story) =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true) { Width = 1500, Height = 900 };
            try
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                var body = new Paragraph("body");
                var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
                { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
                shape.TextParagraphs.Add(new Paragraph("shape"));
                body.Runs.Add(new Run(shape.PlainText) { Shape = shape });
                document.Blocks.Add(body);
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("cell"));
                var headerFooter = story.EndsWith("-cell", StringComparison.Ordinal)
                    ? HeaderFooter.FromOrderedBlocks([table]) : new HeaderFooter("story");
                if (story.StartsWith("footer", StringComparison.Ordinal))
                    document.FinalSectionHeadersFooters.Footer = headerFooter;
                else
                    document.FinalSectionHeadersFooters.Header = headerFooter;
                window.Editor.LoadDocument(document);
                window.Show();
                var tabs = Assert.IsType<TabControl>(window.RibbonControlForTest);
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "insert"));
                window.KeyTextInput(string.Empty);
                Pump();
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

                if (story == "shape")
                {
                    window.Editor.SelectFloating(0, 1);
                    Assert.True(window.Editor.EnterSelectedShapeTextEditing());
                    Assert.NotNull(window.Editor.ShapeTextCaretInfo);
                }
                else
                {
                    window.Editor.PlaceCaretInHeaderFooter(story.StartsWith("footer", StringComparison.Ordinal), 0, 2);
                    Assert.True(window.Editor.IsHeaderFooterCaretActive);
                }
                Pump();
                var disabledButton = !button.IsEnabled;
                var disabledCommands = commands.Select(command => !State(command).IsEnabled).ToArray();
                Assert.True(disabledButton, "CaretMoved must refresh the visible Table button without a manual SyncToggleStates call.");
                Assert.All(disabledCommands, disabled => Assert.True(disabled));
                var originalText = document.PlainText;
                var originalHeader = document.Header;
                var originalFooter = document.Footer;
                foreach (var command in commands)
                    command.Execute(RibbonCommandContext.Empty);
                Assert.Single(document.Blocks);
                Assert.Same(body, document.Blocks[0]);
                Assert.Equal(originalText, document.PlainText);
                Assert.Same(originalHeader, document.Header);
                Assert.Same(originalFooter, document.Footer);
                Assert.False(window.Editor.CanUndo);

                if (story == "shape")
                    window.Editor.ExitShapeTextEditing();
                else
                    window.Editor.ExitHeaderFooterCaret();
                Pump();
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
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
    }
}
