namespace FreeW.Core.Model.Tests;

public sealed class NamedStyleCatalogDeltaCommandTests
{
    [Fact]
    public void BuiltInDeltaRestoresOnlyItsInsertedKeysAndReusesTheirExactDefinitions()
    {
        var document = TextDocument.CreateEmpty(); document.Styles.ContainsKey("IntenseEmphasis").Should().BeFalse();
        var prior = document.Styles.ToArray(); var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new NamedStyleCatalogDeltaCommand(document, "IntenseEmphasis"));
        var added = document.Styles["IntenseEmphasis"]; added.Run.Bold.Should().BeTrue();
        bus.Undo().Should().BeTrue(); document.Styles.Keys.Should().Equal(prior.Select(pair => pair.Key));
        prior.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        bus.Redo().Should().BeTrue(); document.Styles["IntenseEmphasis"].Should().BeSameAs(added);
    }

    [Fact]
    public void EqualDataInsertedDefinitionReplacementDoesNotAcquireUndoOwnership()
    {
        var document = TextDocument.CreateEmpty(); var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new NamedStyleCatalogDeltaCommand(document, "IntenseEmphasis"));
        var replacement = new DocumentStyle(document.Styles["IntenseEmphasis"]);
        document.Styles["IntenseEmphasis"] = replacement;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        document.Styles["IntenseEmphasis"].Should().BeSameAs(replacement);
    }

    [Fact]
    public void NoteApplicationPreflightsItsLaterTypedRunChildBeforeAnyCatalogInsertion()
    {
        var document = TextDocument.CreateEmpty(); var p = new Paragraph("target") { StyleId = "Normal" };
        document.Footnotes[7] = new Footnote(7) { Content = { p } };
        var owner = NoteStoryOwner.Capture(document, 7, true); var address = owner.ParagraphAddress(p);
        var edit = NoteLiteralEditPlanner.PrepareNamedStyle(address, 0, 6, "IntenseEmphasis",
            BuiltInStyles.Find("IntenseEmphasis")!.Create().Run)!;
        var apply = new NoteNamedStyleApplicationCommand(owner, "IntenseEmphasis",
            new IDocumentCommand[] { new NoteParagraphStyleCommand(address, "Normal"), edit });
        var replacement = new Run("target", p.Runs[0].Formatting); p.Runs[0] = replacement;
        var before = document.Styles.ToArray(); var bus = new DocumentCommandBus(new Context(document));
        Action execute = () => bus.Execute(apply); execute.Should().Throw<InvalidOperationException>();
        document.Styles.ContainsKey("IntenseEmphasis").Should().BeFalse(); p.Runs[0].Should().BeSameAs(replacement);
        document.Styles.Keys.Should().Equal(before.Select(pair => pair.Key));
        before.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        p.StyleId.Should().Be("Normal"); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void NoteOwnedLazyApplicationRefreshesProjectionAndUndoesCatalogWithContent()
    {
        var document = TextDocument.CreateEmpty(); var p = new Paragraph("target") { StyleId = "Normal" };
        document.Footnotes[7] = new Footnote(7) { Content = { p } };
        var ownerBus = new DocumentCommandBus(new Context(document)); var projection = new TextDocument(); projection.Blocks.Add(p);
        var view = DocumentCommandBus.CreateNoteBound(ownerBus, document, 7, true, new Context(projection));
        var owner = NoteStoryOwner.Capture(document, 7, true); var address = owner.ParagraphAddress(p);
        var style = BuiltInStyles.Find("IntenseEmphasis")!.Create();
        var edit = NoteLiteralEditPlanner.PrepareNamedStyle(address, 0, 6, style.Id, style.Run)!;
        view.Execute(new NoteNamedStyleApplicationCommand(owner, style.Id, new IDocumentCommand[] { edit }));
        document.Styles[style.Id].Run.Should().Be(style.Run); projection.Styles[style.Id].Run.Should().Be(style.Run);
        p.Runs[0].StyleId.Should().Be(style.Id); var definition = document.Styles[style.Id];
        ownerBus.Undo().Should().BeTrue(); document.Styles.ContainsKey(style.Id).Should().BeFalse(); projection.Styles.ContainsKey(style.Id).Should().BeFalse();
        p.Runs[0].StyleId.Should().BeNull(); ownerBus.Redo().Should().BeTrue();
        document.Styles[style.Id].Should().BeSameAs(definition); p.Runs[0].StyleId.Should().Be(style.Id);
    }

    [Fact]
    public void LazyApplyThenModifyUndoModifyUndoApplyKeepsLegitimateCatalogOwnershipAndSavedIdentity()
    {
        var document = TextDocument.CreateEmpty(); var paragraph = (Paragraph)document.Blocks[0];
        var bus = new DocumentCommandBus(new Context(document)); var saved = bus.GetCommittedState();
        saved.Availability.Should().Be(DocumentCommittedStateAvailability.Available); saved.Identity.Should().NotBeNull();
        var before = document.Styles.ToArray();
        DocumentUndoGroupExecutor.Execute(bus, new IDocumentCommand[]
        {
            new NamedStyleCatalogDeltaCommand(document, "IntenseQuote"),
            new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "IntenseQuote")
        }, "Apply Style");
        var applied = bus.GetCommittedState(); applied.Identity.Should().NotBe(saved.Identity);
        bus.Execute(new StyleCatalogCommand("Modify Style", current =>
            StyleManager.ModifyStyle(current, "IntenseQuote", run: current.Styles["IntenseQuote"].Run with { ColorHex = "#123456" })));
        bus.Undo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(applied.Identity);
        Action undoApply = () => bus.Undo(); undoApply.Should().NotThrow(
            "Undo of a legitimate later catalog command must restore the ownership needed by the earlier typed delta");
        document.Styles.ContainsKey("IntenseQuote").Should().BeFalse();
        document.Styles.Keys.Should().Equal(before.Select(pair => pair.Key));
        before.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        bus.Redo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(applied.Identity);
    }

    [Fact]
    public void CreateLazyApplyUndoBothAndRedoBothRestoresTheSameDefinitionOwners()
    {
        var document = TextDocument.CreateEmpty(); var paragraph = (Paragraph)document.Blocks[0];
        var bus = new DocumentCommandBus(new Context(document)); var saved = bus.GetCommittedState();
        var creations = 0; DocumentStyle? created = null;
        bus.Execute(new StyleCatalogCommand("Create Style", current =>
        {
            creations++;
            created = StyleManager.CreateStyle(current, "Owned custom style", "Normal", RunFormatting.Default, ParagraphFormatting.Default);
        }));
        var createState = bus.GetCommittedState(); var createdDefinition = created!;
        DocumentUndoGroupExecutor.Execute(bus, new IDocumentCommand[]
        {
            new NamedStyleCatalogDeltaCommand(document, "IntenseQuote"),
            new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "IntenseQuote")
        }, "Apply Style");
        var applied = bus.GetCommittedState();
        bus.Undo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(createState.Identity);
        bus.Undo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        document.Styles.ContainsKey(createdDefinition.Id).Should().BeFalse();
        bus.Redo().Should().BeTrue(); document.Styles[createdDefinition.Id].Should().BeSameAs(createdDefinition);
        creations.Should().Be(1, "Redo restores the accepted catalog rather than rerunning the acquisition callback");
        Action redoApply = () => bus.Redo(); redoApply.Should().NotThrow();
        bus.GetCommittedState().Identity.Should().Be(applied.Identity); document.Styles.ContainsKey("IntenseQuote").Should().BeTrue();
    }

    [Fact]
    public void LazyApplyDeleteUndoDeleteUndoApplyAndRedoBothPreservesCatalogOwnership()
    {
        var document = TextDocument.CreateEmpty(); var paragraph = (Paragraph)document.Blocks[0];
        var custom = StyleManager.CreateStyle(document, "Owned custom style", "Normal", RunFormatting.Default, ParagraphFormatting.Default);
        var bus = new DocumentCommandBus(new Context(document)); var saved = bus.GetCommittedState(); var prior = document.Styles.ToArray();
        DocumentUndoGroupExecutor.Execute(bus, new IDocumentCommand[]
        {
            new NamedStyleCatalogDeltaCommand(document, "IntenseQuote"),
            new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "IntenseQuote")
        }, "Apply Style");
        var applied = bus.GetCommittedState();
        bus.Execute(new DeleteStyleCommand(custom.Id)); var deleted = bus.GetCommittedState();
        bus.Undo().Should().BeTrue(); document.Styles[custom.Id].Should().BeSameAs(custom);
        bus.GetCommittedState().Identity.Should().Be(applied.Identity);
        Action undoApply = () => bus.Undo(); undoApply.Should().NotThrow();
        bus.GetCommittedState().Identity.Should().Be(saved.Identity); document.Styles.Keys.Should().Equal(prior.Select(pair => pair.Key));
        prior.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        bus.Redo().Should().BeTrue(); bus.Redo().Should().BeTrue();
        bus.GetCommittedState().Identity.Should().Be(deleted.Identity); document.Styles.ContainsKey(custom.Id).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegitimateCatalogRestoreStillRefusesArbitraryEqualDataReplacement(bool delete)
    {
        var document = TextDocument.CreateEmpty();
        var custom = StyleManager.CreateStyle(document, "Owned custom style", "Normal", RunFormatting.Default, ParagraphFormatting.Default);
        var bus = new DocumentCommandBus(new Context(document));
        if (delete) bus.Execute(new DeleteStyleCommand(custom.Id));
        else bus.Execute(new StyleCatalogCommand("Modify Style", current =>
            StyleManager.ModifyStyle(current, custom.Id, run: current.Styles[custom.Id].Run with { Bold = true })));
        var foreign = new DocumentStyle(document.Styles["Normal"]); document.Styles["Normal"] = foreign;
        var before = document.Styles.ToArray();
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        document.Styles.Keys.Should().Equal(before.Select(pair => pair.Key));
        before.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        document.Styles["Normal"].Should().BeSameAs(foreign);
    }

    [Fact]
    public void ExistingInPlaceCatalogFormattingCallbacksRestoreTheirFrozenValuesOnTheSameInstances()
    {
        var document = TextDocument.CreateEmpty(); var original = document.Styles["Normal"];
        var run = original.Run; var paragraph = original.Paragraph; var numbering = original.PreservedNumbering;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new StyleCatalogCommand("Modify Style", current =>
        {
            current.Styles["Normal"].Run = run with { Bold = true, LanguageTag = "el-GR" };
            current.Styles["Normal"].Paragraph = paragraph with { IndentLeftPt = 23 };
            current.Styles["Normal"].PreservedNumbering = new PreservedNumbering(7, 2);
        }));
        var acceptedRun = original.Run; var acceptedParagraph = original.Paragraph;
        bus.Undo().Should().BeTrue(); document.Styles["Normal"].Should().BeSameAs(original);
        original.Run.Should().Be(run); original.Paragraph.IndentLeftPt.Should().Be(paragraph.IndentLeftPt);
        original.PreservedNumbering.Should().Be(numbering);
        bus.Redo().Should().BeTrue(); document.Styles["Normal"].Should().BeSameAs(original);
        original.Run.Should().Be(acceptedRun); original.Paragraph.IndentLeftPt.Should().Be(acceptedParagraph.IndentLeftPt);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }
}
