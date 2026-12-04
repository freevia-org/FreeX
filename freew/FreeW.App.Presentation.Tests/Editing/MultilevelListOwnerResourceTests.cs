using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class MultilevelListOwnerResourceTests
{
    [Theory]
    [InlineData("body")]
    [InlineData("split")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public void OneOwnerHistoryPublishesCanonicalFormatsAndRefreshesEveryLiveProjectionOnReplay(string story)
    {
        var (owner, note, source) = Create(story == "endnote");
        var split = new DocumentEditingSession(); split.BindSharedDocument(owner);
        var target = story is "footnote" or "endnote" ? note : story == "split" ? split : owner;
        var paragraph = story is "footnote" or "endnote" ? source : (Paragraph)owner.Document.Blocks[0];
        var raw = JsonSerializer.Serialize(paragraph.Runs); var runs = paragraph.Runs.ToArray();
        var before = Snapshot(owner.Document); var beforeFormat = paragraph.Formatting; var changed = 0;
        owner.Changed += () => changed++;
        target.ApplyMultilevelListDefinition([0], Definition).Should().BeTrue();
        paragraph.Formatting.Should().Be(beforeFormat with { ListKind = ListKind.MultiLevel, ListStartOverride = 7 });
        paragraph.StyleId.Should().Be("Heading2");
        owner.Document.MultiLevelList.NumberFormats.Should().Equal(Definition.NumberFormats);
        AssertContexts(); var after = Snapshot(owner.Document); changed.Should().Be(1);
        split.Commands.Undo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(before); AssertContexts();
        owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue();
        note.Commands.Redo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(after); AssertContexts();
        owner.Commands.CanRedo.Should().BeFalse(); changed.Should().Be(3);
        JsonSerializer.Serialize(paragraph.Runs).Should().Be(raw);
        paragraph.Runs.Zip(runs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        source.Runs[0].Text.Should().BeEmpty(); source.Runs[0].NoteReferenceMark.Should().NotBeNull();

        void AssertContexts()
        {
            note.Document.MultiLevelList.NumberFormats.Should().Equal(owner.Document.MultiLevelList.NumberFormats);
            note.Document.MultiLevelList.LevelTexts.Should().Equal(owner.Document.MultiLevelList.LevelTexts);
            split.Document.Should().BeSameAs(owner.Document);
        }
    }

    [Theory]
    [InlineData("body")]
    [InlineData("split")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public void ResourceOnlyEditUsesCanonicalAuthorityAndRefreshesContextsThroughOneUndoRedo(string story)
    {
        var (owner, note, source) = Create(story == "endnote");
        var split = new DocumentEditingSession(); split.BindSharedDocument(owner);
        var target = story is "footnote" or "endnote" ? note : story == "split" ? split : owner;
        var before = Snapshot(owner.Document); var graph = Snapshot(owner.Document, omitNumberFormats: true);
        var changed = 0; owner.Changed += () => changed++;

        target.SetMultiLevelNumberFormats(Definition.NumberFormats).Should().BeTrue();
        owner.Document.MultiLevelList.NumberFormats.Should().Equal(Definition.NumberFormats);
        Snapshot(owner.Document, omitNumberFormats: true).Should().Be(graph,
            "the direct resource setter changes no paragraph, raw run, field, mark, style or level-text pattern");
        AssertContexts(); var after = Snapshot(owner.Document); changed.Should().Be(1);
        // Equal canonical data is a no-op even when requested through a projection.
        target.SetMultiLevelNumberFormats(Definition.NumberFormats).Should().BeFalse(); changed.Should().Be(1);
        split.Commands.Undo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(before); AssertContexts();
        owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue();
        note.Commands.Redo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(after); AssertContexts();
        owner.Commands.CanUndo.Should().BeTrue(); owner.Commands.CanRedo.Should().BeFalse(); changed.Should().Be(3);
        source.Formatting.ListKind.Should().Be(ListKind.Number); source.StyleId.Should().Be("NoteStyle");

        void AssertContexts()
        {
            note.Document.MultiLevelList.NumberFormats.Should().Equal(owner.Document.MultiLevelList.NumberFormats);
            note.Document.MultiLevelList.LevelTexts.Should().Equal(owner.Document.MultiLevelList.LevelTexts);
            split.Document.Should().BeSameAs(owner.Document);
        }
    }

    [Theory]
    [InlineData("detached")]
    [InlineData("replaced-note")]
    public void ResourceOnlyEditRefusesAnUnavailableNoteBindingWithoutChangingCanonicalDataOrRedo(string unavailable)
    {
        var (owner, note, source) = Create(false); var original = owner.Document.Footnotes[47];
        owner.InsertBlockAfter(0, new Paragraph("redo sentinel")); owner.Commands.Undo().Should().BeTrue();
        if (unavailable == "detached") note.Commands.DetachBinding();
        else owner.Document.Footnotes[47] = new Footnote(47) { Content = { source, original.Content[1] } };
        var before = Snapshot(owner.Document); var projectionBefore = Snapshot(note.Document);
        var changed = 0; owner.Changed += () => changed++;

        Action set = () => note.SetMultiLevelNumberFormats(Definition.NumberFormats);
        set.Should().Throw<InvalidOperationException>();
        Snapshot(owner.Document).Should().Be(before); Snapshot(note.Document).Should().Be(projectionBefore);
        owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue(); changed.Should().Be(0);
        owner.Document.Footnotes[47] = original;
        owner.Commands.Redo().Should().BeTrue(); ((Paragraph)owner.Document.Blocks[1]).PlainText.Should().Be("redo sentinel");
        owner.Document.MultiLevelList.NumberFormats[0].Should().Be(ListNumberFormat.UpperRoman);
        source.Formatting.ListKind.Should().Be(ListKind.Number);
    }

    [Fact]
    public void SwitchingTheVisibleNoteDoesNotRetargetAcceptedHistoryOrLeaveItsResourceContextStale()
    {
        var (owner, note, source) = Create(false);
        var other = new Paragraph("other note"); owner.Document.Footnotes[48] = new Footnote(48) { Content = { other } };
        var otherBefore = JsonSerializer.Serialize(other); var before = Snapshot(owner.Document);
        note.ApplyMultilevelListDefinition([0], Definition).Should().BeTrue(); var after = Snapshot(owner.Document);
        var oldProjection = note.Document;
        note.BindNoteDocument(TextDocument.CreateEmpty(), owner, 48, footnote: true);
        note.Document.Should().NotBeSameAs(oldProjection); note.Document.Blocks[0].Should().BeSameAs(other);
        note.Commands.Undo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(before);
        note.Document.MultiLevelList.NumberFormats.Should().Equal(owner.Document.MultiLevelList.NumberFormats);
        owner.Commands.Redo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(after);
        note.Document.MultiLevelList.NumberFormats.Should().Equal(Definition.NumberFormats);
        note.Document.MultiLevelList.LevelTexts.Should().Equal(owner.Document.MultiLevelList.LevelTexts);
        JsonSerializer.Serialize(other).Should().Be(otherBefore); source.Formatting.ListKind.Should().Be(ListKind.MultiLevel);
        owner.Commands.CanUndo.Should().BeTrue(); owner.Commands.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData("paragraph")]
    [InlineData("replaced-note")]
    [InlineData("removed-note")]
    public void LostSourceOwnerRefusesUndoAndRedoBeforeCanonicalResourcesOrOtherParagraphsChange(string lost)
    {
        var (owner, note, source) = Create(false); var originalNote = owner.Document.Footnotes[47];
        note.ApplyMultilevelListDefinition([0, 1], Definition).Should().BeTrue();
        var after = Snapshot(owner.Document); var sourceAfter = JsonSerializer.Serialize(originalNote.Content);
        var notifications = 0; owner.Changed += () => notifications++;
        void RemoveOwner()
        {
            if (lost == "paragraph") originalNote.Content[1] = DocumentModelCloner.CloneParagraph(originalNote.Content[1], RevisionClonePolicy.Preserve);
            else if (lost == "replaced-note") owner.Document.Footnotes[47] = new Footnote(47) { Content = { source, originalNote.Content[1] } };
            else owner.Document.Footnotes.Remove(47);
        }
        var second = originalNote.Content[1]; RemoveOwner(); var invalidAfter = Snapshot(owner.Document);
        Action undo = () => owner.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(owner.Document).Should().Be(invalidAfter); JsonSerializer.Serialize(originalNote.Content).Should().Be(sourceAfter);
        owner.Commands.CanUndo.Should().BeTrue(); owner.Commands.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
        Restore(); owner.Commands.Undo().Should().BeTrue();
        var sourceBefore = JsonSerializer.Serialize(originalNote.Content); RemoveOwner(); var invalidBefore = Snapshot(owner.Document);
        Action redo = () => owner.Commands.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(owner.Document).Should().Be(invalidBefore); JsonSerializer.Serialize(originalNote.Content).Should().Be(sourceBefore);
        owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue(); notifications.Should().Be(1);
        Restore(); owner.Commands.Redo().Should().BeTrue(); Snapshot(owner.Document).Should().Be(after); notifications.Should().Be(2);
        source.Formatting.ListKind.Should().Be(ListKind.MultiLevel);

        void Restore() { owner.Document.Footnotes[47] = originalNote; originalNote.Content[1] = second; }
    }

    [Fact]
    public void StaleBindingAndLockedLateParagraphDoNotWriteResourcesOrClearExistingRedo()
    {
        var (owner, note, source) = Create(false);
        owner.InsertBlockAfter(0, new Paragraph("redo sentinel")); owner.Commands.Undo().Should().BeTrue();
        var second = (Paragraph)note.Document.Blocks[1]; var control = second.Runs[0].Control;
        second.Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var before = Snapshot(owner.Document); var changed = 0; owner.Changed += () => changed++;
        Action apply = () => note.ApplyMultilevelListDefinition([0, 1], Definition); apply.Should().Throw<InvalidOperationException>();
        Snapshot(owner.Document).Should().Be(before); owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue();
        changed.Should().Be(0); second.Runs[0].Control = control;
        note.Commands.DetachBinding(); before = Snapshot(owner.Document);
        Action stale = () => note.ApplyMultilevelListDefinition([0], Definition); stale.Should().Throw<InvalidOperationException>();
        Snapshot(owner.Document).Should().Be(before); owner.Commands.CanUndo.Should().BeFalse(); owner.Commands.CanRedo.Should().BeTrue();
        changed.Should().Be(0); owner.Commands.Redo().Should().BeTrue();
        ((Paragraph)owner.Document.Blocks[1]).PlainText.Should().Be("redo sentinel"); source.Formatting.ListKind.Should().Be(ListKind.Number);
    }

    private static MultilevelListDefinition Definition => new(9, 5, 7,
        MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats, LinkToHeadingStyles: true);

    private static (DocumentEditingSession Owner, DocumentEditingSession Note, Paragraph Source) Create(bool endnote)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number, ListLevel = 1, ListStartOverride = 3 };
        document.Blocks.Add(new Paragraph("body trap") { Formatting = formatting });
        var source = new Paragraph { StyleId = "NoteStyle", Formatting = formatting,
            MarkFormatting = RunFormatting.Default with { FontSizePt = 18 } };
        source.Runs.Add(new Run(string.Empty, RunFormatting.Default with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript })
            { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote, StyleId = "Marker" });
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run("note text", RunFormatting.Default with { Bold = true }) { StyleId = "NoteCharacter" });
        var second = new Paragraph("second note paragraph");
        if (endnote) document.Endnotes[47] = new Endnote(47) { Content = { source, second } };
        else document.Footnotes[47] = new Footnote(47) { Content = { source, second } };
        document.Styles["Heading2"] = new DocumentStyle { Id = "Heading2", Name = "Heading 2" };
        document.MultiLevelList.SetNumberFormat(0, ListNumberFormat.UpperRoman);
        document.MultiLevelList.SetLevelText(0, "%1)");
        var owner = new DocumentEditingSession(); owner.LoadDocument(document);
        var note = new DocumentEditingSession(); note.BindNoteDocument(TextDocument.CreateEmpty(), owner, 47, !endnote);
        return (owner, note, source);
    }
    private static string Snapshot(TextDocument document, bool omitNumberFormats = false) => JsonSerializer.Serialize(new
    {
        Blocks = document.Blocks.Cast<object>().ToArray(),
        Footnotes = document.Footnotes.Values.Select(note => note.Content), Endnotes = document.Endnotes.Values.Select(note => note.Content),
        numberFormats = omitNumberFormats ? null : document.MultiLevelList.NumberFormats, document.MultiLevelList.LevelTexts
    });
}
