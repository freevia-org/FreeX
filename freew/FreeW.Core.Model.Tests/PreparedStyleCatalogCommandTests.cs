namespace FreeW.Core.Model.Tests;

public sealed class PreparedStyleCatalogCommandTests
{
    [Theory]
    [InlineData("definition")]
    [InlineData("dependency")]
    [InlineData("policy")]
    public void OriginalCatalogIntentRefusesForeignDefinitionsAndPolicyBeforeWriting(string change)
    {
        var document = Create(); var intent = new StyleCatalogIntent(document);
        var prepared = intent.PrepareModify("Custom", RunFormatting.Default with { FontSizePt = 18 }, ParagraphFormatting.Default, "Normal", null)!;
        if (change == "policy") document.Styles["Normal"].Run = RunFormatting.Default with { EastAsiaLanguageTag = "ja-JP" };
        else { var id = change == "definition" ? "Custom" : "Normal"; document.Styles[id] = new DocumentStyle(document.Styles[id]); }
        var current = document.Styles.ToArray(); var bus = new DocumentCommandBus(new Context(document));
        intent.IsCurrent.Should().BeFalse(); Action apply = () => bus.Execute(prepared); apply.Should().Throw<InvalidOperationException>();
        current.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        document.Styles["Custom"].Run.FontSizePt.Should().Be(12); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void NewBodyDefinitionAndCapturedParagraphAreOneIdentityPreservingUndoBoundary()
    {
        var document = Create(); var paragraph = (Paragraph)document.Blocks[0]; var catalog = document.Styles.ToArray();
        var bus = new DocumentCommandBus(new Context(document)); var saved = bus.GetCommittedState();
        var prepared = new StyleCatalogIntent(document).PrepareCreate("Created", "Custom", RunFormatting.Default with { FontSizePt = 18 }, ParagraphFormatting.Default, "Normal");
        document.Styles.ContainsKey(prepared.StyleId).Should().BeFalse();
        var command = new PreparedNewStyleApplicationCommand(prepared, new[] {
            new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, prepared.StyleId) });
        bus.Execute(command); var accepted = bus.GetCommittedState(); prepared.AcceptedCatalog!.IsCurrent.Should().BeTrue();
        document.Styles[prepared.StyleId].Should().BeSameAs(prepared.Definition); paragraph.StyleId.Should().Be(prepared.StyleId);
        bus.Undo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
        document.Styles.ContainsKey(prepared.StyleId).Should().BeFalse(); paragraph.StyleId.Should().Be("Custom");
        bus.Redo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        document.Styles[prepared.StyleId].Should().BeSameAs(prepared.Definition); paragraph.StyleId.Should().Be(prepared.StyleId);
    }

