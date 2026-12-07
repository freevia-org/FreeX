namespace FreeW.Core.Model.Tests;

// Separate from the unchanged92 baseline: real recorded composites must reject a foreign owner
// before ANY later sibling inverse/forward write. No private journal or synthetic context flags.
public sealed class AllStoryParagraphPropertiesRecordedScopeTests
{
    [Theory]
    [InlineData("group")]
    [InlineData("header")]
    [InlineData("note")]
    public void RecordedInsertRestoresTheExactStoryStageBeforePropertiesUndo(string surface)
    {
        var f = new Fixture(surface); var commands = new DocumentCommandBus(new Context(f.Document)); var entry = f.Entry();
        var originalRun = f.Source.Runs.Single(); var inserted = new Paragraph("Inserted before owner");
        using (var scope = commands.BeginCommandScope())
        {
            RevisionResolutionCoordinator.Reject(commands, f.Document, entry).Should().BeTrue();
            f.Source.ParagraphFormatRevision.Should().BeNull();
            commands.Execute(new InsertParagraphCommand(0, inserted)); scope.Commit("Resolve and insert").Should().BeTrue();
        }
        commands.Undo().Should().BeTrue(); f.Document.Blocks[0].Should().BeSameAs(f.Sibling);
        f.Source.ParagraphFormatRevision.Should().BeSameAs(f.Revision); f.Source.Formatting.Should().BeSameAs(f.Current);
        f.Source.StyleId.Should().Be("Heading1"); f.Source.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
        commands.Redo().Should().BeTrue(); f.Document.Blocks[0].Should().BeSameAs(inserted);
        f.Source.ParagraphFormatRevision.Should().BeNull(); f.Source.Formatting.Should().BeSameAs(f.Before); f.Source.StyleId.Should().Be("Normal");
        f.Source.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
    }
    [Theory]
    [InlineData("group", false)]
    [InlineData("header", false)]
    [InlineData("note", false)]
    [InlineData("group", true)]
    [InlineData("header", true)]
    [InlineData("note", true)]
    public void ForeignOwnerRejectsBeforeAnyRecordedSiblingWriteAndExactRestorationPermitsRetry(string surface, bool redo)
    {
        var f = new Fixture(surface); var commands = new DocumentCommandBus(new Context(f.Document)); var entry = f.Entry();
        var siblingRun = f.Sibling.Runs.Single(); var originalFormat = siblingRun.Formatting; var sourceRun = f.Source.Runs.Single();
        using (var scope = commands.BeginCommandScope())
        {
            RevisionResolutionCoordinator.Reject(commands, f.Document, entry).Should().BeTrue();
            commands.Execute(new FormatParagraphRunsCommand(0, format => format with { Italic = true }));
            scope.Commit("Resolve and format sibling").Should().BeTrue();
        }
        siblingRun.Formatting.Italic.Should().BeTrue(); f.Source.ParagraphFormatRevision.Should().BeNull();
        if (redo) commands.Undo().Should().BeTrue();
        f.ReplaceOwner(); var siblingAtRefusal = siblingRun.Formatting; var propertiesAtRefusal = f.Source.Formatting;
        var revisionAtRefusal = f.Source.ParagraphFormatRevision; var styleAtRefusal = f.Source.StyleId;
        var before = commands.GetCommittedState(); var changed = 0; commands.Changed += () => changed++;
        var receipts = new List<DocumentCommittedTransition>(); using var observer = commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        Action replay = () => { if (redo) commands.Redo(); else commands.Undo(); };
        replay.Should().Throw<InvalidOperationException>();
        siblingRun.Formatting.Should().BeSameAs(siblingAtRefusal); f.Sibling.PlainText.Should().Be("Sibling literal");
        f.Source.Formatting.Should().BeSameAs(propertiesAtRefusal); f.Source.ParagraphFormatRevision.Should().BeSameAs(revisionAtRefusal);
        f.Source.StyleId.Should().Be(styleAtRefusal); f.Source.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
        f.Sibling.Runs.Should().ContainSingle().Which.Should().BeSameAs(siblingRun);
        changed.Should().Be(0); receipts.Should().BeEmpty(); commands.GetCommittedState().Identity.Should().Be(before.Identity);
        commands.CanUndo.Should().Be(!redo); commands.CanRedo.Should().Be(redo);
        f.RestoreOwner(); (redo ? commands.Redo() : commands.Undo()).Should().BeTrue();
        f.Source.ParagraphFormatRevision.Should().BeSameAs(redo ? null : f.Revision);
        siblingRun.Formatting.Italic.Should().Be(redo); if (!redo) siblingRun.Formatting.Should().BeSameAs(originalFormat);
        changed.Should().Be(1); receipts.Should().ContainSingle().Which.Kind.Should().Be(redo ? DocumentCommittedTransitionKind.Redo : DocumentCommittedTransitionKind.Undo);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private sealed class Fixture
    {
        internal TextDocument Document { get; } = new();
        internal Paragraph Sibling { get; } = new("Sibling literal");
        internal Paragraph Source { get; }
        internal ParagraphFormatRevision Revision { get; }
        internal ParagraphFormatting Before { get; } = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        internal ParagraphFormatting Current { get; }
        private readonly string _surface;
        private readonly DrawingGroup? _group;
        private readonly Shape? _shape;
        private readonly HeaderFooter? _story;
        private readonly Footnote? _note;
        private readonly Block? _root;
        internal Fixture(string surface)
        {
            _surface = surface; Current = Before with { SpaceAfterPt = 24 };
            Revision = new(Before, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Normal") };
            Source = new Paragraph("Review target") { StyleId = "Heading1", Formatting = Current, ParagraphFormatRevision = Revision };
            Document.Blocks.Add(Sibling);
            if (surface == "group")
            {
                _shape = new Shape(ShapeKind.TextBox, 120, 40, "#FFFFFF"); _shape.TextParagraphs.Add(Source);
                _group = new DrawingGroup(); _group.Children.Add(_shape);
                Document.Blocks.Add(new Paragraph { Runs = { Run.FromDrawingGroup(_group) } });
            }
            else
            {
                Document.Blocks.Add(new Paragraph("Body anchor"));
                var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Source); _root = table;
                if (surface == "header")
                { _story = HeaderFooter.FromOrderedBlocks([table]); Document.FinalSectionHeadersFooters.Header = _story; _story.EnsureValidStructure(); }
                else
                {
                    _note = Footnote.FromOrderedBlocks(7, [table]); Document.Footnotes[7] = _note;
                    ((Paragraph)Document.Blocks[1]).Runs.Add(Run.FootnoteReference(7)); _note.OrderedStory!.EnsureValidStructure();
                }
            }
            HeaderFooter.ValidateOrderedDocumentOwnership(Document);
        }
        internal void ReplaceOwner()
        {
            if (_surface == "group")
            { var foreign = new Shape(ShapeKind.TextBox, 120, 40, "#FFFFFF"); foreign.TextParagraphs.Add(Source); _group!.Children[0] = foreign; }
            else if (_surface == "header") Document.FinalSectionHeadersFooters.Header = HeaderFooter.FromOrderedBlocks([_root!]);
            else Document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [_root!]);
        }
        internal void RestoreOwner()
        {
            if (_surface == "group") _group!.Children[0] = _shape!;
            else if (_surface == "header") Document.FinalSectionHeadersFooters.Header = _story;
            else Document.Footnotes[7] = _note!;
        }
        internal RevisionEntry Entry() => RevisionList.Enumerate(Document).Should()
            .ContainSingle(entry => entry.Target == RevisionEntryTarget.ParagraphProperties && ReferenceEquals(entry.Paragraph, Source)).Which;
    }
}
