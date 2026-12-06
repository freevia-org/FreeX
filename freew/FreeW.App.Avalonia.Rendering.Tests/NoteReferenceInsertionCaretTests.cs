using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteReferenceInsertionCaretTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EndnoteAfterExistingFootnoteUsesDisplayedEndAndPublishesItsNewCaret(bool tracked) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            document.TrackRevisions = tracked;
            var paragraph = new Paragraph("Body marker.");
            var reference = Run.FootnoteReference(1); paragraph.Runs.Add(reference);
            document.Blocks.Add(paragraph); document.Footnotes[1] = new Footnote(1, "Foot seed");
            using var editor = new DocumentView(); editor.LoadDocument(document);
            var window = new Window { Width = 900, Height = 750, Content = editor };
            try
            {
                window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); editor.Focus();
                var end = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End };
                editor.RaiseEvent(end); end.Handled.Should().BeTrue();
                editor.AutomationSnapshot().CaretOffset.Should().Be(13);
                var published = new List<(string Text, int Caret)>();
                editor.CaretMoved += () => published.Add((editor.AutomationSnapshot().Text, editor.AutomationSnapshot().CaretOffset));
                editor.InsertEndnote("End seed");
                paragraph.PlainText.Should().Be("Body marker.11", "the existing body reference must not reset the insertion point to zero");
                paragraph.Runs[1].Should().BeSameAs(reference);
                editor.AutomationSnapshot().CaretOffset.Should().Be(14);
                published.Should().Contain(item => item.Text == "Body marker.11" && item.Caret == 14,
                    "native accessibility observers need the final caret immediately after insertion");
                document.Endnotes[1].PlainText.Should().Be("End seed");
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    public static IEnumerable<object[]> ProjectedCases()
    {
        foreach (var existingEndnote in new[] { false, true })
        foreach (var insertEndnote in new[] { false, true })
        foreach (var number in new[] { 1, 23 })
        foreach (var atEnd in new[] { false, true })
        foreach (var cell in new[] { false, true })
            yield return [existingEndnote, insertEndnote, number, atEnd, cell];
    }

    [Theory]
    [MemberData(nameof(ProjectedCases))]
    public Task ReferenceAndFieldProjectionPreservesSourceOwnersAndOneUndoableCaret(
        bool existingEndnote, bool insertEndnote, int number, bool atEnd, bool cell) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            document.FootnoteNumbering.StartAt = number; document.EndnoteNumbering.StartAt = number;
            var paragraph = new Paragraph();
            var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
            var reference = existingEndnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1);
            paragraph.Runs.AddRange([new Run("HEAD"), field, reference, new Run("TAIL")]);
            if (existingEndnote) document.Endnotes[1] = new Endnote(1, "Original note");
            else document.Footnotes[1] = new Footnote(1, "Original note");
            if (cell)
            {
                var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table);
            }
            else document.Blocks.Add(paragraph);
            var roots = document.Blocks.ToArray(); var originalRuns = paragraph.Runs.ToArray();
            using var editor = new DocumentView(); editor.LoadDocument(document);
            var window = new Window { Width = 900, Height = 750, Content = editor };
            try
            {
                window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); editor.Focus();
                var prefix = "HEAD1" + number;
                var beforeDisplay = prefix + "TAIL";
                var beforeCaret = atEnd ? beforeDisplay.Length : prefix.Length;
                if (cell) editor.PlaceCaretInCell(0, 0, 0, 0, beforeCaret);
                else
                {
                    editor.FindNext("TAIL").Should().BeTrue();
                    SendKey(editor, atEnd ? global::Avalonia.Input.Key.End : global::Avalonia.Input.Key.Left);
                }
                editor.AutomationSnapshot().Text.Should().Be(beforeDisplay);
                editor.AutomationSnapshot().CaretOffset.Should().Be(beforeCaret);
                var published = new List<(string Text, int Caret)>();
                editor.CaretMoved += Record; editor.DocumentChanged += Record;
                var id = existingEndnote == insertEndnote ? 2 : 1;
                var displayNumber = number + (existingEndnote == insertEndnote ? 1 : 0);
                var expectedSource = atEnd ? "HEADcached-source1TAIL" + id : "HEADcached-source1" + id + "TAIL";
                var expectedDisplay = atEnd ? beforeDisplay + displayNumber : prefix + displayNumber + "TAIL";
                var expectedCaret = beforeCaret + displayNumber.ToString().Length;
                if (insertEndnote) editor.InsertEndnote("New note"); else editor.InsertFootnote("New note");
                AssertInserted();
                published.Should().NotBeEmpty().And.OnlyContain(item => item.Text == expectedDisplay && item.Caret == expectedCaret,
                    "both source and caret observers must see the final coherent display state");
                editor.Undo(); paragraph.Runs.Should().Equal(originalRuns);
                editor.AutomationSnapshot().Text.Should().Be(beforeDisplay);
                editor.AutomationSnapshot().CaretOffset.Should().Be(beforeCaret);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
                if (insertEndnote) document.Endnotes.Should().NotContainKey(id); else document.Footnotes.Should().NotContainKey(id);
                editor.Redo(); AssertInserted(); editor.CanRedo.Should().BeFalse();
                using var output = new MemoryStream(); FreeW.Core.IO.DocxWriter.Write(document, output);
                output.Position = 0; var reopened = FreeW.Core.IO.DocxReader.Read(output);
                var saved = cell ? ((Table)reopened.Blocks[0]).Rows[0].Cells[0].Paragraphs[0] : (Paragraph)reopened.Blocks[0];
                saved.PlainText.Should().Be(expectedSource);
                saved.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");

                void Record() => published.Add((editor.AutomationSnapshot().Text, editor.AutomationSnapshot().CaretOffset));
                void AssertInserted()
                {
                    document.Blocks.Should().Equal(roots); paragraph.PlainText.Should().Be(expectedSource);
                    paragraph.Runs.Should().Contain(field).And.Contain(reference);
                    foreach (var original in originalRuns) paragraph.Runs.Should().Contain(run => ReferenceEquals(run, original));
                    field.Text.Should().Be("cached-source"); field.FieldKind.Should().Be(RunFieldKind.PageNumber);
                    editor.AutomationSnapshot().Text.Should().Be(expectedDisplay);
                    editor.AutomationSnapshot().CaretOffset.Should().Be(expectedCaret);
                    (insertEndnote ? document.Endnotes[id].PlainText : document.Footnotes[id].PlainText).Should().Be("New note");
                    (existingEndnote ? document.Endnotes[1].PlainText : document.Footnotes[1].PlainText).Should().Be("Original note");
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InteriorOfAnAtomicMultiDigitCellReferenceRefusesWithoutAllocatingANoteOrLosingRedo(bool endnote) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            document.FootnoteNumbering.StartAt = 23;
            var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FootnoteReference(1));
            paragraph.Runs.Add(new Run("TAIL"));
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table);
            document.Footnotes[1] = new Footnote(1, "Original note");
            using var editor = new DocumentView(); editor.LoadDocument(document);
            var window = new Window { Width = 900, Height = 750, Content = editor };
            try
            {
                window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                editor.PlaceCaretInCell(0, 0, 0, 0, 6); editor.InsertText("X"); editor.Undo();
                editor.CanRedo.Should().BeTrue();
                var originalRuns = paragraph.Runs.ToArray();
                editor.PlaceCaretInCell(0, 0, 0, 0, 1);
                editor.CellCaretInfo!.Value.Offset.Should().Be(1);
                var changes = 0; editor.DocumentChanged += () => changes++;
                if (endnote) editor.InsertEndnote("Rejected note"); else editor.InsertFootnote("Rejected note");
                paragraph.Runs.Should().Equal(originalRuns); document.Footnotes.Should().ContainSingle();
                document.Endnotes.Should().BeEmpty(); editor.CanRedo.Should().BeTrue(); changes.Should().Be(0);
                editor.CellCaretInfo!.Value.Offset.Should().Be(1);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public Task OrdinaryAndEmptyParagraphsKeepTheirInsertionAndCaretHistory(bool endnote, bool cell, bool empty) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var before = empty ? "" : "Literal"; var paragraph = new Paragraph(before);
            if (cell)
            {
                var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table);
            }
            else document.Blocks.Add(paragraph);
            using var editor = new DocumentView(); editor.LoadDocument(document);
            var window = new Window { Width = 900, Height = 750, Content = editor };
            try
            {
                window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                if (cell) editor.PlaceCaretInCell(0, 0, 0, 0, before.Length);
                else SendKey(editor, global::Avalonia.Input.Key.End);
                editor.AutomationSnapshot().CaretOffset.Should().Be(before.Length);
                if (endnote) editor.InsertEndnote("New note"); else editor.InsertFootnote("New note");
                paragraph.PlainText.Should().Be(before + "1");
                editor.AutomationSnapshot().CaretOffset.Should().Be(before.Length + 1);
                editor.Undo(); paragraph.PlainText.Should().Be(before);
                editor.AutomationSnapshot().CaretOffset.Should().Be(before.Length);
                editor.CanUndo.Should().BeFalse(); document.Footnotes.Should().BeEmpty(); document.Endnotes.Should().BeEmpty();
                editor.Redo(); paragraph.PlainText.Should().Be(before + "1");
                editor.AutomationSnapshot().CaretOffset.Should().Be(before.Length + 1);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task LiteralSplitAfterAFieldAndReferencePreservesBothSidesFormatting(bool endnote, bool cell) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var formatting = DocumentEmbeddedFontTests.Formatting(true) with { Italic = true, ColorHex = "#235F91" };
            document.Styles["literal-style"] = new DocumentStyle
            { Id = "literal-style", Name = "Literal style", Type = StyleType.Character, Run = formatting };
            var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
            var reference = Run.FootnoteReference(1);
            var literal = new Run("TAIL", formatting) { StyleId = "literal-style" };
            var paragraph = new Paragraph("HEAD"); paragraph.Runs.AddRange([field, reference, literal]);
            document.Footnotes[1] = new Footnote(1, "Original");
            if (cell)
            {
                var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table);
            }
            else document.Blocks.Add(paragraph);
            using var editor = new DocumentView(); editor.LoadDocument(document);
            var window = new Window { Width = 900, Height = 750, Content = editor };
            try
            {
                window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                editor.FindNext("IL").Should().BeTrue(); SendKey(editor, global::Avalonia.Input.Key.Left);
                editor.AutomationSnapshot().CaretOffset.Should().Be(8);
                if (endnote) editor.InsertEndnote("New note"); else editor.InsertFootnote("New note");
                var id = endnote ? 1 : 2;
                paragraph.PlainText.Should().Be("HEADcached-source1TA" + id + "IL");
                paragraph.Runs.Should().Contain(field).And.Contain(reference);
                foreach (var run in paragraph.Runs.Where(run => run.Text is "TA" or "IL"))
                { run.Formatting.Should().Be(formatting); run.StyleId.Should().Be("literal-style"); }
                editor.AutomationSnapshot().CaretOffset.Should().Be(9);
                editor.Undo(); paragraph.Runs.Should().Contain(literal);
                paragraph.PlainText.Should().Be("HEADcached-source1TAIL");
                editor.AutomationSnapshot().CaretOffset.Should().Be(8);
                editor.Redo(); paragraph.PlainText.Should().Be("HEADcached-source1TA" + id + "IL");
                editor.AutomationSnapshot().CaretOffset.Should().Be(9);
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static void SendKey(DocumentView editor, global::Avalonia.Input.Key key)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        editor.RaiseEvent(args); args.Handled.Should().BeTrue();
    }

}
