using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

// This project's authored test-support reference is intentional. These are headless shell/dialog
// controls, not evidence for the shipping test-support=false binary or physical Cocoa input.
public sealed class QuickPartSimpleFieldShellWorkflowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(RunFieldKind.Date, true, false, false)]
    [InlineData(RunFieldKind.Time, false, true, false)]
    [InlineData(RunFieldKind.PageNumber, true, true, true)]
    public Task RegisteredSaveAndPickerPreserveTypedFieldDataOrRefuseAStaleOriginalSelection(
        RunFieldKind kind, bool locked, bool codeVisible, bool stale) => Session.Dispatch(async () =>
    {
        using var temporary = new TestTemporaryDirectory("freew-field-shell-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path);
        var application = global::Avalonia.Application.Current!;
        var theme = new FluentTheme(); application.Styles.Add(theme);
        var windows = new List<MainWindow>(); var autosaves = new List<FreeWAutosaveSession>();
        const string cache = "AUTHORED_FIELD_CACHE";
        var source = Document();
        var raw = new RunFormatting { FontFamily = "Cambria", FontSizePt = 16, Italic = true, ColorHex = "#734126" };
        var field = new Run(cache, raw)
            { StyleId = "FieldStyle", FieldKind = kind, FieldLocked = locked, FieldCodeVisible = codeVisible };
        var sourceParagraph = new Paragraph { Runs = { field } }; source.Blocks.Add(sourceParagraph);
        var sourceStyle = source.Styles["FieldStyle"];
        AssertDocx(source, kind, cache, locked);
        try
        {
            var sourceWindow = CreateWindow(library, source, "source");
            sourceWindow.Editor.Focus().Should().BeTrue(); sourceWindow.Editor.SelectAllText();
            sourceWindow.Editor.SelectedText.Should().NotBeNullOrEmpty();
            sourceWindow.Editor.CanUndo.Should().BeFalse();
            Command(sourceWindow, "freew.save-quickpart").Execute(RibbonCommandContext.Empty);
            var naming = await OwnedDialog<QuickPartNameDialog>(sourceWindow);
            // The real save handler has already captured the field before it awaits this dialog.
            field.Text = "LATER_SOURCE_CACHE";
            naming.GetLogicalDescendants().OfType<TextBox>().Single().Text = "SavedField";
            DefaultButton(naming).IsEnabled.Should().BeTrue();
            DefaultButton(naming).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => library.Get("SavedField") is not null && sourceWindow.OwnedWindows.Count == 0);
            sourceWindow.Editor.CanUndo.Should().BeFalse(); field.Text.Should().Be("LATER_SOURCE_CACHE");
            field.Formatting.Should().BeSameAs(raw); sourceParagraph.Runs.Single().Should().BeSameAs(field);
            source.Styles["FieldStyle"].Should().BeSameAs(sourceStyle);

            using (var json = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var entry = json.RootElement.EnumerateArray().ToArray().Should().ContainSingle().Which;
                entry.GetProperty("Name").GetString().Should().Be("SavedField");
                var rich = entry.GetProperty("RichContent"); rich.GetProperty("Kind").GetString().Should().Be("ParagraphFragment");
                var data = rich.GetProperty("Data"); data.GetProperty("Version").GetInt32().Should().Be(2);
                var run = data.GetProperty("Paragraphs")[0].GetProperty("Runs")[0];
                run.GetProperty("Text").GetString().Should().Be(cache); run.GetProperty("StyleId").GetString().Should().Be("FieldStyle");
                var simple = run.GetProperty("SimpleField"); simple.GetProperty("Kind").GetString().Should().Be(kind.ToString());
                simple.GetProperty("Locked").GetBoolean().Should().Be(locked);
                simple.GetProperty("CodeVisible").GetBoolean().Should().Be(codeVisible);
            }
            await Close(sourceWindow);
            var fresh = QuickPartLibrary.LoadFromPath(path);
            var saved = fresh.Get("SavedField"); saved.Should().NotBeNull(); saved!.RichContent.Should().NotBeNull();
            var storedField = saved.RichContent!.Materialize().Document.Paragraphs.Single().Runs.Single();
            AssertField(storedField, kind, cache, locked, codeVisible); storedField.Should().NotBeSameAs(field);
            var beforeFile = File.ReadAllBytes(path);
            var destination = TextDocument.CreateEmpty(); destination.Blocks.Clear();
            var originalParagraph = new Paragraph("beforeOLDafter"); destination.Blocks.Add(originalParagraph);
            var originalRun = originalParagraph.Runs.Single(); var catalog = destination.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
            var targetWindow = CreateWindow(fresh, destination, "target");
            targetWindow.Editor.FindNext("OLD").Should().BeTrue(); targetWindow.Editor.SelectedText.Should().Be("OLD");
            targetWindow.Editor.CanUndo.Should().BeFalse();
            Command(targetWindow, "freew.insert-quickpart").Execute(RibbonCommandContext.Empty);
            var picker = await OwnedDialog<QuickPartDialog>(targetWindow);
            DefaultButton(picker).IsEnabled.Should().BeTrue();
            if (stale)
            {
                targetWindow.Editor.FindNext("before").Should().BeTrue();
                targetWindow.Editor.SelectedText.Should().Be("before");
            }
            DefaultButton(picker).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (stale)
            {
                var refusal = await OwnedDialog<FreeWInfoDialog>(targetWindow);
                refusal.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text)
                    .Should().Contain(QuickPartCommandPlanner.ResolveText(UiText.Get).InsertionRefusalMessage);
                refusal.Close(); await Until(() => targetWindow.OwnedWindows.Count == 0);
                destination.Paragraphs.Single().Should().BeSameAs(originalParagraph);
                originalParagraph.Runs.Single().Should().BeSameAs(originalRun); originalParagraph.PlainText.Should().Be("beforeOLDafter");
                targetWindow.Editor.SelectedText.Should().Be("before");
                targetWindow.Editor.CanUndo.Should().BeFalse(); targetWindow.Editor.CanRedo.Should().BeFalse();
                AssertCatalog(destination, catalog);
            }
            else
            {
                await Until(() => targetWindow.OwnedWindows.Count == 0 && targetWindow.Editor.CanUndo);
                destination.Paragraphs.Single().PlainText.Should().Be("before" + cache + "after");
                var inserted = destination.Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None);
                AssertField(inserted, kind, cache, locked, codeVisible);
                inserted.Should().NotBeSameAs(field).And.NotBeSameAs(storedField);
                RunStyleCascade.Resolve(destination, destination.Paragraphs.Single(), inserted).Bold.Should().BeTrue();
                AssertDocx(destination, kind, cache, locked);
                targetWindow.Editor.Undo(); destination.Paragraphs.Single().Should().BeSameAs(originalParagraph);
                originalParagraph.Runs.Single().Should().BeSameAs(originalRun); originalParagraph.PlainText.Should().Be("beforeOLDafter");
                targetWindow.Editor.SelectedText.Should().Be("OLD");
                targetWindow.Editor.CanUndo.Should().BeFalse("the picker insertion and resource import are one history gesture");
                targetWindow.Editor.CanRedo.Should().BeTrue(); AssertCatalog(destination, catalog);
                targetWindow.Editor.Redo(); destination.Paragraphs.Single().PlainText.Should().Be("before" + cache + "after");
                AssertField(destination.Paragraphs.Single().Runs.Single(run => run.FieldKind != RunFieldKind.None), kind, cache, locked, codeVisible);
                AssertDocx(destination, kind, cache, locked);
            }
            File.ReadAllBytes(path).Should().Equal(beforeFile, "picker insertion never rewrites the saved library");
            AssertField(fresh.Get("SavedField")!.RichContent!.Materialize().Document.Paragraphs.Single().Runs.Single(), kind, cache, locked, codeVisible);
            field.Text.Should().Be("LATER_SOURCE_CACHE"); source.Styles["FieldStyle"].Should().BeSameAs(sourceStyle);
        }
        finally
        {
            foreach (var window in windows) await Close(window);
            foreach (var autosave in autosaves) autosave.Dispose();
            application.Styles.Remove(theme);
        }

        MainWindow CreateWindow(QuickPartLibrary parts, TextDocument document, string id)
        {
            var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, id + "-recovery"));
            var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, id + "-recent.json")),
                createAutosaveSession: ports =>
                { var session = new FreeWAutosaveSession(ports, store, id); autosaves.Add(session); return session; }, quickPartLibrary: parts)
                { Width = 1000, Height = 900 };
            windows.Add(window); window.Editor.LoadDocument(document); window.Show(); window.UpdateLayout();
            window.Editor.Measure(new Size(900, 750)); window.Editor.Arrange(new Rect(0, 0, 900, 750)); return window;
        }
    }, CancellationToken.None);

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Styles.Add("FieldStyle", new DocumentStyle { Id = "FieldStyle", Name = "FieldStyle", Type = StyleType.Character,
            Run = new RunFormatting { Bold = true } }); return document;
    }
    private static void AssertField(Run run, RunFieldKind kind, string cache, bool locked, bool codeVisible)
    {
        run.FieldKind.Should().Be(kind); run.Text.Should().Be(cache); run.FieldLocked.Should().Be(locked);
        run.FieldCodeVisible.Should().Be(codeVisible); run.StyleId.Should().Be("FieldStyle");
        run.Formatting.Italic.Should().BeTrue(); run.Formatting.ColorHex.Should().Be("#734126"); run.Formatting.FontSizePt.Should().Be(16);
    }
    private static void AssertDocx(TextDocument document, RunFieldKind kind, string cache, bool locked)
    {
        using var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0;
        var fresh = DocxReader.Read(output); var run = fresh.Paragraphs.Single().Runs.Single(item => item.FieldKind != RunFieldKind.None);
        // FieldCodeVisible is editor presentation state, whereas cache/style/lock are DOCX source.
        AssertField(run, kind, cache, locked, codeVisible: false);
        RunStyleCascade.Resolve(fresh, fresh.Paragraphs.Single(), run).Bold.Should().BeTrue();
    }
    private static void AssertCatalog(TextDocument document, Dictionary<string, DocumentStyle> original)
    {
        document.Styles.Keys.Should().BeEquivalentTo(original.Keys);
        foreach (var pair in original) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
    }
    private static IRibbonCommand Command(MainWindow window, string id)
    {
        var registry = (IRibbonCommandRegistry)typeof(MainWindow).GetField("_ribbonRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        registry.TryGet(id, out var command).Should().BeTrue(); return command!;
    }
    private static Button DefaultButton(Window window) => window.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault);
    private static async Task<T> OwnedDialog<T>(MainWindow window) where T : Window
    {
        await Until(() => window.OwnedWindows.OfType<T>().Any()); return window.OwnedWindows.OfType<T>().Single();
    }
    private static async Task Until(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!ready() && DateTime.UtcNow < deadline)
        { await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); await Task.Delay(1); }
        ready().Should().BeTrue("the registered shell workflow must finish its expected dialog/model boundary");
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
    private static async Task Close(MainWindow window)
    {
        foreach (var child in window.OwnedWindows.ToArray()) child.Close();
        if (window.IsVisible) window.Close();
        await Until(() => !window.IsVisible);
    }
}