    [Fact]
    public void ReplacedCapturedParagraphRefusesNewWithoutPartialCatalogInsertion()
    {
        var document = Create(); var original = (Paragraph)document.Blocks[0];
        var prepared = new StyleCatalogIntent(document).PrepareCreate("Created", "Custom", RunFormatting.Default, ParagraphFormatting.Default, null);
        var command = new PreparedNewStyleApplicationCommand(prepared, new[] {
            new SourceBoundParagraphFormattingCommand(document, 0, original, original.Formatting, prepared.StyleId) });
        document.Blocks[0] = new Paragraph("foreign"); var bus = new DocumentCommandBus(new Context(document));
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        document.Styles.ContainsKey(prepared.StyleId).Should().BeFalse(); original.StyleId.Should().Be("Custom"); bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoteNewUsesCanonicalCatalogAndHistorySurvivesItsViewDetachment(bool endnote)
    {
        var f = Note(endnote); var prior = f.Document.Styles.ToArray(); var saved = f.Bus.GetCommittedState();
        var prepared = new StyleCatalogIntent(f.Document).PrepareCreate("Note created", "Custom", RunFormatting.Default with { FontSizePt = 18 }, ParagraphFormatting.Default, null);
        f.View.Execute(new NoteNewStyleApplicationCommand(f.Owner, prepared, new[] { new NoteParagraphStyleCommand(f.Address, prepared.StyleId) }));
        var accepted = f.Bus.GetCommittedState(); f.Paragraph.StyleId.Should().Be(prepared.StyleId);
        f.Document.Styles[prepared.StyleId].Should().BeSameAs(prepared.Definition);
        f.Projection.Styles[prepared.StyleId].Run.Should().Be(prepared.Definition!.Run);
        ((Paragraph)f.Document.Blocks[0]).StyleId.Should().Be("Custom"); f.View.DetachNoteBinding();
        f.Bus.Undo().Should().BeTrue(); f.Bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        prior.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key]));
        f.Paragraph.StyleId.Should().Be("Custom"); f.Document.Styles.ContainsKey(prepared.StyleId).Should().BeFalse();
        f.Bus.Redo().Should().BeTrue(); f.Bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        f.Document.Styles[prepared.StyleId].Should().BeSameAs(prepared.Definition); f.Paragraph.StyleId.Should().Be(prepared.StyleId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrackedOrForcedNoteNewRefusesBeforeAnyCanonicalCatalogWrite(bool forced)
    {
        var f = Note(false);
        if (forced) f.Document.Protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly); else f.Document.TrackRevisions = true;
        var prepared = new StyleCatalogIntent(f.Document).PrepareCreate("Note created", "Custom", RunFormatting.Default, ParagraphFormatting.Default, null);
        var before = f.Document.Styles.ToArray();
        Action apply = () => f.View.Execute(new NoteNewStyleApplicationCommand(f.Owner, prepared, new[] { new NoteParagraphStyleCommand(f.Address, prepared.StyleId) }));
        apply.Should().Throw<InvalidOperationException>(); f.Document.Styles.ContainsKey(prepared.StyleId).Should().BeFalse();
        before.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key]));
        f.Paragraph.StyleId.Should().Be("Custom"); f.Bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoteGlobalModifyOrDeletePublishesCanonicalDefinitionsAndPeerHistory(bool delete)
    {
        var f = Note(false); var original = f.Document.Styles["Custom"]; var intent = new StyleCatalogIntent(f.Document);
        var prepared = delete ? intent.PrepareDelete("Custom")! : intent.PrepareModify("Custom", original.Run with { FontSizePt = 18 }, original.Paragraph, "Normal", null)!;
        f.View.Execute(new NotePreparedStyleCatalogCommand(f.Owner, prepared));
        if (delete) f.Document.Styles.ContainsKey("Custom").Should().BeFalse();
        else { f.Document.Styles["Custom"].Run.FontSizePt.Should().Be(18); f.Projection.Styles["Custom"].Run.FontSizePt.Should().Be(18); }
        f.View.DetachNoteBinding(); f.Bus.Undo().Should().BeTrue(); f.Document.Styles["Custom"].Should().BeSameAs(original);
        f.Bus.Redo().Should().BeTrue(); prepared.AcceptedCatalog!.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void AcceptedReceiptPrecedesPublicationAndCannotCertifyObserversForeignCatalog()
    {
        var document = Create(); var bus = new DocumentCommandBus(new Context(document));
        var prepared = new StyleCatalogIntent(document).PrepareModify("Custom", RunFormatting.Default with { FontSizePt = 18 }, ParagraphFormatting.Default, "Normal", null)!;
        StyleCatalogIntent? duringPublication = null;
        bus.Changed += () =>
        {
            duringPublication = prepared.AcceptedCatalog; duringPublication.Should().NotBeNull(); duringPublication!.IsCurrent.Should().BeTrue();
            document.Styles["Custom"] = new DocumentStyle(document.Styles["Custom"]);
        };
        bus.Execute(prepared); duringPublication.Should().BeSameAs(prepared.AcceptedCatalog);
        prepared.AcceptedCatalog!.IsCurrent.Should().BeFalse(); document.Styles["Custom"].Run.FontSizePt.Should().Be(18);
    }

    private static TextDocument Create()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Styles["Custom"] = new DocumentStyle { Id = "Custom", Name = "Custom", BasedOnStyleId = "Normal", Run = RunFormatting.Default with { FontSizePt = 12 } };
        document.Blocks.Add(new Paragraph("BODY") { StyleId = "Custom" }); return document;
    }
    private static (TextDocument Document, Paragraph Paragraph, NoteStoryOwner Owner, NoteParagraphAddress Address,
        DocumentCommandBus Bus, DocumentCommandBus View, TextDocument Projection) Note(bool endnote)
    {
        var document = Create(); var paragraph = new Paragraph("NOTE") { StyleId = "Custom" };
        if (endnote) document.Endnotes[7] = new Endnote(7) { Content = { paragraph } };
        else document.Footnotes[7] = new Footnote(7) { Content = { paragraph } };
        var owner = NoteStoryOwner.Capture(document, 7, !endnote); var bus = new DocumentCommandBus(new Context(document));
        var projection = new TextDocument(); projection.Blocks.Add(paragraph);
        var view = DocumentCommandBus.CreateNoteBound(bus, document, 7, !endnote, new Context(projection));
        return (document, paragraph, owner, owner.ParagraphAddress(paragraph), bus, view, projection);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
