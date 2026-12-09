using System.Runtime.CompilerServices;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class PreparedBodyCompositionTransactionTests
{
    private static DocumentEditingSession Source()
    { var session = new DocumentEditingSession(); var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("LEFTtargetRIGHT")); session.LoadDocument(document); return session; }
    [Fact]
    public void PreparationNeverRetargetsWhenSessionLoadsTheSameDocumentWithANewBus()
    {
        var session = Source(); var document = session.Document;
        var prepared = PreparedBodyCompositionTransaction.Prepare(session, 0, new(4, 6))!;
        prepared.Draft.Insert(0, "NEW", new(RunFormatting.Default)); session.LoadDocument(document);
        prepared.IsCurrent.Should().BeFalse(); prepared.CreateCommand().Should().BeNull();
        document.Paragraphs.Single().PlainText.Should().Be("LEFTtargetRIGHT"); session.Commands.CanUndo.Should().BeFalse();
    }
    [Fact]
    public void CanonicalNoteProjectionCannotClaimTheBodyPreparationRoute()
    {
        var document = TextDocument.CreateEmpty(); document.Footnotes[7] = new Footnote(7) { Content = { new Paragraph("NOTE") } };
        using var owner = new OpenDocumentEditingSession(document); var note = new DocumentEditingSession();
        var projection = new TextDocument(); using var lease = owner.AttachNoteView(note, projection, 7, true);
        note.Document.Should().BeSameAs(projection); projection.Blocks.Should().ContainSingle();
        PreparedBodyCompositionTransaction.Prepare(note, 0, new(0, 0)).Should().BeNull();
        document.Footnotes[7].Content.OfType<Paragraph>().Single().PlainText.Should().Be("NOTE"); owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
    }
    [Fact]
    public void AcceptedSourceHistoryDoesNotRetainStandaloneViewAndReplaysAfterCollection()
    {
        var session = Source(); var original = session.Document.Paragraphs.Single().Runs.ToArray();
        var weak = AcceptWithEphemeralView(session); Collect(weak); weak.IsAlive.Should().BeFalse();
        session.Commands.Undo().Should().BeTrue(); session.Document.Paragraphs.Single().Runs.Should().Equal(original);
        session.Commands.Redo().Should().BeTrue(); session.Document.Paragraphs.Single().PlainText.Should().Be("LEFTNEW RIGHT");
    }
    [Fact]
    public void OrdinaryInsertionReplacesOnlyTheDetachedEmptyPlaceholderAndReplaysExactOwners()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var paragraph = new Paragraph();
        var originalFormatting = RunFormatting.Default with { Italic = true };
        var original = new Run(string.Empty, originalFormatting); paragraph.Runs.Add(original); document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var paragraphFormatting = paragraph.Formatting; var paragraphStyle = paragraph.StyleId;
        var saved = session.Commands.GetCommittedState();
        var prepared = PreparedBodyCompositionTransaction.Prepare(session, 0, new(0, 0));
        prepared.Should().NotBeNull();
        var typing = RunFormatting.Default with { Bold = true, FontSizePt = 23, ColorHex = "#246810" };
        var command = prepared!.PrepareOrdinaryInsertion("TYPED", new(typing));
        command.Should().NotBeNull(); command!.CaretOffset.Should().Be(5);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(original);
        original.Formatting.Should().BeSameAs(originalFormatting); paragraph.PlainText.Should().BeEmpty();
        session.Commands.GetCommittedState().Should().Be(saved); session.Commands.CanUndo.Should().BeFalse();

        session.Commands.Execute(command);
        var acceptedRun = paragraph.Runs.Should().ContainSingle().Which;
        acceptedRun.Text.Should().Be("TYPED"); acceptedRun.Formatting.Should().Be(typing);
        paragraph.Formatting.Should().BeSameAs(paragraphFormatting); paragraph.StyleId.Should().Be(paragraphStyle);
        command.Receipt.Should().NotBeNull(); command.Receipt!.IsCurrent.Should().BeTrue();
        var accepted = session.Commands.GetCommittedState();
        session.Commands.Undo().Should().BeTrue();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(original);
        original.Formatting.Should().BeSameAs(originalFormatting); paragraph.PlainText.Should().BeEmpty();
        session.Commands.GetCommittedState().Identity.Should().Be(saved.Identity);
        session.Commands.Redo().Should().BeTrue();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(acceptedRun);
        acceptedRun.Text.Should().Be("TYPED"); acceptedRun.Formatting.Should().Be(typing);
        session.Commands.GetCommittedState().Identity.Should().Be(accepted.Identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyOrdinaryPreparationStillRefusesForeignSourceOrProtection(bool protection)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var paragraph = new Paragraph();
        var original = new Run(string.Empty); paragraph.Runs.Add(original); document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var prepared = PreparedBodyCompositionTransaction.Prepare(session, 0, new(0, 0))!;
        if (protection) session.Document.Protection = new(ProtectionMode.ReadOnly);
        else original.Formatting = RunFormatting.Default with { Italic = true };
        var before = session.Commands.GetCommittedState(); var currentFormatting = original.Formatting;
        var currentProtection = session.Document.Protection;
        prepared.PrepareOrdinaryInsertion("DENIED", new(RunFormatting.Default)).Should().BeNull();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(original);
        paragraph.PlainText.Should().BeEmpty(); original.Formatting.Should().BeSameAs(currentFormatting);
        session.Document.Protection.Should().BeSameAs(currentProtection);
        session.Commands.GetCommittedState().Should().Be(before); session.Commands.CanUndo.Should().BeFalse();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AcceptWithEphemeralView(DocumentEditingSession session)
    {
        var view = new View(); var weak = new WeakReference(view);
        var prepared = PreparedBodyCompositionTransaction.Prepare(session, 0, new(4, 6))!;
        prepared.Draft.Insert(0, "NEW ", new(RunFormatting.Default)); var command = prepared.CreateCommand()!;
        using var scope = session.Commands.BeginCommandScope(); session.Commands.Execute(command);
        scope.Commit(command.Label, accepted => StateRestoringDocumentCommand<int>.FromAppliedWithWeakRecipient(accepted, 4, 8, view, Restore, 16));
        return weak;
    }
    private sealed class View { internal int Caret; }
    private static void Restore(View view, int caret) => view.Caret = caret;
    private static void Collect(WeakReference weak)
    { for (var index = 0; index < 8 && weak.IsAlive; index++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); } }
}
