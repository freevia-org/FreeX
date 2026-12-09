using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartBodyInsertCommandTests
{
    [Fact]
    public void MidParagraphRichReplacementOwnsOneHistoryAndKeepsDestinationParagraphProperties()
    {
        var source = Document("BLUE"); var phrase = (Paragraph)source.Blocks[0];
        phrase.Formatting = new ParagraphFormatting { SpaceAfterPt = 25 };
        phrase.Runs[0].Formatting = new RunFormatting { Bold = true, ColorHex = "#226644" };
        var content = Capture(source, false);
        var destination = Document("LEFTdropRIGHT"); var original = (Paragraph)destination.Blocks[0];
        original.Formatting = new ParagraphFormatting { SpaceAfterPt = 7 };
        var bus = new DocumentCommandBus(new Context(destination)); var before = bus.GetCommittedState();
        var command = Prepare(destination, 4, 8, content); bus.Execute(command);
        command.IsApplied.Should().BeTrue(); destination.Blocks.Should().ContainSingle();
        var accepted = (Paragraph)destination.Blocks[0];
        accepted.PlainText.Should().Be("LEFTBLUERIGHT"); accepted.Formatting.Should().Be(original.Formatting);
        var run = accepted.Runs.Single(item => item.Text == "BLUE");
        RunStyleCascade.Resolve(destination, accepted, run).Bold.Should().BeTrue();
        run.Formatting.ColorHex.Should().Be("#226644"); command.CaretOffset.Should().Be(8);
        bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(original);
        bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(accepted);
        phrase.PlainText.Should().Be("BLUE"); phrase.Runs[0].Formatting.ExplicitlyOff.Should().Be(RunToggleOverrides.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedMarksOwnTheirParagraphAndTheUnselectedDestinationTailKeepsItsProperties(bool terminal)
    {
        var source = Document("ONE"); var first = (Paragraph)source.Blocks[0];
        first.Formatting = new ParagraphFormatting { SpaceAfterPt = 3 }; first.MarkFormatting = null;
        source.Blocks.Add(new Paragraph("TWO") { Formatting = new ParagraphFormatting { SpaceAfterPt = 5 },
            MarkFormatting = new RunFormatting { FontSizePt = 18 } });
        var selections = source.Blocks.Cast<Paragraph>().Select((paragraph, index) =>
            new QuickPartParagraphSelection(paragraph, 0, paragraph.PlainText.Length, index == 0 || terminal)).ToArray();
        var capture = QuickPartRichCapture.Capture(source, selections);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var destination = Document("LR"); var original = (Paragraph)destination.Blocks[0];
        original.Formatting = new ParagraphFormatting { SpaceAfterPt = 9 };
        original.MarkFormatting = new RunFormatting { FontSizePt = 14 };
        var command = Prepare(destination, 1, 1, capture.Content!);
        var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command);
        destination.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText).Should().Equal(
            terminal ? new[] { "LONE", "TWO", "R" } : new[] { "LONE", "TWOR" });
        ((Paragraph)destination.Blocks[0]).Formatting.SpaceAfterPt.Should().Be(3);
        ((Paragraph)destination.Blocks[0]).MarkFormatting.Should().BeNull();
        ((Paragraph)destination.Blocks[^1]).Formatting.Should().Be(original.Formatting);
        ((Paragraph)destination.Blocks[^1]).MarkFormatting.Should().Be(original.MarkFormatting);
        if (terminal) ((Paragraph)destination.Blocks[1]).Formatting.SpaceAfterPt.Should().Be(5);
        bus.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        bus.Redo().Should().BeTrue(); destination.Blocks.Count.Should().Be(terminal ? 3 : 2);
    }

    [Fact]
    public void ConflictingNamedStyleIsImportedWithoutRestylingTheDestinationOrSavedPayload()
    {
        var source = Document("NEW"); var incoming = (Paragraph)source.Blocks[0];
        source.Styles["Case"] = new DocumentStyle { Id = "Case", Name = "Case", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } }; incoming.Runs[0].StyleId = "Case";
        var content = Capture(source, false);
        var destination = Document("OLD"); var original = (Paragraph)destination.Blocks[0]; original.Runs[0].StyleId = "Case";
        var existing = new DocumentStyle { Id = "Case", Name = "Case", Type = StyleType.Character,
            Run = new RunFormatting { Italic = true } }; destination.Styles.Add(existing.Id, existing);
        var command = Prepare(destination, 3, 3, content); var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command);
        var paragraph = (Paragraph)destination.Blocks[0]; var inserted = paragraph.Runs.Single(run => run.Text == "NEW");
        inserted.StyleId.Should().NotBeNull().And.NotBe("Case"); destination.Styles["Case"].Should().BeSameAs(existing);
        RunStyleCascade.Resolve(destination, paragraph, inserted).Underline.Should().BeTrue();
        content.Materialize().Document.Blocks.Cast<Paragraph>().Single().Runs[0].StyleId.Should().Be("Case");
        var importedId = inserted.StyleId!; bus.Undo().Should().BeTrue(); destination.Styles.Should().ContainSingle();
        destination.Blocks[0].Should().BeSameAs(original); bus.Redo().Should().BeTrue(); destination.Styles.Should().ContainKey(importedId);
    }

    [Fact]
    public void EqualReplacementSourceRefusesBeforeAnyResourceTextOrHistoryWrite()
    {
        var source = Document("NEW"); var phrase = (Paragraph)source.Blocks[0];
        source.Styles["Incoming"] = new DocumentStyle { Id = "Incoming", Name = "Incoming", Type = StyleType.Character };
        phrase.Runs[0].StyleId = "Incoming";
        var destination = Document("OLD"); var original = (Paragraph)destination.Blocks[0];
        var command = Prepare(destination, 1, 1, Capture(source, false));
        var owner = new DocumentCommandBus(new Context(destination));
        var bound = DocumentCommandBus.CreateDocumentBound(owner, destination, new Context(destination));
        var baseline = owner.GetCommittedState();
        var replacement = DocumentModelCloner.CloneParagraph(original, RevisionClonePolicy.Preserve); destination.Blocks[0] = replacement;
        Action execute = () => bound.Execute(command); execute.Should().Throw<InvalidOperationException>();
        destination.Blocks[0].Should().BeSameAs(replacement); replacement.PlainText.Should().Be("OLD");
        destination.Styles.Should().BeEmpty(); owner.CanUndo.Should().BeFalse(); command.IsApplied.Should().BeFalse();
        owner.GetCommittedState().Should().Be(baseline);
    }

    [Fact]
    public void ApplyReadsTheCommandContextOnceAndCannotWriteItsLaterForeignDocument()
    {
        var source = Document("NEW"); var destination = Document("OLD"); var foreign = Document("FOREIGN");
        var command = Prepare(destination, 1, 1, Capture(source, false)); var context = new RetargetingContext(destination, foreign);
        command.Apply(context); context.Reads.Should().Be(1); command.IsApplied.Should().BeTrue();
        ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("ONEWLD");
        ((Paragraph)foreign.Blocks[0]).PlainText.Should().Be("FOREIGN"); foreign.Styles.Should().BeEmpty();
        command.Revert(new Context(destination)); ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("OLD");
    }

    [Fact]
    public void InvalidEmptyRichDataDoesNotAffectAnExistingRedoOrResources()
    {
        var destination = Document("OLD"); var bus = new DocumentCommandBus(new Context(destination));
        var prior = Prepare(destination, 3, 3, Capture(Document("X"), false)); bus.Execute(prior); bus.Undo();
        var identity = bus.GetCommittedState();
        var data = Capture(Document("X"), false).ExportData() with
        { Paragraphs = [new QuickPartParagraphData([], ParagraphFormatting.Default, null, null)] };
        QuickPartRichContent.TryCreate(data, out var empty, out var issues).Should().BeFalse();
        empty.Should().BeNull(); issues.Should().NotBeEmpty(); bus.CanRedo.Should().BeTrue();
        bus.GetCommittedState().Should().Be(identity); destination.Styles.Should().BeEmpty();
        ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("OLD");
    }

    [Theory]
    [InlineData("protected")]
    [InlineData("raw-run")]
    [InlineData("style-catalog")]
    public void PreparedSourceCannotSurviveRawPolicyOrMetadataChanges(string change)
    {
        var source = Document("NEW"); var destination = Document("OLD");
        var command = Prepare(destination, 1, 1, Capture(source, false)); var paragraph = (Paragraph)destination.Blocks[0];
        if (change == "protected") destination.Protection = new(ProtectionMode.ReadOnly);
        if (change == "raw-run") paragraph.Runs[0].HyperlinkTooltip = "changed";
        if (change == "style-catalog") destination.Styles.Add("Other", new DocumentStyle { Id = "Other", Name = "Other", Type = StyleType.Character });
        command.IsPreparedSourceCurrent.Should().BeFalse();
        Action apply = () => command.Apply(new Context(destination)); apply.Should().Throw<InvalidOperationException>();
        paragraph.PlainText.Should().Be("OLD"); destination.Blocks[0].Should().BeSameAs(paragraph); command.IsApplied.Should().BeFalse();
    }

    [Fact]
    public void ImportedStyleAvoidsUnresolvedHeaderReferencesAndCannotBeRemovedAfterANewForeignUse()
    {
        var source = Document("NEW"); var phrase = (Paragraph)source.Blocks[0];
        source.Styles["Incoming"] = new DocumentStyle { Id = "Incoming", Name = "Incoming", Type = StyleType.Character };
        phrase.Runs[0].StyleId = "Incoming";
        var destination = Document("OLD"); destination.Header = new HeaderFooter("HEADER");
        var header = destination.Header.Paragraphs[0]; header.Runs[0].StyleId = "Incoming";
        var command = Prepare(destination, 1, 1, Capture(source, false)); var bus = new DocumentCommandBus(new Context(destination));
        bus.Execute(command); var accepted = (Paragraph)destination.Blocks[0];
        var imported = accepted.Runs.Single(run => run.Text == "NEW").StyleId!;
        imported.Should().NotBe("Incoming"); header.Runs[0].StyleId.Should().Be("Incoming");
        header.Runs[0].StyleId = imported;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        destination.Blocks[0].Should().BeSameAs(accepted); destination.Styles.Should().ContainKey(imported);
        header.Runs[0].StyleId.Should().Be(imported); header.PlainText.Should().Be("HEADER");
    }

    [Fact]
    public void SelectedNullMarkKeepsItsSourceRunAndParagraphBasisAcrossDifferentDocumentDefaults()
    {
        var source = Document("SOURCE"); source.DefaultRun = new RunFormatting { FontFamily = "Source Face", FontSizePt = 11 };
        source.DefaultParagraph = new ParagraphFormatting { SpaceAfterPt = 3, SpaceAfterIsSet = true };
        var capturedParagraph = (Paragraph)source.Blocks[0]; capturedParagraph.MarkFormatting = null;
        var destination = Document(""); destination.DefaultRun = new RunFormatting { FontFamily = "Destination Face", FontSizePt = 30, Bold = true };
        destination.DefaultParagraph = new ParagraphFormatting { SpaceAfterPt = 20, SpaceAfterIsSet = true };
        var command = Prepare(destination, 0, 0, Capture(source, true)); var bus = new DocumentCommandBus(new Context(destination));
        bus.Execute(command); destination.Blocks.Count.Should().Be(2);
        var first = (Paragraph)destination.Blocks[0]; first.MarkFormatting.Should().BeNull();
        var mark = RunStyleCascade.Resolve(destination, first, RunFormatting.Default);
        mark.FontFamily.Should().Be("Source Face"); mark.FontSizePt.Should().Be(11); mark.Bold.Should().BeFalse();
        ParagraphStyleCascade.Resolve(destination, first).SpaceAfterPt.Should().Be(3);
        ((Paragraph)destination.Blocks[1]).MarkFormatting.Should().BeNull();
        destination.DefaultRun.FontFamily.Should().Be("Destination Face"); destination.DefaultParagraph.SpaceAfterPt.Should().Be(20);
        capturedParagraph.StyleId.Should().BeNull(); capturedParagraph.MarkFormatting.Should().BeNull();
        bus.Undo().Should().BeTrue(); destination.Styles.Should().BeEmpty(); bus.Redo().Should().BeTrue();
        destination.Blocks[0].Should().BeSameAs(first);
    }

    [Fact]
    public void RichRunsRetainMappedBookmarksWithoutClampingUnselectedBoundaries()
    {
        var source = Document("AB"); var phrase = (Paragraph)source.Blocks[0]; phrase.Runs.Clear();
        phrase.Runs.Add(new("A", new RunFormatting { Bold = true })); phrase.Runs.Add(new("B", new RunFormatting { Italic = true }));
        var destination = Document("LEFTdropRIGHT"); var original = (Paragraph)destination.Blocks[0]; original.Runs.Clear();
        original.Runs.Add(new("LEFT")); original.Runs.Add(new("drop")); original.Runs.Add(new("RIGHT"));
        original.BookmarkNames.Add("Keep");
        original.BookmarkBoundaries.Add(new("keep", BookmarkBoundaryKind.Start, 0, "Keep"));
        original.BookmarkBoundaries.Add(new("keep", BookmarkBoundaryKind.End, 3));
        original.BookmarkBoundaries.Add(new("inside", BookmarkBoundaryKind.Start, 1, "Inside"));
        original.BookmarkBoundaries.Add(new("inside", BookmarkBoundaryKind.End, 2));
        var command = Prepare(destination, 4, 8, Capture(source, false)); var bus = new DocumentCommandBus(new Context(destination));
        bus.Execute(command); var actual = (Paragraph)destination.Blocks[0];
        actual.PlainText.Should().Be("LEFTABRIGHT");
        actual.BookmarkBoundaries.Select(marker => (marker.PairKey, marker.Kind,
            Offset: actual.Runs.Take(marker.RunIndex).Sum(run => run.Text.Length))).Should().Equal(
            ("keep", BookmarkBoundaryKind.Start, 0), ("keep", BookmarkBoundaryKind.End, 11),
            ("inside", BookmarkBoundaryKind.Start, 4), ("inside", BookmarkBoundaryKind.End, 6));
        bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(original);
        original.Runs.Select(run => run.Text).Should().Equal("LEFT", "drop", "RIGHT");
        bus.Redo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(actual);
    }

    [Fact]
    public void ANewEmbeddedFamilyCannotChangeAnExistingUnembeddedHeaderUser()
    {
        var source = Document("NEW"); var paragraph = (Paragraph)source.Blocks[0];
        paragraph.Runs[0].Formatting = new RunFormatting { FontFamily = "Incoming Face" };
        source.EmbeddedFonts.Add(new("Incoming Face", Regular: [1, 2, 3, 4]));
        var capture = QuickPartRichCapture.Capture(source, [new(paragraph, 0, 3, false)]);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var destination = Document("OLD"); destination.Header = new HeaderFooter("HEADER");
        destination.Header.Paragraphs[0].Runs[0].Formatting = new RunFormatting { FontFamily = "Incoming Face" };
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 1, 0, 1, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, capture.Content!, out var command, out var reason).Should().BeFalse();
        command.Should().BeNull(); reason.Should().NotBeNullOrWhiteSpace(); destination.EmbeddedFonts.Should().BeEmpty();
        destination.Styles.Should().BeEmpty(); ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("OLD");
        destination.Header.PlainText.Should().Be("HEADER");
    }

    [Fact]
    public void BoundPreparedSubmitDoesNotInvokeAnUnusedLateAuthorProvider()
    {
        var source = Document("NEW"); var destination = Document("OLD"); var original = (Paragraph)destination.Blocks[0];
        var calls = 0;
        var owner = new DocumentCommandBus(new Context(destination));
        var view = DocumentCommandBus.CreateDocumentBound(owner, destination, new AuthorContext(destination, () =>
        { calls++; original.Runs[0].Text = "LATE"; destination.Protection = new(ProtectionMode.ReadOnly); return "Author"; }));
        var before = owner.GetCommittedState(); var command = Prepare(destination, 1, 1, Capture(source, false));
        view.Execute(command); calls.Should().Be(0); command.IsApplied.Should().BeTrue();
        ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("ONEWLD"); original.PlainText.Should().Be("OLD");
        destination.Protection.Mode.Should().Be(ProtectionMode.None);
        owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        owner.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(original);
        owner.GetCommittedState().Identity.Should().Be(before.Identity); owner.Redo().Should().BeTrue(); calls.Should().Be(0);
        // The narrow concrete edge does not suppress the existing author contract for other commands.
        var other = Document("OTHER"); var otherCalls = 0; var otherOwner = new DocumentCommandBus(new Context(other));
        var otherView = DocumentCommandBus.CreateDocumentBound(otherOwner, other,
            new AuthorContext(other, () => { otherCalls++; return "Author"; }));
        otherView.Execute(new InsertParagraphCommand(1, new Paragraph("ADDED"))); otherCalls.Should().Be(1);
    }

    [Fact]
    public void ImportedFontOwnsItsFourFrozenFaceArraysAndUndoRedoResources()
    {
        var source = Document("NEW"); var phrase = (Paragraph)source.Blocks[0];
        phrase.Runs[0].Formatting = new RunFormatting { FontFamily = "New Face" };
        var font = new EmbeddedFont("New Face", [1, 2], [3, 4], [5, 6], [7, 8]); source.EmbeddedFonts.Add(font);
        var content = Capture(source, false); font.Regular![0] = 99;
        var destination = Document("OLD"); var original = (Paragraph)destination.Blocks[0];
        var command = Prepare(destination, 1, 1, content); var bus = new DocumentCommandBus(new Context(destination));
        bus.Execute(command); var imported = destination.EmbeddedFonts.Should().ContainSingle().Which;
        imported.Should().NotBeSameAs(font); imported.Regular.Should().Equal(1, 2); imported.Bold.Should().Equal(3, 4);
        imported.Italic.Should().Equal(5, 6); imported.BoldItalic.Should().Equal(7, 8);
        var accepted = destination.Blocks[0]; bus.Undo().Should().BeTrue();
        destination.Blocks[0].Should().BeSameAs(original); destination.EmbeddedFonts.Should().BeEmpty();
        bus.Redo().Should().BeTrue(); destination.EmbeddedFonts.Single().Should().BeSameAs(imported);
        destination.Blocks[0].Should().BeSameAs(accepted);
        imported.Italic![0] = 88;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        destination.Blocks[0].Should().BeSameAs(accepted); destination.EmbeddedFonts.Single().Should().BeSameAs(imported);
        // These are anonymous byte-array ownership controls, not physical font or licensing evidence.
    }

    [Fact]
    public void AuthoredSoftBreakInsideARunIsNotAnImportedParagraphMark()
    {
        var source = Document("A\nB"); var destination = Document("LR");
        var original = (Paragraph)destination.Blocks[0]; var command = Prepare(destination, 1, 1, Capture(source, false));
        var bus = new DocumentCommandBus(new Context(destination)); bus.Execute(command);
        destination.Blocks.Should().ContainSingle(); ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("LA\nBR");
        command.CaretOffset.Should().Be(4); bus.Undo().Should().BeTrue(); destination.Blocks[0].Should().BeSameAs(original);
        bus.Redo().Should().BeTrue(); destination.Blocks.Should().ContainSingle();
    }

    [Fact]
    public void EqualLocalStyleWithADifferentBaseImportsTheCompleteDependencyClosure()
    {
        var source = Document("NEW"); var sourceParagraph = (Paragraph)source.Blocks[0];
        source.Styles["A"] = new DocumentStyle { Id = "A", Name = "A", Type = StyleType.Character,
            Run = new RunFormatting { Bold = true } };
        var b = new DocumentStyle { Id = "B", Name = "B", Type = StyleType.Character, BasedOnStyleId = "A" };
        source.Styles.Add("B", b); sourceParagraph.Runs[0].StyleId = "B";
        var destination = Document("OLD");
        var destinationA = new DocumentStyle { Id = "A", Name = "A", Type = StyleType.Character,
            Run = new RunFormatting { Italic = true } };
        var destinationB = new DocumentStyle(b); destination.Styles.Add("A", destinationA); destination.Styles.Add("B", destinationB);
        var command = Prepare(destination, 1, 1, Capture(source, false)); var bus = new DocumentCommandBus(new Context(destination));
        bus.Execute(command); var paragraph = (Paragraph)destination.Blocks[0];
        var inserted = paragraph.Runs.Single(run => run.Text == "NEW"); inserted.StyleId.Should().NotBe("B");
        var importedB = destination.Styles[inserted.StyleId!]; importedB.BasedOnStyleId.Should().NotBe("A");
        destination.Styles[importedB.BasedOnStyleId!].Run.Bold.Should().BeTrue();
        importedB.Run.Should().Be(b.Run); destination.Styles["A"].Should().BeSameAs(destinationA);
        destination.Styles["B"].Should().BeSameAs(destinationB); destinationB.BasedOnStyleId.Should().Be("A");
        RunStyleCascade.Resolve(destination, paragraph, inserted).Bold.Should().BeTrue();
        bus.Undo().Should().BeTrue(); destination.Styles.Count.Should().Be(2); bus.Redo().Should().BeTrue();
        destination.Styles[inserted.StyleId!].Should().BeSameAs(importedB);
    }

    [Fact]
    public void ANewEmbeddedFamilyCannotChangeAnExistingSymbolOnlyNoteUser()
    {
        var source = Document("NEW"); var phrase = (Paragraph)source.Blocks[0];
        phrase.Runs[0].Formatting = new RunFormatting { FontFamily = "Incoming Face" };
        source.EmbeddedFonts.Add(new("Incoming Face", Regular: [1, 2, 3, 4]));
        var content = Capture(source, false); var destination = Document("OLD");
        var note = new Footnote(1); var paragraph = new Paragraph("SYMBOL");
        paragraph.Runs[0].Formatting = new RunFormatting { SymbolFont = "Incoming Face" };
        note.Content.Add(paragraph); destination.Footnotes.Add(1, note);
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 1, 0, 1, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out var reason).Should().BeFalse();
        command.Should().BeNull(); reason.Should().NotBeNullOrWhiteSpace(); destination.EmbeddedFonts.Should().BeEmpty();
        paragraph.Runs[0].Formatting.SymbolFont.Should().Be("Incoming Face"); paragraph.PlainText.Should().Be("SYMBOL");
        destination.Footnotes[1].Should().BeSameAs(note); ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("OLD");
    }

    [Fact]
    public void EqualityNeutralSourceAnnotationsCannotBeOverwrittenByAnEarlierPreparedRange()
    {
        var destination = Document("OLD"); var paragraph = (Paragraph)destination.Blocks[0];
        var initial = paragraph.Formatting with
        {
            InheritedLineSpacing = InheritedLineSpacingSource.Capture(new ParagraphFormatting { LineRule = LineSpacingRule.Exact, LineHeightPt = 21 }),
            InheritedParagraphSpacing = InheritedParagraphSpacingSource.Capture(new ParagraphFormatting { SpaceBeforePt = 4, SpaceAfterPt = 9 }, beforeNumeric: true)
        };
        paragraph.Formatting = initial; var command = Prepare(destination, 1, 1, Capture(Document("NEW"), false));
        var current = initial with
        {
            InheritedLineSpacing = InheritedLineSpacingSource.Capture(new ParagraphFormatting { LineRule = LineSpacingRule.Exact, LineHeightPt = 23 }),
            InheritedParagraphSpacing = InheritedParagraphSpacingSource.Capture(new ParagraphFormatting { SpaceBeforePt = 7, SpaceAfterPt = 11 }, beforeNumeric: true)
        };
        current.Should().Be(initial, "source annotations are intentionally invisible to normal formatting equality");
        paragraph.Formatting = current; command.IsPreparedSourceCurrent.Should().BeFalse();
        Action apply = () => command.Apply(new Context(destination)); apply.Should().Throw<InvalidOperationException>();
        paragraph.Formatting.Should().BeSameAs(current); paragraph.PlainText.Should().Be("OLD");
        destination.Blocks[0].Should().BeSameAs(paragraph); destination.Styles.Should().BeEmpty(); command.IsApplied.Should().BeFalse();
    }

    private static QuickPartBodyInsertCommand Prepare(TextDocument document, int from, int to, QuickPartRichContent content)
    {
        QuickPartBodyInsertTarget.TryCapture(document, 0, from, 0, to, out var target, out var captureReason).Should().BeTrue(captureReason);
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out var prepareReason).Should().BeTrue(prepareReason);
        return command!;
    }
    private static QuickPartRichContent Capture(TextDocument document, bool mark)
    {
        var paragraph = (Paragraph)document.Blocks[0];
        var result = QuickPartRichCapture.Capture(document, [new(paragraph, 0, paragraph.PlainText.Length, mark)]);
        result.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return result.Content!;
    }
    private static TextDocument Document(string text)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = new RunFormatting { FontFamily = "Face", FontSizePt = 12, LanguageTag = "en-US" };
        document.DefaultParagraph = ParagraphFormatting.Default; document.Blocks.Add(new Paragraph(text)); return document;
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed class AuthorContext(TextDocument document, Func<string?> author) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor => author();
    }
    private sealed class RetargetingContext(TextDocument first, TextDocument second) : IDocumentCommandContext
    {
        public int Reads { get; private set; }
        public TextDocument Document => ++Reads == 1 ? first : second;
    }
}
