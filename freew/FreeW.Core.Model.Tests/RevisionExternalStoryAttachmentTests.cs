using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class RevisionExternalStoryAttachmentTests
{
    public static IEnumerable<object[]> Owners() => new[]
    { "footnote", "endnote", "header", "footer", "firstHeader", "firstFooter", "evenHeader", "evenFooter", "sectionOwners", "shape" }
        .SelectMany(owner => new[] { true, false }.Select(accept => new object[] { owner, accept }));

    [Theory]
    [MemberData(nameof(Owners))]
    public void ForeignAppliedStoryAttachmentRefusesUndoBeforeEarlierBodyRestoration(string owner, bool acceptDeletion)
    {
        var document = new TextDocument(); var first = Marked("BODY ", acceptDeletion); var last = new Paragraph("END") { StyleId = "SameStyle" };
        first.BookmarkNames.Add("First"); first.BookmarkBoundaries.Add(new("body", BookmarkBoundaryKind.Start, 0, "Body"));
        last.BookmarkNames.Add("Last"); last.BookmarkBoundaries.Add(new("body", BookmarkBoundaryKind.End, 1));
        document.Blocks.AddRange([first, last]);
        var storyFirst = Marked("STORY ", acceptDeletion); var storyLast = new Paragraph("END") { StyleId = "SameStyle" };
        var replaceOwner = Attach(document, owner, storyFirst, storyLast);
        var before = Snapshot(document); var bus = new DocumentCommandBus(new Context(document));
        var entries = RevisionList.Enumerate(document);
        entries.Should().HaveCount(2); entries.Should().OnlyContain(entry => entry.Run == null);
        entries[0].Paragraph.Should().BeSameAs(first); entries[1].Paragraph.Should().BeSameAs(storyFirst);
        (acceptDeletion ? RevisionResolutionCoordinator.AcceptAll(bus, document)
            : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        document.Blocks.Should().NotContain(first); last.PlainText.Should().Be("BODY END");
        last.BookmarkNames.Should().Equal("First", "Last"); storyLast.PlainText.Should().Be("STORY END");
        var resolved = Snapshot(document); var detached = JsonSerializer.Serialize(storyLast);
        var restoreOwner = replaceOwner(); var foreign = Snapshot(document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(foreign, "all story attachments must be validated before any body or annotation restore");
        JsonSerializer.Serialize(storyLast).Should().Be(detached); last.PlainText.Should().Be("BODY END");
        last.BookmarkNames.Should().Equal("First", "Last"); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        restoreOwner(); Snapshot(document).Should().Be(resolved);
        bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        bus.CanUndo.Should().BeFalse(); bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(resolved); bus.CanRedo.Should().BeFalse();
    }

    public static IEnumerable<object[]> GroupedOwners() => Owners()
        .SelectMany(owner => new[] { false, true }.Select(redo => new object[] { owner[0], owner[1], redo }));

    [Theory]
    [MemberData(nameof(GroupedOwners))]
    public void ForeignStoryRefusesARecordedGroupBeforeAnySiblingChanges(string owner, bool accept, bool redo)
    {
        var document = new TextDocument(); var first = Marked("BODY ", accept); var last = new Paragraph("END");
        document.Blocks.AddRange([first, last]);
        var storyFirst = Marked("STORY ", accept); var storyLast = new Paragraph("END");
        var replaceOwner = Attach(document, owner, storyFirst, storyLast);
        var bus = new DocumentCommandBus(new Context(document)); var before = Snapshot(document);
        bus.BeginUndoGroup(); bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true }));
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, document)
            : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        bus.Execute(new InsertParagraphCommand(0, new Paragraph("SIBLING")));
        bus.CommitUndoGroup("Format, review and insert"); var after = Snapshot(document);
        if (redo) { bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before); }
        var restoreOwner = replaceOwner(); var foreign = Snapshot(document);
        var notifications = 0; bus.Changed += () => notifications++;
        Action replay = () => { if (redo) bus.Redo(); else bus.Undo(); };
        replay.Should().Throw<InvalidOperationException>(); Snapshot(document).Should().Be(foreign);
        notifications.Should().Be(0); bus.CanUndo.Should().Be(!redo); bus.CanRedo.Should().Be(redo);
        restoreOwner();
        if (redo) { bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after); }
        else { bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before); }
    }

    private static Func<Action> Attach(TextDocument document, string owner, Paragraph first, Paragraph last)
    {
        if (owner == "footnote")
        {
            var note = new Footnote(7); note.Content.AddRange([first, last]); document.Footnotes.Add(7, note);
            return () => { document.Footnotes[7] = DocumentModelCloner.CloneFootnote(note, RevisionClonePolicy.Preserve); return () => document.Footnotes[7] = note; };
        }
        if (owner == "endnote")
        {
            var note = new Endnote(9); note.Content.AddRange([first, last]); document.Endnotes.Add(9, note);
            return () => { document.Endnotes[9] = DocumentModelCloner.CloneEndnote(note, RevisionClonePolicy.Preserve); return () => document.Endnotes[9] = note; };
        }
        if (owner == "shape")
        {
            var shape = new Shape(ShapeKind.TextBox, 100, 50); shape.TextParagraphs.AddRange([first, last]);
            var run = Run.FromShape(shape); document.Blocks.Add(new Paragraph { Runs = { run } });
            return () => { run.Shape = DocumentModelCloner.CloneRun(run, RevisionClonePolicy.Preserve).Shape; return () => run.Shape = shape; };
        }
        var story = new HeaderFooter(); story.Paragraphs.AddRange([first, last]);
        if (owner == "sectionOwners")
        {
            var section = new Section(new PageSettings()); section.HeadersFooters.Header = story;
            document.Blocks.Add(new Paragraph("SECTION") { SectionBreak = section });
            var slots = section.HeadersFooters;
            return () => { section.HeadersFooters = DocumentModelCloner.CloneSectionHeadersFooters(slots, RevisionClonePolicy.Preserve); return () => section.HeadersFooters = slots; };
        }
        var owners = document.FinalSectionHeadersFooters; Set(owners, owner, story);
        return () => { Set(owners, owner, DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!); return () => Set(owners, owner, story); };
    }
    private static void Set(SectionHeadersFooters slots, string name, HeaderFooter story)
    {
        switch (name)
        {
            case "header": slots.Header = story; break; case "footer": slots.Footer = story; break;
            case "firstHeader": slots.FirstHeader = story; break; case "firstFooter": slots.FirstFooter = story; break;
            case "evenHeader": slots.EvenHeader = story; break; case "evenFooter": slots.EvenFooter = story; break;
            default: throw new ArgumentOutOfRangeException(nameof(name));
        }
    }
    private static Paragraph Marked(string text, bool accept) => new(text)
    { StyleId = "SameStyle", MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted, MarkRevisionAuthor = "Fixture", MarkRevisionDateXml = "2026-01-01T00:00:00Z" };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<object>().ToArray(),
        slots = document.Sections.Select(section => section.HeadersFooters).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).ToArray(), endnotes = document.Endnotes.OrderBy(pair => pair.Key).ToArray()
    });
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
