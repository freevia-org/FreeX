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
