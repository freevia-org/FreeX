using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HyperlinkHistoryOwnershipTests
{
    private const string Url = "https://example.invalid/history-owner";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body", false, false)]
    [InlineData("body", true, false)]
    [InlineData("cell", false, false)]
    [InlineData("cell", true, false)]
    [InlineData("cell", false, true)]
    [InlineData("cell", true, true)]
    public Task ReplacedStoryOwnerRefusesHistoryWithoutWritesOrLosingTheOriginalEntry(
        string surface, bool redo, bool replaceCell) => InWindow(window =>
    {
        var document = CreateDocument(); var editor = window.Editor;
        editor.LoadDocument(document); window.UpdateLayout(); Pump();
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
        var word = surface == "body" ? "BODY_TARGET" : "CELL_TARGET";
        if (surface == "cell") editor.PlaceCaretInCell(2, 0, 0, 0, 0);
        editor.FindNext(word).Should().BeTrue(); editor.SelectedText.Should().Be(word);
        Focus(window, editor);
        var originalParagraph = Target(document, surface); var beforeLink = Snapshot(document);
        originalParagraph.Runs[1].StyleId.Should().Be("TargetCharacter");
        editor.InsertHyperlink(word, Url); Pump();
        Target(document, surface).Should().BeSameAs(originalParagraph);
        originalParagraph.Runs.Single(run => run.Text == word).HyperlinkUrl.Should().Be(Url);
        originalParagraph.Runs.Single(run => run.Text == word).StyleId.Should().Be("TargetCharacter");
        originalParagraph.Runs.Single(run => run.Text == word).Formatting.Should().Be(TargetFormat);
        var afterLink = Snapshot(document); afterLink.Should().NotBe(beforeLink);
        editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();

        // Establish that this actual editor edit has one working owner history entry before
        // introducing replacement. The stale attempt is not a setup failure or an empty Undo.
        editor.Undo(); Pump(); Snapshot(document).Should().Be(beforeLink);
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.Redo(); Pump(); Snapshot(document).Should().Be(afterLink);
        editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
        if (redo)
        {
            editor.Undo(); Pump(); Snapshot(document).Should().Be(beforeLink);
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        }
        var beforeExternal = Snapshot(document); var originalCell = Cell(document);
        if (replaceCell)
        {
            var table = (Table)document.Blocks[2];
            var replacementCell = ((Table)DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
            replacementCell.Paragraphs.Clear(); replacementCell.Paragraphs.AddRange(originalCell.Paragraphs);
            table.Rows[0].Cells[0] = replacementCell;
            Cell(document).Should().NotBeSameAs(originalCell);
            Target(document, surface).Should().BeSameAs(originalParagraph,
                "the cell-owner witness must distinguish containers even when the paragraph object survives");
        }
        else
        {
            var replacement = DocumentModelCloner.CloneParagraph(originalParagraph, RevisionClonePolicy.Preserve);
            if (surface == "body") document.Blocks[1] = replacement;
            else Cell(document).Paragraphs[0] = replacement;
            Target(document, surface).Should().NotBeSameAs(originalParagraph);
        }
        Snapshot(document).Should().Be(beforeExternal,
            "the replacement has the same authored data at the same address; only its owner identity changed");
        var acceptedBefore = Snapshot(document); var originalBefore = JsonSerializer.Serialize(originalParagraph);
        var oldCellBefore = JsonSerializer.Serialize(originalCell); var selectedBefore = editor.SelectedText;
        var cellCaretBefore = editor.CellCaretInfo; var undoBefore = editor.CanUndo; var redoBefore = editor.CanRedo;
        var changes = 0; editor.DocumentChanged += () => changes++;
        Observe(surface, redo, replaceCell, "before-stale-history", editor, originalParagraph, originalCell);
        var refusal = Record.Exception(() => { if (redo) editor.Redo(); else editor.Undo(); });
        Pump(); Observe(surface, redo, replaceCell, "after-stale-history", editor, originalParagraph, originalCell, refusal);

        Snapshot(document).Should().Be(acceptedBefore, "history must not write into the replacement story");
        JsonSerializer.Serialize(originalParagraph).Should().Be(originalBefore, "a detached original is not an edit target either");
        JsonSerializer.Serialize(originalCell).Should().Be(oldCellBefore);
        editor.CanUndo.Should().Be(undoBefore); editor.CanRedo.Should().Be(redoBefore);
        editor.SelectedText.Should().Be(selectedBefore); editor.CellCaretInfo.Should().Be(cellCaretBefore);
        changes.Should().Be(0, "a refused history transition must not publish an accepted document change");
        // Source-bound command ownership follows the existing Core note history contract:
        // fail before mutation, retain the entry, and allow retry when its exact owner returns.
        refusal.Should().BeOfType<InvalidOperationException>();
        if (replaceCell) ((Table)document.Blocks[2]).Rows[0].Cells[0] = originalCell;
        else if (surface == "body") document.Blocks[1] = originalParagraph;
        else Cell(document).Paragraphs[0] = originalParagraph;
        Target(document, surface).Should().BeSameAs(originalParagraph);
        if (redo)
        {
            editor.Redo(); Pump(); Snapshot(document).Should().Be(afterLink);
            editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
            editor.Undo(); Pump(); Snapshot(document).Should().Be(beforeLink);
        }
        else
        {
            editor.Undo(); Pump(); Snapshot(document).Should().Be(beforeLink);
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
            editor.Redo(); Pump(); Snapshot(document).Should().Be(afterLink);
        }
        changes.Should().Be(2, "both retained history transitions must actually execute after owner restoration");
    });

    private static RunFormatting TextFormat => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 14, ColorHex = "#235F91" };
    private static RunFormatting TargetFormat => DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 22, ColorHex = "#602B80", CharacterSpacingPt = 1.5 };
    private static TextDocument CreateDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles.Add("TargetCharacter", new DocumentStyle { Id = "TargetCharacter", Name = "Target character", Type = StyleType.Character, Run = TargetFormat });
        document.Blocks.Add(new Paragraph("BODY_SENTINEL")); document.Blocks.Add(TargetParagraph("BODY_TARGET"));
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(TargetParagraph("CELL_TARGET"));
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("CELL_SENTINEL")); document.Blocks.Add(table);
        document.Header = new HeaderFooter { Paragraphs = { new Paragraph("HEADER_SENTINEL") } };
        return document;
    }
    private static Paragraph TargetParagraph(string word)
    {
        var paragraph = new Paragraph { MarkFormatting = TextFormat };
        paragraph.Runs.Add(new Run("before ", TextFormat));
        paragraph.Runs.Add(new Run(word, TargetFormat) { StyleId = "TargetCharacter" });
        paragraph.Runs.Add(new Run(" after", TextFormat with { Italic = true })); return paragraph;
    }
    private static TableCell Cell(TextDocument document) => ((Table)document.Blocks[2]).Rows[0].Cells[0];
    private static Paragraph Target(TextDocument document, string surface) => surface == "body"
        ? (Paragraph)document.Blocks[1] : Cell(document).Paragraphs[0];
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(), header = document.Header!.Paragraphs.ToArray(),
        document.DefaultRun, document.DefaultParagraph, document.Page,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void Observe(string surface, bool redo, bool replaceCell, string stage, DocumentView editor,
        Paragraph originalParagraph, TableCell originalCell, Exception? refusal = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, surface + "-" + (redo ? "redo" : "undo") + "-" + (replaceCell ? "cell" : "paragraph") + "-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            surface, redo, replaceCell, stage, physicalInput = false, editor.SelectedText, editor.CellCaretInfo,
            editor.CanUndo, editor.CanRedo, refusalType = refusal?.GetType().Name, refusalMessage = refusal?.Message,
            source = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)), originalParagraph, originalCell,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current ?? throw new InvalidOperationException("Normal Skia app is required.");
        var prior = app.Styles.ToArray(); var normal = prior; var fluent = new FluentTheme();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>(); app.Styles.Add(fluent);
        try
        {
            app.TryGetResource(typeof(TabControl), app.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1920, Height = 1100 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            normal = app.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray(); normal.Take(prior.Length).Should().Equal(prior);
            action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) { try { child.Close(); } catch (Exception error) { cleanup.Add(error); } }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { app.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { app.Styles.Should().Equal(normal); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Hyperlink history fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Hyperlink history fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
