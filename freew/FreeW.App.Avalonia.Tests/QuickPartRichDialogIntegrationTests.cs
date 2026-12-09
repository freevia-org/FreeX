using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Free.Shared.AppServices;
using FluentAssertions;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class QuickPartRichDialogIntegrationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task BothNativeDialogsRequireAnExplicitRichInsertionConsumer() => Session.Dispatch(() =>
    {
        var library = QuickPartLibrary.LoadFromPath(null);
        library.TrySaveEntry(QuickPart.FromRichContent("Rich", Content())).Should().BeTrue();
        var plainPicker = new QuickPartDialog(new QuickPartInsertSession(library));
        var richPicker = new QuickPartDialog(new QuickPartInsertSession(library, supportsRichContent: true));
        DefaultButton(plainPicker).IsEnabled.Should().BeFalse();
        DefaultButton(richPicker).IsEnabled.Should().BeTrue();
        var plainOrganizer = new BuildingBlocksOrganizerDialog(library);
        var richOrganizer = new BuildingBlocksOrganizerDialog(library, supportsRichContent: true);
        DefaultButton(plainOrganizer).IsEnabled.Should().BeFalse();
        DefaultButton(richOrganizer).IsEnabled.Should().BeTrue();
        plainPicker.Action.Should().BeNull(); richPicker.Action.Should().BeNull();
    }, CancellationToken.None);

    [Fact]
    public Task AChangedDisplayedEntryCannotBecomeADifferentInsertionAndShowsARefusal() => Session.Dispatch(() =>
    {
        var library = QuickPartLibrary.LoadFromPath(null);
        library.Save(new QuickPart("Bravo", ["displayed original"]));
        library.Save(new QuickPart("Delta", ["unchanged"]));
        var dialog = new QuickPartDialog(new QuickPartInsertSession(library));
        var list = dialog.GetLogicalDescendants().OfType<ListBox>().Single();
        var insert = DefaultButton(dialog);
        library.Save(new QuickPart("Alpha", ["new first item"]));
        library.Save(new QuickPart("Bravo", ["redefined"]));
        list.SelectedIndex = 0;
        insert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.Action.Should().BeNull(); insert.IsEnabled.Should().BeFalse();
        dialog.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text)
            .Should().Contain(QuickPartCommandPlanner.ResolveText(UiText.Get).InsertionRefusalMessage);
        // Selection changes still refer to the displayed Delta, rather than a shifted new index.
        list.SelectedIndex = 1; insert.IsEnabled.Should().BeTrue();
        list.Items.Cast<string>().Should().Equal("Bravo", "Delta");
    }, CancellationToken.None);

    private static Button DefaultButton(Window window) =>
        window.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheShellInsertsTheRichPayloadOrRefusesItsChangedOriginalSelection(bool stale) => Session.Dispatch(async () =>
    {
        var library = QuickPartLibrary.LoadFromPath(null);
        library.TrySaveEntry(QuickPart.FromRichContent("Rich", Content())).Should().BeTrue();
        var window = CreateWindow(library, "beforeOLDafter");
        try
        {
            window.Editor.SetSelectionRangePublic(0, 6, 0, 9); window.Editor.Focus();
            var workflow = Invoke(window, "OpenQuickPartDialogAsync");
            var picker = await OwnedDialog<QuickPartDialog>(window);
            DefaultButton(picker).IsEnabled.Should().BeTrue();
            if (stale) window.Editor.SetSelectionRangePublic(0, 0, 0, 0);
            DefaultButton(picker).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (stale)
            {
                var refusal = await OwnedDialog<FreeWInfoDialog>(window);
                refusal.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text)
                    .Should().Contain(QuickPartCommandPlanner.ResolveText(UiText.Get).InsertionRefusalMessage);
                refusal.Close();
            }
            await workflow.WaitAsync(TimeSpan.FromSeconds(10));
            window.Editor.Document.Paragraphs.Single().PlainText.Should().Be(stale ? "beforeOLDafter" : "beforesavedafter");
            if (stale) window.Editor.CanUndo.Should().BeFalse();
            else
            {
                var inserted = window.Editor.Document.Paragraphs.Single().Runs.Single(run => run.Text == "saved");
                inserted.Formatting.Bold.Should().BeTrue(); inserted.Formatting.ColorHex.Should().Be("#224466");
                inserted.Formatting.FontSizePt.Should().Be(17);
                window.Editor.Undo(); window.Editor.Document.Paragraphs.Single().PlainText.Should().Be("beforeOLDafter");
                window.Editor.SelectedText.Should().Be("OLD"); window.Editor.CanUndo.Should().BeFalse();
            }
        }
        finally { foreach (var child in window.OwnedWindows.ToArray()) child.Close(); window.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task TheShellNamesTheAlreadyCapturedRichContentInsteadOfReadingTheLaterSource() => Session.Dispatch(async () =>
    {
        var library = QuickPartLibrary.LoadFromPath(null); var window = CreateWindow(library, "saved");
        try
        {
            window.Editor.SetSelectionRangePublic(0, 0, 0, 5); window.Editor.Focus();
            var workflow = Invoke(window, "SaveQuickPartSelectionAsync");
            var naming = await OwnedDialog<QuickPartNameDialog>(window);
            window.Editor.Document.Paragraphs.Single().Runs[0].Text = "changed after capture";
            naming.GetLogicalDescendants().OfType<TextBox>().Single().Text = "Captured";
            DefaultButton(naming).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await workflow.WaitAsync(TimeSpan.FromSeconds(10));
            var part = library.GetEntry(new("Captured"))!.Part!;
            part.RichContent.Should().NotBeNull(); part.Text.Should().Be("saved");
            window.Editor.Document.Paragraphs.Single().PlainText.Should().Be("changed after capture");
            window.Editor.CanUndo.Should().BeFalse("saving a library entry does not edit the source document");
        }
        finally { foreach (var child in window.OwnedWindows.ToArray()) child.Close(); window.Close(); }
    }, CancellationToken.None);

    private static MainWindow CreateWindow(QuickPartLibrary library, string text)
    {
        var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
            promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
            suppressStartupRecoveryOffer: true, quickPartLibrary: library);
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph(text));
        window.Editor.LoadDocument(document); window.Show();
        window.Editor.Measure(new Size(800, 1200));
        return window;
    }

    private static Task Invoke(MainWindow window, string name) =>
        (Task)typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;

    private static async Task<T> OwnedDialog<T>(MainWindow window) where T : Window
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (window.OwnedWindows.OfType<T>().SingleOrDefault() is { } dialog) return dialog;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            await Task.Delay(1);
        }
        throw new InvalidOperationException("The expected headless child dialog did not open: " + typeof(T).Name);
    }

    private static QuickPartRichContent Content()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var paragraph = new Paragraph("saved");
        paragraph.Runs[0].Formatting = new RunFormatting
            { Bold = true, ColorHex = "#224466", FontSizePt = 17, FontFamily = "Cambria" };
        document.Blocks.Add(paragraph);
        var result = QuickPartRichCapture.Capture(document, [new(paragraph, 0, 5, false)]);
        result.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        return result.Content!;
    }
}
