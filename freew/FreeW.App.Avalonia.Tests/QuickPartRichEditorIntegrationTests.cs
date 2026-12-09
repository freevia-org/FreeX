using Avalonia;
using Avalonia.Headless;
using FluentAssertions;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

// Public editor integration in the headless shell; this does not synthesize Cocoa input.
public sealed class QuickPartRichEditorIntegrationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task CapturedRichSelectionReplacesTheOriginalRangeAsOneUndoableEdit() => Session.Dispatch(() =>
    {
        var source = Document("red", "blue");
        var first = (Paragraph)source.Blocks[0]; var last = (Paragraph)source.Blocks[1];
        first.Runs[0].Formatting = new RunFormatting { FontFamily = "Cambria", FontSizePt = 14,
            Bold = true, ColorHex = "#112233", LanguageTag = "en-US" };
        first.Formatting = new ParagraphFormatting { SpaceAfterPt = 9, SpaceAfterIsSet = true };
        last.Runs[0].Formatting = new RunFormatting { FontFamily = "Cambria", FontSizePt = 14, Italic = true };
        var captureEditor = Editor(source); captureEditor.SetSelectionRangePublic(0, 0, 1, 4);
        var captured = captureEditor.CaptureQuickPartSelection();
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        captured.Content.Should().NotBeNull();
        first.Runs[0].Text = "changed after capture";

        var target = Document("abTAIL"); var editor = Editor(target);
        editor.SetSelectionRangePublic(0, 2, 0, 4);
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        editor.TryInsertQuickPart(invocation!, captured.Content!).Should().BeTrue();
        Text(target).Should().Equal("abred", "blueIL"); editor.SelectedText.Should().BeEmpty();
        var inserted = target.Paragraphs.First().Runs.Single(run => run.Text == "red");
        inserted.Formatting.Bold.Should().BeTrue(); inserted.Formatting.ColorHex.Should().Be("#112233");
        target.Paragraphs.First().Formatting.SpaceAfterPt.Should().Be(9);
        target.Paragraphs.Last().Runs.Single(run => run.Text == "blue").Formatting.Italic.Should().BeTrue();
        using var bytes = new MemoryStream(); DocxWriter.Write(target, bytes); bytes.Position = 0;
        var reopened = DocxReader.Read(bytes); Text(reopened).Should().Equal("abred", "blueIL");
        reopened.Paragraphs.First().Runs.Single(run => run.Text == "red").Formatting.Bold.Should().BeTrue();

        editor.Undo(); Text(target).Should().Equal("abTAIL"); editor.SelectedText.Should().Be("TA");
        editor.CanUndo.Should().BeFalse("the rich range and its resources are one undo unit");
        editor.Redo(); Text(target).Should().Equal("abred", "blueIL"); editor.SelectedText.Should().BeEmpty();
        captured.Content!.Materialize().Document.Paragraphs.First().PlainText.Should().Be("red");
    }, CancellationToken.None);

    [Theory]
    [InlineData("selection")]
    [InlineData("document")]
    [InlineData("protection")]
    public Task AnInvocationCannotFollowALaterSelectionDocumentOrProtection(string change) => Session.Dispatch(() =>
    {
        var target = Document("original"); var editor = Editor(target);
        editor.SetSelectionRangePublic(0, 1, 0, 3);
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        var source = Document("saved");
        var content = QuickPartRichCapture.Capture(source,
            [new((Paragraph)source.Blocks[0], 0, 5, false)]).Content!;
        var foreign = Document("foreign");
        if (change == "selection") editor.SetSelectionRangePublic(0, 4, 0, 4);
        else if (change == "document") editor.LoadDocument(foreign);
        else editor.SetProtection(ProtectionMode.ReadOnly);
        editor.TryInsertQuickPart(invocation!, content).Should().BeFalse();
        Text(target).Should().Equal("original"); Text(foreign).Should().Equal("foreign");
        editor.CanUndo.Should().BeFalse();
    }, CancellationToken.None);

    [Fact]
    public Task ACellSelectionDoesNotBorrowAStaleBodyQuickPartTarget() => Session.Dispatch(() =>
    {
        var target = Document("body"); var table = Table.Create(1, 1); target.Blocks.Add(table);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("cell"));
        var editor = Editor(target); editor.SetSelectionRangePublic(0, 0, 0, 4);
        var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
        var source = Document("saved");
        var content = QuickPartRichCapture.Capture(source,
            [new((Paragraph)source.Blocks[0], 0, 5, false)]).Content!;
        editor.PlaceCaretInCell(1, 0, 0, 0, 1);
        editor.CaptureQuickPartInsertion().Should().BeNull();
        editor.CaptureQuickPartSelection().Status.Should().Be(QuickPartRichCaptureStatus.Unsupported);
        editor.TryInsertQuickPart(invocation!, content).Should().BeFalse();
        Text(target).Should().Equal("body"); editor.CanUndo.Should().BeFalse();
    }, CancellationToken.None);

    private static DocumentView Editor(TextDocument document)
    {
        var editor = new DocumentView(); editor.LoadDocument(document); editor.Measure(new Size(800, 1200));
        return editor;
    }
    private static string[] Text(TextDocument document) => document.Paragraphs.Select(p => p.PlainText).ToArray();
    private static TextDocument Document(params string[] paragraphs)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        foreach (var text in paragraphs) document.Blocks.Add(new Paragraph(text));
        return document;
    }
}
