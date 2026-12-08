namespace FreeW.Core.Model.Tests;

public sealed class ShapeClipboardRichPasteTests
{
    [Fact]
    public void RichRangeRetainsRunsAndOnlyItsInterParagraphMarksThenRestoresTheDestinationTailMark()
    {
        var source = new Paragraph("ABCD") { MarkFormatting = RunFormatting.Default with { Italic = true }, MarkRevisionAuthor = "destination" };
        var first = new Paragraph("X") { MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "copied", MarkRevisionDateXml = "date", MarkFormatting = RunFormatting.Default with { Bold = true } };
        var last = new Paragraph("Y") { MarkRevision = RevisionKind.Deleted, MarkRevisionAuthor = "not-selected" };
        last.Runs[0].HyperlinkUrl = "https://example.invalid/fixture"; last.Runs[0].StyleId = "Copied";
        var plan = StoryParagraphRichPastePlanner.Plan([source], new(source.Runs[0], 0, 1), new(source.Runs[0], 0, 3), [first, last]);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("AX", "YD");
        plan.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted); plan.Paragraphs[0].MarkRevisionAuthor.Should().Be("copied");
        plan.Paragraphs[1].MarkRevision.Should().Be(source.MarkRevision); plan.Paragraphs[1].MarkFormatting.Should().Be(source.MarkFormatting);
        plan.Paragraphs[1].MarkRevisionAuthor.Should().Be(source.MarkRevisionAuthor);
        var inserted = plan.Paragraphs[1].Runs[0]; inserted.StyleId.Should().Be("Copied"); inserted.HyperlinkUrl.Should().Be(last.Runs[0].HyperlinkUrl);
        plan.CaretParagraphIndex.Should().Be(1); plan.CaretTextOffset.Should().Be(1); source.PlainText.Should().Be("ABCD"); first.PlainText.Should().Be("X"); last.PlainText.Should().Be("Y");
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void WholeFieldIsPreservedButPartialAtomicDestinationRefuses(bool partial)
    {
        var field = Run.ComplexFieldRun(" PAGE ", "CACHE"); var source = new Paragraph(); source.Runs.Add(field);
        var payload = new Paragraph("X");
        var plan = StoryParagraphRichPastePlanner.Plan([source], new(field, 0, partial ? 1 : 0), new(field, 0, 5, AfterAtomic: true), [payload]);
        plan.Outcome.Should().Be(partial ? StoryParagraphRangeEditOutcome.Refused : StoryParagraphRangeEditOutcome.Planned);
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(field); field.Text.Should().Be("CACHE"); field.ComplexField!.Instruction.Should().Be(" PAGE ");
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void PasteOwnsItsStyleClosureAndExactParagraphsAcrossUndoRedo(bool grouped)
    {
        var f = Create(grouped); var before = f.Bus.GetCommittedState(); var catalog = f.Document.Styles.ToArray();
        var command = Command(f, "X", "Copied"); f.Document.Styles.ContainsKey("Copied").Should().BeFalse(); command.IsApplied.Should().BeFalse();
        f.Bus.Execute(command); command.IsApplied.Should().BeTrue(); f.Shape.TextParagraphs[0].PlainText.Should().Be("AXD");
        var insertedDefinition = f.Document.Styles["Copied"]; var acceptedParagraph = f.Shape.TextParagraphs[0]; var accepted = f.Bus.GetCommittedState();
        f.Bus.Undo().Should().BeTrue(); command.IsApplied.Should().BeFalse(); f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source);
        f.Document.Styles.Should().HaveCount(catalog.Length); catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key]));
        f.Bus.GetCommittedState().Identity.Should().Be(before.Identity); f.Document.Styles.ContainsKey("Copied").Should().BeFalse();
        f.Bus.Redo().Should().BeTrue(); f.Shape.TextParagraphs[0].Should().BeSameAs(acceptedParagraph); f.Document.Styles["Copied"].Should().BeSameAs(insertedDefinition);
        f.Bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
    }

    [Theory]
    [InlineData("run")] [InlineData("paragraph")] [InlineData("catalog")] [InlineData("defaults")] [InlineData("font")]
    public void ForeignSourceOrPolicyRefusesBeforeAnyStyleInsertion(string change)
    {
        var f = Create(false); f.Document.EmbeddedFonts.Add(new("Fixture", [1, 2, 3])); var command = Command(f, "X", "Copied");
        if (change == "run") f.Source.Runs[0] = DocumentModelCloner.CloneRun(f.Source.Runs[0], RevisionClonePolicy.Preserve);
        else if (change == "paragraph") f.Shape.TextParagraphs[0] = new Paragraph("ABCD");
        else if (change == "catalog") f.Document.Styles["Normal"] = new DocumentStyle(f.Document.Styles["Normal"]);
        else if (change == "defaults") f.Document.DefaultParagraph = f.Document.DefaultParagraph with { TabStops = [new(18)] };
        else f.Document.EmbeddedFonts[0].Regular![0] = 9;
        var current = f.Shape.TextParagraphs.ToArray(); var styles = f.Document.Styles.ToArray(); var state = f.Bus.GetCommittedState();
        Action apply = () => f.Bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Document.Styles.ContainsKey("Copied").Should().BeFalse(); f.Shape.TextParagraphs.Should().Equal(current);
        styles.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key])); f.Bus.CanUndo.Should().BeFalse(); f.Bus.GetCommittedState().Should().Be(state);
    }

    [Fact]
    public void ExternalChangesToThePreparedClipboardDataCannotMutateAcceptedPayloadOrDefinitions()
    {
        var f = Create(false); var payload = Incoming(f.Document, "X", "Copied"); var incoming = (Paragraph)payload.Blocks[0];
        var plan = Plan(f, incoming); var command = new PasteSourceBoundShapeTextParagraphsCommand(f.Target, plan.Paragraphs, payload);
        incoming.Runs[0].Text = "FOREIGN"; payload.Styles["Copied"].Run = RunFormatting.Default with { FontSizePt = 99 };
        plan.Paragraphs[0].Runs[0].Text = "CORRUPTED_PROPOSAL";
        f.Bus.Execute(command); f.Shape.TextParagraphs[0].PlainText.Should().Be("AXD"); f.Document.Styles["Copied"].Run.FontSizePt.Should().Be(18);
        f.Bus.Undo().Should().BeTrue(); f.Bus.Redo().Should().BeTrue(); f.Shape.TextParagraphs[0].PlainText.Should().Be("AXD");
    }

    [Fact]
    public void LegitimateLaterStyleModificationRestoresTheInsertedDefinitionOwnerBeforeUndoPaste()
    {
        var f = Create(false); var command = Command(f, "X", "Copied"); f.Bus.Execute(command); var definition = f.Document.Styles["Copied"];
        f.Bus.Execute(new StyleCatalogCommand("Modify", document => document.Styles["Copied"].Run = definition.Run with { Italic = true }));
        f.Bus.Undo().Should().BeTrue(); f.Document.Styles["Copied"].Should().BeSameAs(definition);
        f.Bus.Undo().Should().BeTrue(); f.Document.Styles.ContainsKey("Copied").Should().BeFalse();
        f.Bus.Redo().Should().BeTrue(); f.Document.Styles["Copied"].Should().BeSameAs(definition); f.Bus.Redo().Should().BeTrue(); f.Document.Styles["Copied"].Run.Italic.Should().BeTrue();
    }

    [Fact]
    public void TwoPastesInOneRecordedScopeReplayTheirCatalogAndSourceStages()
    {
        var f = Create(false); var before = f.Bus.GetCommittedState();
        using (var scope = f.Bus.BeginCommandScope())
        {
            f.Bus.Execute(Command(f, "X", "First"));
            var source = f.Shape.TextParagraphs[0]; var payload = Incoming(f.Document, "Y", "Second");
            var plan = StoryParagraphRichPastePlanner.Plan([source], new(source.Runs[0], 0, 0), new(source.Runs[0], 0, 0), payload.Blocks.Cast<Paragraph>().ToArray());
            plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
            f.Bus.Execute(new PasteSourceBoundShapeTextParagraphsCommand(f.Target, plan.Paragraphs, payload)); scope.Commit("Two pastes");
        }
        var text = f.Shape.TextParagraphs[0].PlainText; var accepted = f.Bus.GetCommittedState();
        f.Bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs[0].Should().BeSameAs(f.Source);
        f.Document.Styles.Keys.Should().NotContain("First").And.NotContain("Second"); f.Bus.GetCommittedState().Identity.Should().Be(before.Identity);
        f.Bus.Redo().Should().BeTrue(); f.Shape.TextParagraphs[0].PlainText.Should().Be(text); f.Document.Styles.Keys.Should().Contain("First").And.Contain("Second"); f.Bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ForeignEqualCatalogDefinitionCannotBeAdoptedByUndoOrRedo(bool redo)
    {
        var f = Create(false); f.Bus.Execute(Command(f, "X", "Copied")); if (redo) f.Bus.Undo().Should().BeTrue();
        var key = redo ? "Normal" : "Copied"; var foreign = new DocumentStyle(f.Document.Styles[key]); f.Document.Styles[key] = foreign;
        var paragraphs = f.Shape.TextParagraphs.ToArray(); var text = f.Shape.TextParagraphs[0].PlainText;
        Action replay = () => { if (redo) f.Bus.Redo(); else f.Bus.Undo(); }; replay.Should().Throw<InvalidOperationException>();
        f.Shape.TextParagraphs.Should().Equal(paragraphs); f.Shape.TextParagraphs[0].PlainText.Should().Be(text); f.Document.Styles[key].Should().BeSameAs(foreign);
    }

    [Theory]
    [InlineData("style")] [InlineData("resource")] [InlineData("table")]
    public void UnsupportedOrConflictingPayloadNeverChangesSourceOrCatalog(string change)
    {
        var f = Create(false); var payload = Incoming(f.Document, "X", "Copied");
        if (change == "style") f.Document.Styles["Copied"] = new DocumentStyle { Id = "Copied", Name = "Foreign", Run = RunFormatting.Default };
        else if (change == "resource") { ((Paragraph)payload.Blocks[0]).Runs[0].FootnoteId = 12; payload.Footnotes[12] = new Footnote(12) { Content = { new Paragraph("NOTE") } }; }
        else payload.Blocks.Add(Table.Create(1, 1));
        var plan = Plan(f, (Paragraph)payload.Blocks[0]);
        var catalog = f.Document.Styles.ToArray(); Action create = () => _ = new PasteSourceBoundShapeTextParagraphsCommand(f.Target, plan.Paragraphs, payload);
        create.Should().Throw<ArgumentException>(); f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source);
        catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key])); f.Bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ContextRetargetAfterCatalogAdmissionRollsBackOnlyTheCapturedDocument()
    {
        var f = Create(false); var command = Command(f, "X", "Copied"); var foreign = TextDocument.CreateEmpty();
        var foreignParagraph = (Paragraph)foreign.Blocks[0]; foreignParagraph.Runs.Add(new Run("FOREIGN"));
        var ownCatalog = f.Document.Styles.ToArray(); var foreignCatalog = foreign.Styles.ToArray(); var switched = false;
        var context = new GetterContext(() =>
        {
            if (f.Document.Styles.ContainsKey("Copied")) { switched = true; return foreign; }
            return f.Document;
        });
        Action apply = () => command.Apply(context); apply.Should().Throw<InvalidOperationException>(); switched.Should().BeTrue("the real child preflight must observe the retarget after own catalog insertion");
        f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source); f.Source.PlainText.Should().Be("ABCD"); command.IsApplied.Should().BeFalse();
        f.Document.Styles.Should().HaveCount(ownCatalog.Length); ownCatalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key]));
        foreign.Styles.Should().HaveCount(foreignCatalog.Length); foreignCatalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, foreign.Styles[pair.Key]));
        foreignParagraph.PlainText.Should().Be("FOREIGN"); foreign.Styles.ContainsKey("Copied").Should().BeFalse();
    }

    [Fact]
    public void RetargetAtEveryObservedContextReadCannotWriteForeignCatalogOrText()
    {
        var control = Create(false); var reads = 0; var controlCommand = Command(control, "X", "Copied");
        controlCommand.Apply(new GetterContext(() => { reads++; return control.Document; })); controlCommand.IsApplied.Should().BeTrue(); reads.Should().BeGreaterThan(0);
        var refused = 0;
        for (var boundary = 1; boundary <= reads + 1; boundary++)
        {
            var f = Create(false); var command = Command(f, "X", "Copied"); var foreign = TextDocument.CreateEmpty();
            var foreignSource = (Paragraph)foreign.Blocks[0]; foreignSource.Runs.Add(new Run("FOREIGN"));
            var own = f.Document.Styles.ToArray(); var foreignCatalog = foreign.Styles.ToArray(); var observed = 0;
            var context = new GetterContext(() => ++observed >= boundary ? foreign : f.Document);
            Exception? failure = null; try { command.Apply(context); } catch (InvalidOperationException error) { failure = error; }
            foreign.Styles.Should().HaveCount(foreignCatalog.Length); foreignCatalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, foreign.Styles[pair.Key]));
            foreignSource.PlainText.Should().Be("FOREIGN"); foreign.Styles.ContainsKey("Copied").Should().BeFalse();
            if (failure is not null)
            {
                refused++; command.IsApplied.Should().BeFalse(); f.Source.PlainText.Should().Be("ABCD");
                f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source);
                f.Document.Styles.Should().HaveCount(own.Length); own.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key]));
            }
            else { command.IsApplied.Should().BeTrue(); f.Shape.TextParagraphs[0].PlainText.Should().Be("AXD"); }
        }
        refused.Should().Be(reads, "each actual source-context read is guarded, while the beyond-last-read positive applies only to its captured source");
    }

    [Fact]
    public void RealPngPayloadRefusesBeforeAnyStyleOrSourceMutation()
    {
        var f = Create(false); var payload = Incoming(f.Document, "X", "Copied"); var paragraph = (Paragraph)payload.Blocks[0];
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z/D/PwAG/gL+DHWJ3gAAAABJRU5ErkJggg==");
        paragraph.Runs.Add(Run.FromImage(new InlineImage(png, 12, 12))); var original = paragraph.Runs.ToArray();
        StoryParagraphRichPastePlanner.IsSupportedPayload(payload, out var reason).Should().BeFalse(); reason.Should().NotBeNullOrEmpty();
        var plan = Plan(f, paragraph); plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused);
        PasteSourceBoundShapeTextParagraphsCommand.TryCreate(f.Target, [f.Source], payload, out var command, out _).Should().BeFalse(); command.Should().BeNull();
        paragraph.Runs.Should().Equal(original); paragraph.Runs[^1].Image!.Bytes.Should().Equal(png);
        f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source); f.Document.Styles.ContainsKey("Copied").Should().BeFalse(); f.Bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ABookmarkedMiddleSourceParagraphCannotDisappearThroughPrefixSuffixComposition()
    {
        var first = new Paragraph("AB"); var middle = new Paragraph("CD"); var last = new Paragraph("EF");
        middle.BookmarkNames.Add("middle"); middle.BookmarkBoundaries.AddRange([new("pair", BookmarkBoundaryKind.Start, 0), new("pair", BookmarkBoundaryKind.End, 1)]);
        var sourceRuns = new[] { first, middle, last }.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
        var plan = StoryParagraphRichPastePlanner.Plan([first, middle, last], new(first.Runs[0], 0, 1), new(last.Runs[0], 0, 1), [new Paragraph("X")]);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); plan.RefusalReason.Should().Contain("bookmark");
        new[] { first, middle, last }.Select(paragraph => paragraph.PlainText).Should().Equal("AB", "CD", "EF");
        middle.BookmarkNames.Should().Equal("middle"); middle.BookmarkBoundaries.Should().HaveCount(2);
        new[] { first, middle, last }.Select((paragraph, index) => paragraph.Runs.SequenceEqual(sourceRuns[index], ReferenceEqualityComparer.Instance)).Should().OnlyContain(same => same);
    }

    [Fact]
    public void NoBreakPastePreservesDestinationParagraphPolicyAndIncomingRunMetadataAcrossHistory()
    {
        var f = Create(false); var currentTabs = new List<TabStop> { new(18) };
        f.Source.StyleId = "Destination";
        f.Source.Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Right, SpaceAfterPt = 24, SpaceAfterIsSet = true, TabStops = currentTabs };
        f.Source.ParagraphFormatRevision.Should().BeNull("an authored absence must not acquire the incoming pPrChange");
        f.Document.Styles["Destination"] = new DocumentStyle { Id = "Destination", Name = "Destination", Paragraph = f.Source.Formatting };
        var payload = Incoming(f.Document, "X", "Copied"); var incoming = (Paragraph)payload.Blocks[0];
        incoming.StyleId = "IncomingParagraph"; incoming.Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Center, SpaceAfterPt = 72, TabStops = [new(90)] };
        incoming.ParagraphFormatRevision = new(ParagraphFormatting.Default with { Alignment = TextAlignment.Justify }, "Incoming prior", "incoming-date") { PreviousStyle = new("Normal") };
        incoming.Runs[0].Formatting = RunFormatting.Default with { Bold = true, ColorHex = "#702080" };
        payload.Styles["IncomingParagraph"] = new DocumentStyle { Id = "IncomingParagraph", Name = "Incoming paragraph", Paragraph = incoming.Formatting };
        var sourcePayload = System.Text.Json.JsonSerializer.Serialize(f.Source); var incomingPayload = System.Text.Json.JsonSerializer.Serialize(incoming);
        var plan = Plan(f, incoming); plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        AssertParagraph(plan.Paragraphs.Single());
        System.Text.Json.JsonSerializer.Serialize(f.Source).Should().Be(sourcePayload); System.Text.Json.JsonSerializer.Serialize(incoming).Should().Be(incomingPayload);
        var bus = new DocumentCommandBus(new Context(f.Document)); var before = bus.GetCommittedState(); var catalog = f.Document.Styles.ToArray();
        bus.Execute(new PasteSourceBoundShapeTextParagraphsCommand(f.Target, plan.Paragraphs, payload)); var accepted = bus.GetCommittedState(); AssertParagraph(f.Shape.TextParagraphs.Single());
        f.Source.Runs.Should().ContainSingle(); System.Text.Json.JsonSerializer.Serialize(f.Source).Should().Be(sourcePayload);
        bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source);
        System.Text.Json.JsonSerializer.Serialize(f.Source).Should().Be(sourcePayload); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        f.Document.Styles.Should().HaveCount(catalog.Length); catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, f.Document.Styles[pair.Key]));
        bus.Redo().Should().BeTrue(); AssertParagraph(f.Shape.TextParagraphs.Single()); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        void AssertParagraph(Paragraph actual)
        {
            actual.PlainText.Should().Be("AXD"); actual.StyleId.Should().Be("Destination");
            actual.Formatting.Should().BeEquivalentTo(f.Source.Formatting); actual.ParagraphFormatRevision.Should().BeEquivalentTo(f.Source.ParagraphFormatRevision);
            actual.Formatting.TabStops.Should().NotBeSameAs(currentTabs); actual.ParagraphFormatRevision.Should().BeNull();
            var run = actual.Runs.Should().ContainSingle(item => item.Text == "X").Which;
            run.StyleId.Should().Be(incoming.Runs[0].StyleId); run.Formatting.Should().Be(incoming.Runs[0].Formatting); run.HyperlinkUrl.Should().Be(incoming.Runs[0].HyperlinkUrl);
        }
    }

    private sealed class GetterContext(Func<TextDocument> read) : IDocumentCommandContext { public TextDocument Document => read(); }

    private sealed record Fixture(TextDocument Document, Paragraph Source, Shape Shape, ShapeTextSourceTarget Target, DocumentCommandBus Bus);
    private static Fixture Create(bool grouped)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY")); var source = new Paragraph("ABCD");
        var shape = new Shape(ShapeKind.TextBox, 120, 80); shape.TextParagraphs.Add(source); var anchor = new Paragraph();
        if (grouped) { var group = new DrawingGroup(); group.Children.Add(shape); group.ChildOffsets.Add((0, 0)); anchor.Runs.Add(Run.FromDrawingGroup(group)); }
        else anchor.Runs.Add(Run.FromShape(shape));
        document.Header = new HeaderFooter { Paragraphs = { anchor } };
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true, StoryHeaderFooterSlot.Header, 0, anchor, 0, grouped ? [0] : []);
        return new(document, source, shape, target, new DocumentCommandBus(new Context(document)));
    }
    private static TextDocument Incoming(TextDocument destination, string text, string style)
    {
        var payload = new TextDocument(); DocumentModelCloner.CopyShellBase(destination, payload); payload.Theme = destination.Theme; payload.ThemeScriptFonts = destination.ThemeScriptFonts;
        payload.EmbeddedFonts.AddRange(destination.EmbeddedFonts); payload.Styles[style] = new DocumentStyle { Id = style, Name = style, Type = StyleType.Character, Run = RunFormatting.Default with { FontSizePt = 18 } };
        payload.Blocks.Add(new Paragraph { Runs = { new Run(text) { StyleId = style, HyperlinkUrl = "https://example.invalid/copied" } } }); return payload;
    }
    private static StoryParagraphRangeEditPlan Plan(Fixture f, Paragraph incoming) => StoryParagraphRichPastePlanner.Plan([f.Source], new(f.Source.Runs[0], 0, 1), new(f.Source.Runs[0], 0, 3), [incoming]);
    private static PasteSourceBoundShapeTextParagraphsCommand Command(Fixture f, string text, string style)
    { var payload = Incoming(f.Document, text, style); var plan = Plan(f, (Paragraph)payload.Blocks[0]); plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); return new(f.Target, plan.Paragraphs, payload); }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
