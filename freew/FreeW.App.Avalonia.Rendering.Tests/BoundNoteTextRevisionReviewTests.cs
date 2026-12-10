using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BoundNoteTextRevisionReviewTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task OrderedNoteLiteralAcceptRejectUsesOnlyCanonicalNoteHistory(bool footnote, bool deletion) => Session.Dispatch(() =>
    {
        var document = Source(footnote, deletion); var noteOwner = NoteStoryOwner.Capture(document, 7, footnote);
        noteOwner.IsOrdered.Should().BeTrue();
        var roots = noteOwner.Roots.ToArray(); var paragraph = roots.OfType<Paragraph>().Single(p => p.PlainText.StartsWith("KEEP"));
        var changed = paragraph.Runs.Single(run => run.Text == "CHANGE");
        changed.Revision.Should().Be(deletion ? RevisionKind.Deleted : RevisionKind.Inserted);
        changed.RevisionAuthor.Should().Be("Review"); changed.RevisionDateXml.Should().Be("2026-01-01T00:00:00Z");
        var originalRuns = paragraph.Runs.ToArray(); var sourceFormatting = changed.Formatting;
        // Independent existing Core review establishes that this actual native-DOCX revision
        // is resolvable before testing the projection-to-canonical publication adapter.
        var reference = DocumentEmbeddedFontTests.Reopen(document); var referenceEntry = RevisionList.Enumerate(reference)
            .Single(e => e.Paragraph.PlainText.StartsWith("KEEP"));
        RevisionResolutionCoordinator.Accept(new DocumentCommandBus(new Context(reference)), reference, referenceEntry).Should().BeTrue();
        referenceEntry.Paragraph.PlainText.Should().Be(deletion ? "KEEPTAIL" : "KEEPCHANGETAIL");

        using var owner = new DocumentView { Height = 350 }; owner.LoadDocument(document);
        var pane = new NotesPane(owner);
        var window = new Window
        { Width = 900, Height = 750, ShowActivated = false,
            Content = new StackPanel { Orientation = Orientation.Vertical, Children = { owner, pane } } };
        window.Styles.Add(new FluentTheme());
        try
        {
            window.Show(); pane.ShowAndSelect(footnote, 7); Pump();
            var editor = pane.CurrentEditor.Should().BeOfType<DocumentView>().Which;
            editor.IsLiveNoteBindingCurrent.Should().BeTrue(); editor.Document.Should().NotBeSameAs(document);
            editor.Document.Blocks.Should().Equal(roots); editor.FindNext("KEEP").Should().BeTrue(); editor.Focus(); Pump();
            editor.GetSelectionRichSnapshot().Ranges.Single().Paragraph.Should().BeSameAs(paragraph);
            RevisionList.Enumerate(document).Should().HaveCount(2, "the dormant BODY change is a canonical ordinal trap");
            owner.CanUndo.Should().BeFalse(); editor.CanUndo.Should().BeFalse();
            var pending = Snapshot();
            var entry = editor.Revisions.Should().ContainSingle().Which;
            entry.Target.Should().Be(RevisionEntryTarget.Run); entry.Run.Should().BeSameAs(changed);
            entry.Kind.Should().Be(deletion ? RevisionEntryKind.Deletion : RevisionEntryKind.Insertion);
            entry.Author.Should().Be("Review"); entry.Text.Should().Be("CHANGE");
            editor.AcceptRevision(entry).Should().BeTrue(); Pump();
            AssertResolved(accept: true); var accepted = Snapshot();
            owner.CanUndo.Should().BeTrue(); owner.Undo(); Pump(); Snapshot().Should().Be(pending);
            paragraph.Runs.Should().Equal(originalRuns); owner.CanUndo.Should().BeFalse(); editor.Revisions.Should().ContainSingle();
            owner.Redo(); Pump(); Snapshot().Should().Be(accepted); AssertResolved(accept: true);
            owner.Undo(); Pump(); Snapshot().Should().Be(pending);
            editor.RejectRevision(editor.Revisions.Single()).Should().BeTrue(); Pump();
            AssertResolved(accept: false); var rejected = Snapshot();
            owner.Undo(); Pump(); Snapshot().Should().Be(pending); paragraph.Runs.Should().Equal(originalRuns);
            owner.CanUndo.Should().BeFalse(); owner.Redo(); Pump(); Snapshot().Should().Be(rejected); AssertResolved(accept: false);
            owner.CanRedo.Should().BeFalse();

            void AssertResolved(bool accept)
            {
                var keep = accept != deletion;
                paragraph.PlainText.Should().Be(keep ? "KEEPCHANGETAIL" : "KEEPTAIL");
                if (keep)
                {
                    paragraph.Runs[1].Should().BeSameAs(changed); changed.Revision.Should().Be(RevisionKind.None);
                    changed.RevisionAuthor.Should().BeNull(); changed.RevisionDateXml.Should().BeNull();
                    changed.Formatting.Should().BeSameAs(sourceFormatting); changed.StyleId.Should().Be("NoteCharacter");
                }
                else paragraph.Runs.Should().NotContain(changed);
                editor.Revisions.Should().BeEmpty(); noteOwner.Roots.Should().Equal(roots);
                editor.Document.Blocks.Should().Equal(roots); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODY_PENDING");
                ((Paragraph)document.Blocks[0]).Runs[0].Revision.Should().Be(RevisionKind.Inserted);
                var reopened = DocumentEmbeddedFontTests.Reopen(document);
                var fresh = NoteStoryOwner.Capture(reopened, 7, footnote).Roots.OfType<Paragraph>().Single(p => p.PlainText.StartsWith("KEEP"));
                fresh.PlainText.Should().Be(paragraph.PlainText); fresh.Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
            }
            string Snapshot() => JsonSerializer.Serialize(new { roots = noteOwner.Roots.Cast<object>().ToArray(), body = document.Blocks.Cast<object>().ToArray(), styles = document.Styles });
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static TextDocument Source(bool footnote, bool deletion)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph { Runs = { new Run("BODY_PENDING", DocumentEmbeddedFontTests.Formatting())
            { Revision = RevisionKind.Inserted, RevisionAuthor = "Other", RevisionDateXml = "2026-01-01T00:00:00Z" } } });
        document.Styles["NoteCharacter"] = new DocumentStyle { Id = "NoteCharacter", Name = "Note character", Type = StyleType.Character,
            Run = new() { Underline = true } };
        var marker = new Paragraph { Runs = { new Run("")
            { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote } } };
        var paragraph = new Paragraph { Runs = { new Run("KEEP", DocumentEmbeddedFontTests.Formatting()),
            new Run("CHANGE", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#235F91" })
            { Revision = deletion ? RevisionKind.Deleted : RevisionKind.Inserted, RevisionAuthor = "Review",
                RevisionDateXml = "2026-01-01T00:00:00Z", StyleId = "NoteCharacter" },
            new Run("TAIL", DocumentEmbeddedFontTests.Formatting()) } };
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("UNCHANGED_TABLE", DocumentEmbeddedFontTests.Formatting()));
        table.Formatting = new TableFormatting { HeaderRow = false, BandedRows = false };
        if (footnote) document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [marker, paragraph, table]);
        else document.Endnotes[7] = Endnote.FromOrderedBlocks(7, [marker, paragraph, table]);
        return DocumentEmbeddedFontTests.Reopen(document);
    }
}
