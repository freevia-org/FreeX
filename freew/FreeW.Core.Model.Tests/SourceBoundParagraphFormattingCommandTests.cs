using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class SourceBoundParagraphFormattingCommandTests
{
    [Fact]
    public void NormalHistoryChangesOnlyParagraphPropertiesAndRetainsRawObjectIdentities()
    {
        var document = Create(); var source = (Paragraph)document.Blocks[0];
        var runs = source.Runs.ToArray(); var mark = source.MarkFormatting;
        var raw = JsonSerializer.Serialize(source.Runs); var before = Snapshot(document);
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SourceBoundParagraphFormattingCommand(document, 0, source,
            source.Formatting with { ListKind = ListKind.MultiLevel, ListLevel = 2 }, "Heading3"));
        source.StyleId.Should().Be("Heading3"); source.Formatting.ListLevel.Should().Be(2);
        var after = Snapshot(document);
        bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
        source.Runs.Should().Equal(runs); source.Runs.Zip(runs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        source.MarkFormatting.Should().BeSameAs(mark); JsonSerializer.Serialize(source.Runs).Should().Be(raw);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void LateParagraphReplacementRefusesTheWholeResourceCompositeOnApplyUndoAndRedo()
    {
        var document = Create(); var bus = new DocumentCommandBus(new Context(document));
        var source = (Paragraph)document.Blocks[1]; var command = Edit(document);
        var before = Snapshot(document); var notifications = 0; bus.Changed += () => notifications++;
        document.Blocks[1] = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); bus.CanUndo.Should().BeFalse(); notifications.Should().Be(0);
        document.Blocks[1] = source; bus.Execute(command); var after = Snapshot(document);
        var replacement = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        document.Blocks[1] = replacement;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(after); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        notifications.Should().Be(1);
        document.Blocks[1] = source; bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        replacement = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve); document.Blocks[1] = replacement;
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        notifications.Should().Be(2);
        document.Blocks[1] = source; bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
        notifications.Should().Be(3);
    }

    [Fact]
    public void LateLockedParagraphRefusesResourceAndEarlierParagraphOnApplyAndRedo()
    {
        var document = Create(); var source = (Paragraph)document.Blocks[1];
        var bus = new DocumentCommandBus(new Context(document)); var command = Edit(document);
        var originalControl = source.Runs[0].Control;
        void Lock() => source.Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        Lock(); var locked = Snapshot(document);
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(locked); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
        source.Runs[0].Control = originalControl; bus.Execute(command); bus.Undo().Should().BeTrue();
        Lock(); locked = Snapshot(document);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(locked); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        source.Runs[0].Control = originalControl; bus.Redo().Should().BeTrue();
        ((Paragraph)document.Blocks[0]).Formatting.ListKind.Should().Be(ListKind.MultiLevel);
        document.MultiLevelList.NumberFormats.Should().Equal(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats);
    }

    private static CompositeDocumentCommand Edit(TextDocument document) => new("List and resource",
        new IDocumentCommand[] { new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats) }
            .Concat(document.Blocks.Cast<Paragraph>().Select((paragraph, index) => (IDocumentCommand)
                new SourceBoundParagraphFormattingCommand(document, index, paragraph,
                    paragraph.Formatting with { ListKind = ListKind.MultiLevel }))).ToArray());

    private static TextDocument Create()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var paragraph = new Paragraph { StyleId = "SourceStyle", MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default with { FontSizePt = 7 })
            { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "Marker" });
        paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run("literal", RunFormatting.Default with { Bold = true }) { StyleId = "SourceCharacter" });
        document.Blocks.Add(paragraph); document.Blocks.Add(new Paragraph("second target"));
        document.MultiLevelList.SetNumberFormat(0, ListNumberFormat.UpperRoman);
        document.MultiLevelList.SetLevelText(0, "%1)");
        return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { Blocks = document.Blocks.Cast<object>().ToArray(), document.MultiLevelList.NumberFormats, document.MultiLevelList.LevelTexts });
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
