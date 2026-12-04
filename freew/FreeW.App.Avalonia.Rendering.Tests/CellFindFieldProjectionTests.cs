using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class CellFindFieldProjectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task SuccessiveFindAndWrapSelectTheActualLiteralsBeyondTheDisplayedField() => InView((editor, document) =>
    {
        var before = Snapshot(document);
        editor.FindNext("TARGET").Should().BeTrue();
        AssertSelection(editor, document, second: false);
        editor.FindNext("TARGET").Should().BeTrue();
        AssertSelection(editor, document, second: true);
        editor.FindNext("TARGET").Should().BeTrue();
        AssertSelection(editor, document, second: false);
        Snapshot(document).Should().Be(before, "search and formatting readback must not rewrite a cached field or authored run");
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task ReplaceNextUsesTheSelectedSecondLiteralAndPreservesTheCachedFieldThroughHistory() => InView((editor, document) =>
    {
        editor.FindNext("TARGET").Should().BeTrue(); AssertSelection(editor, document, second: false);
        editor.FindNext("TARGET").Should().BeTrue(); AssertSelection(editor, document, second: true);
        var before = Snapshot(document);
        var fieldBefore = JsonSerializer.Serialize(Current(document).Runs[1]);
        var firstBefore = JsonSerializer.Serialize(Current(document).Runs[2]);
        var unrelatedBefore = Unrelated(document);

        // ReplaceNext replaces the currently selected match, then finds the remaining first match.
        editor.ReplaceNext("TARGET", "REPLACED").Should().BeTrue(); Pump();
        var paragraph = Current(document);
        paragraph.PlainText.Should().Be("before cached-sourceTARGET between REPLACED after");
        JsonSerializer.Serialize(paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber)).Should().Be(fieldBefore);
        JsonSerializer.Serialize(paragraph.Runs.Single(run => run.Text == "TARGET")).Should().Be(firstBefore);
        var replacement = paragraph.Runs.Should().ContainSingle(run => run.Text == "REPLACED").Which;
        replacement.Formatting.Should().Be(SecondFormat); replacement.StyleId.Should().Be("SecondTargetCharacter");
        replacement.FieldKind.Should().Be(RunFieldKind.None); replacement.ComplexField.Should().BeNull();
        Unrelated(document).Should().Be(unrelatedBefore);
        editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
        AssertSelection(editor, document, second: false);
        var after = Snapshot(document);

        editor.Undo(); Pump(); Snapshot(document).Should().Be(before, "one Undo restores the selected literal with its original metadata");
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.Redo(); Pump(); Snapshot(document).Should().Be(after); editor.CanRedo.Should().BeFalse();
        JsonSerializer.Serialize(Current(document).Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber)).Should().Be(fieldBefore);
        Unrelated(document).Should().Be(unrelatedBefore);
    });

    private static RunFormatting TextFormat => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 14, ColorHex = "#235F91" };
    private static RunFormatting FirstFormat => DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 22, ColorHex = "#602B80" };
    private static RunFormatting SecondFormat => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 18, Italic = true, ColorHex = "#267044" };

    private static TextDocument CreateDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles.Add("FirstTargetCharacter", new DocumentStyle { Id = "FirstTargetCharacter", Name = "First target", Type = StyleType.Character, Run = FirstFormat });
        document.Styles.Add("SecondTargetCharacter", new DocumentStyle { Id = "SecondTargetCharacter", Name = "Second target", Type = StyleType.Character, Run = SecondFormat });
        document.Blocks.Add(new Paragraph("BODY_SENTINEL"));
        var paragraph = new Paragraph { MarkFormatting = TextFormat };
        paragraph.Runs.Add(new Run("before ", TextFormat));
        paragraph.Runs.Add(new Run("cached-source", TextFormat) { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run("TARGET", FirstFormat) { StyleId = "FirstTargetCharacter" });
        paragraph.Runs.Add(new Run(" between ", TextFormat));
        paragraph.Runs.Add(new Run("TARGET", SecondFormat) { StyleId = "SecondTargetCharacter" });
        paragraph.Runs.Add(new Run(" after", TextFormat));
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(new Paragraph("OTHER_CELL_SENTINEL"));
        document.Blocks.Add(table); document.Blocks.Add(new Paragraph("BODY_TAIL_SENTINEL"));
        return document;
    }

    private static Paragraph Current(TextDocument document) => ((Table)document.Blocks[1]).Rows[0].Cells[0].Paragraphs[0];

    private static void AssertSelection(DocumentView editor, TextDocument document, bool second)
    {
        var paragraph = Current(document); editor.SelectedText.Should().Be("TARGET"); editor.CellCaretInfo.Should().NotBeNull();
        var range = editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(paragraph); range.StartOffset.Should().Be(second ? 35 : 20); range.EndOffset.Should().Be(second ? 41 : 26);
        editor.GetSelectionFormatting().Run.FontSizePt.Should().Be(second ? 18 : 22);
        editor.TryGetDisplaySelectionProjection(out var selectedParagraph, out var projection).Should().BeTrue();
        selectedParagraph.Should().BeSameAs(paragraph);
        projection.DisplayText.Should().Be(paragraph.PlainText.Replace("cached-source", "1", StringComparison.Ordinal));
        projection.DisplayStart.Should().Be(second ? 23 : 8); projection.DisplayEnd.Should().Be(second ? 29 : 14);
        var literal = projection.LiteralRanges.Should().ContainSingle().Which;
        literal.ModelStart.Should().Be(0); literal.ModelLength.Should().Be(6);
        literal.Span.SourceRun.Should().BeSameAs(paragraph.Runs.Single(run => run.StyleId == (second ? "SecondTargetCharacter" : "FirstTargetCharacter")));
        literal.Span.SourceRun.Formatting.Should().Be(second ? SecondFormat : FirstFormat);
        paragraph.Runs[1].Text.Should().Be("cached-source"); paragraph.Runs[1].FieldKind.Should().Be(RunFieldKind.PageNumber);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        blocks = document.Blocks.Cast<object>().ToArray(), document.DefaultRun, document.DefaultParagraph, document.Page,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });
    private static string Unrelated(TextDocument document) => JsonSerializer.Serialize(new
    { first = (Paragraph)document.Blocks[0], last = (Paragraph)document.Blocks[2], otherCell = ((Table)document.Blocks[1]).Rows[0].Cells[1] });
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InView(Action<DocumentView, TextDocument> action) => Session.Dispatch(() =>
    {
        var document = CreateDocument(); using var editor = new DocumentView { ShowRuler = false };
        editor.LoadDocument(document);
        var window = new Window { Content = editor, Width = 1100, Height = 900, WindowState = WindowState.Normal, ShowActivated = false };
        try
        {
            window.Show(); Pump(); window.UpdateLayout(); Pump();
            editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
            editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
            editor.PlaceCaretInCell(1, 0, 0, 0, 0); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            action(editor, document);
        }
        finally { window.Close(); Pump(); }
    }, CancellationToken.None);
}
