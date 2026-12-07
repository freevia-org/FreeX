namespace FreeW.Core.Model.Tests;

public sealed class NamedStyleTextInputCommandTests
{
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void TwoConcreteInputsKeepStyleAndCatalogInEachAcceptedGesture(bool note, bool existing)
    {
        var document = Source(existing, out var paragraph);
        if (note) { document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY")); document.Footnotes[7] = new Footnote(7) { Content = { paragraph } }; }
        var bus = new DocumentCommandBus(new Context(document)); var before = bus.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); using var subscription = bus.ObserveCommittedTransitions(transitions.Add, _ => { });
        NamedStyleTextInputCommand Create(string text)
        {
            if (!note) return NamedStyleTextInputCommand.ForBody(document, 0, paragraph.PlainText.Length, text, RunFormatting.Default with { Bold = true }, "Strong")!;
            var owner = NoteStoryOwner.Capture(document, 7, true); var run = paragraph.Runs[^1];
            return NamedStyleTextInputCommand.ForNote(owner.ParagraphAddress(paragraph), new(run, paragraph.Runs.Count - 1, run.Text.Length), text,
                RunFormatting.Default with { Bold = true }, "Strong")!;
        }
        void Input(string text)
        {
            using var scope = bus.BeginCommandScope(); var command = Create(text); command.Should().NotBeNull();
            bus.Execute(command); command.Receipt.Should().NotBeNull(); command.Receipt!.IsCurrent.Should().BeTrue();
            command.Receipt.CaretOffset.Should().Be(paragraph.PlainText.Length); scope.Commit("Typed input").Should().BeTrue();
        }
        document.Styles.ContainsKey("Strong").Should().Be(existing);
        Input("FIRST"); var first = bus.GetCommittedState(); var definition = document.Styles["Strong"];
        Input("SECOND"); paragraph.PlainText.Should().Be("BASEFIRSTSECOND");
        paragraph.Runs.Where(run => run.Text.Contains("FIRST") || run.Text.Contains("SECOND")).Should().OnlyContain(run => run.StyleId == "Strong");
        transitions.Should().HaveCount(2).And.OnlyContain(receipt => receipt.Kind == DocumentCommittedTransitionKind.HistoryCommit);
        bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASEFIRST"); bus.GetCommittedState().Identity.Should().Be(first.Identity);
        bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASE"); document.Styles.ContainsKey("Strong").Should().Be(existing);
        bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); bus.Redo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASEFIRSTSECOND");
        document.Styles["Strong"].Should().BeSameAs(definition);
        if (note) ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODY");
    }

    [Fact]
    public void RealScopeRollbackRestoresTextCatalogAndSavedIdentityWithoutPublication()
    {
        var document = Source(false, out var paragraph); var bus = new DocumentCommandBus(new Context(document));
        var state = bus.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        using var subscription = bus.ObserveCommittedTransitions(transitions.Add, _ => { });
        using (var scope = bus.BeginCommandScope())
        {
            bus.Execute(NamedStyleTextInputCommand.ForBody(document, 0, 4, "TYPED", RunFormatting.Default, "Strong")!);
            paragraph.PlainText.Should().Be("BASETYPED"); document.Styles.Should().ContainKey("Strong");
            scope.Rollback().Should().BeEmpty();
        }
        paragraph.PlainText.Should().Be("BASE"); document.Styles.Should().NotContainKey("Strong");
        bus.GetCommittedState().Identity.Should().Be(state.Identity); transitions.Should().BeEmpty(); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void TypedTrackingMetadataIsCapturedAndDoesNotConsultLaterAuthorOrPolicy()
    {
        var document = Source(false, out var paragraph); document.TrackRevisions = true;
        var bus = new DocumentCommandBus(new Context(document));
        var command = NamedStyleTextInputCommand.ForBody(document, 0, 4, "TRACKED", RunFormatting.Default, "Strong",
            new(RevisionKind.Inserted, "Captured author", "2026-12-07T10:00:00Z"))!;
        bus.Execute(command); var run = paragraph.Runs.Single(run => run.Text == "TRACKED");
        run.StyleId.Should().Be("Strong"); run.Revision.Should().Be(RevisionKind.Inserted);
        run.RevisionAuthor.Should().Be("Captured author"); run.RevisionDateXml.Should().Be("2026-12-07T10:00:00Z");
        document.TrackRevisions = false; bus.Undo().Should().BeTrue(); bus.Redo().Should().BeTrue();
        run = paragraph.Runs.Single(run => run.Text == "TRACKED"); run.StyleId.Should().Be("Strong");
        run.Revision.Should().Be(RevisionKind.Inserted); run.RevisionAuthor.Should().Be("Captured author");
    }

    [Fact]
    public void CatalogReplacementRefusesBeforeAnySiblingUndoWrites()
    {
        var document = Source(false, out var paragraph); var bus = new DocumentCommandBus(new Context(document));
        using (var scope = bus.BeginCommandScope())
        {
            bus.Execute(NamedStyleTextInputCommand.ForBody(document, 0, 4, "TYPED", RunFormatting.Default, "Strong")!);
            bus.Execute(new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting with { Alignment = TextAlignment.Center }, paragraph.StyleId));
            scope.Commit("Typed and format");
        }
        var foreign = new DocumentStyle(document.Styles["Strong"]); document.Styles["Strong"] = foreign;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        paragraph.PlainText.Should().Be("BASETYPED"); paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        document.Styles["Strong"].Should().BeSameAs(foreign);
    }

    [Fact]
    public void StaleNoteOwnerIsRefusedBeforeSeedingAnyDefinition()
    {
        var document = Source(false, out var paragraph); document.Footnotes[7] = new Footnote(7) { Content = { paragraph } };
        document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        var address = NoteStoryOwner.Capture(document, 7, true).ParagraphAddress(paragraph);
        var command = NamedStyleTextInputCommand.ForNote(address, new(paragraph.Runs[0], 0, 4), "TYPED", RunFormatting.Default, "Strong")!;
        document.Footnotes[7] = new Footnote(7) { Content = { new Paragraph("FOREIGN") } };
        var bus = new DocumentCommandBus(new Context(document)); Action edit = () => bus.Execute(command);
        edit.Should().Throw<InvalidOperationException>(); paragraph.PlainText.Should().Be("BASE"); document.Styles.Should().NotContainKey("Strong");
        document.Footnotes[7].Content[0].PlainText.Should().Be("FOREIGN"); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void EmptyUnknownAndTrackedNoteInputsCannotSeedOrBecomeCommands()
    {
        var document = Source(false, out var paragraph);
        NamedStyleTextInputCommand.ForBody(document, 0, 4, "", RunFormatting.Default, "Strong").Should().BeNull();
        NamedStyleTextInputCommand.ForBody(document, 0, 4, "X", RunFormatting.Default, "Unknown").Should().BeNull();
        document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY")); document.Footnotes[7] = new Footnote(7) { Content = { paragraph } };
        document.TrackRevisions = true; var address = NoteStoryOwner.Capture(document, 7, true).ParagraphAddress(paragraph);
        NamedStyleTextInputCommand.ForNote(address, new(paragraph.Runs[0], 0, 4), "X", RunFormatting.Default, "Strong").Should().BeNull();
        paragraph.PlainText.Should().Be("BASE"); document.Styles.Should().NotContainKey("Strong");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegitimateLaterInPlaceFormattingInTheSameQuietScopeKeepsUndoAndRedoAvailable(bool note)
    {
        var f = ReplaySource(note); var before = ReplaySnapshot(f); var saved = f.Owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>(); using var observe = f.Owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        Run inserted;
        using (var scope = f.Owner.BeginCommandScope())
        {
            var input = ReplayInput(f, note); f.View.Execute(input);
            f.Paragraph.PlainText.Should().Be("BASETYPED"); f.Document.Styles.Should().ContainKey("Strong");
            input.Receipt.Should().NotBeNull(); input.Receipt!.IsCurrent.Should().BeTrue();
            inserted = f.Paragraph.Runs.Single(run => run.Text == "TYPED"); inserted.StyleId.Should().Be("Strong");
            // This existing recordable command changes this actual attached run in place. The
            // insertion's live receipt is correctly stale; its historical stage remains legitimate.
            f.View.Execute(new FormatParagraphRunsCommand(0, format => format with { Italic = true }));
            f.Paragraph.Runs.Single(run => run.Text == "TYPED").Should().BeSameAs(inserted);
            inserted.Formatting.Italic.Should().BeTrue(); input.Receipt.IsCurrent.Should().BeFalse();
            scope.Commit("Type style then format").Should().BeTrue();
        }
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        var after = ReplaySnapshot(f); var accepted = f.Owner.GetCommittedState(); var definition = f.Document.Styles["Strong"];
        Action undo = () => f.Owner.Undo().Should().BeTrue();
        undo.Should().NotThrow("both source steps were admitted by this actual quiet scope and have recorded intermediate ownership");
        ReplaySnapshot(f).Should().Be(before); f.Owner.GetCommittedState().Identity.Should().Be(saved.Identity);
        Action redo = () => f.Owner.Redo().Should().BeTrue(); redo.Should().NotThrow();
        ReplaySnapshot(f).Should().Be(after); f.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        f.Paragraph.Runs.Single(run => run.Text == "TYPED").Should().BeSameAs(inserted);
        inserted.Formatting.Italic.Should().BeTrue(); f.Document.Styles["Strong"].Should().BeSameAs(definition);
        if (note) ((Paragraph)f.Document.Blocks[0]).PlainText.Should().Be("BODY");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnreportedFormattingAfterTheRecordedBoundaryStillRefusesBeforeAnySiblingUndo(bool note)
    {
        var f = ReplaySource(note);
        using (var scope = f.Owner.BeginCommandScope())
        {
            f.View.Execute(ReplayInput(f, note));
            f.View.Execute(new FormatParagraphRunsCommand(0, format => format with { Italic = true }));
            scope.Commit("Type style then format").Should().BeTrue();
        }
        var inserted = f.Paragraph.Runs.Single(run => run.Text == "TYPED"); inserted.Formatting.Italic.Should().BeTrue();
        var definition = f.Document.Styles["Strong"];
        inserted.Formatting = inserted.Formatting with { FontSizePt = 31 };
        var foreign = ReplaySnapshot(f); Action undo = () => f.Owner.Undo();
        undo.Should().Throw<InvalidOperationException>("an unreported formatting mutation is outside every recorded stage");
        ReplaySnapshot(f).Should().Be(foreign, "preflight must precede both the formatting sibling and the text/catalog inverse");
        f.Paragraph.Runs.Single(run => run.Text == "TYPED").Should().BeSameAs(inserted);
        inserted.Formatting.FontSizePt.Should().Be(31); inserted.Formatting.Italic.Should().BeTrue();
        f.Document.Styles["Strong"].Should().BeSameAs(definition); f.Owner.CanUndo.Should().BeTrue(); f.Owner.CanRedo.Should().BeFalse();
    }

    private sealed record ReplayFixture(TextDocument Document, Paragraph Paragraph, DocumentCommandBus Owner, DocumentCommandBus View);
    private static ReplayFixture ReplaySource(bool note)
    {
        var document = Source(false, out var paragraph); var owner = new DocumentCommandBus(new Context(document));
        if (!note) return new(document, paragraph, owner, owner);
        document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        document.Footnotes[7] = new Footnote(7) { Content = { paragraph } };
        var projection = new TextDocument(); projection.Blocks.Add(paragraph);
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 7, true, new Context(projection));
        projection.Blocks.Single().Should().BeSameAs(paragraph);
        return new(document, paragraph, owner, view);
    }
    private static NamedStyleTextInputCommand ReplayInput(ReplayFixture fixture, bool note)
    {
        if (!note) return NamedStyleTextInputCommand.ForBody(fixture.Document, 0, 4, "TYPED", RunFormatting.Default, "Strong")!;
        var address = NoteStoryOwner.Capture(fixture.Document, 7, true).ParagraphAddress(fixture.Paragraph);
        return NamedStyleTextInputCommand.ForNote(address, new(fixture.Paragraph.Runs[0], 0, 4), "TYPED", RunFormatting.Default, "Strong")!;
    }
    private static string ReplaySnapshot(ReplayFixture fixture) => System.Text.Json.JsonSerializer.Serialize(new {
        fixture.Paragraph, Body = fixture.Document.Blocks.Cast<object>().ToArray(),
        fixture.Document.Footnotes, Styles = fixture.Document.Styles.OrderBy(pair => pair.Key).ToArray() });

    private static TextDocument Source(bool existing, out Paragraph paragraph)
    {
        var document = new TextDocument(); document.Blocks.Add(paragraph = new Paragraph("BASE"));
        if (existing) document.Styles["Strong"] = BuiltInStyles.Find("Strong")!.Create();
        return document;
    }
}
